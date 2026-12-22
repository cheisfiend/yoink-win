using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Yoink.Core.Models;

namespace Yoink.Core.Services;

public abstract record DownloadEvent
{
    public sealed record StateChanged(DownloadStateKind State) : DownloadEvent;
    public sealed record Progress(double Fraction, string? Speed, string? Eta, string? TotalSize) : DownloadEvent;
    public sealed record OutputFile(string FilePath) : DownloadEvent;
    public sealed record Finished(bool Success, string? ErrorMessage) : DownloadEvent;
}

public sealed class DownloadProcessHandle
{
    private readonly object _lock = new();
    private readonly Process _process;
    private bool _cancelled;

    public DownloadProcessHandle(Process process)
    {
        _process = process;
    }

    public bool WasCancelled
    {
        get
        {
            lock (_lock)
            {
                return _cancelled;
            }
        }
    }

    public void Cancel()
    {
        lock (_lock)
        {
            _cancelled = true;
        }

        try
        {
            if (!_process.HasExited)
            {
                // Terminate entire process tree so any spawned ffmpeg child exits too.
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Process may have already exited between check and kill.
        }
    }
}

public sealed class YtDlpException : Exception
{
    public YtDlpException(string message) : base(message) { }
    public YtDlpException(string message, Exception innerException) : base(message, innerException) { }

    public static YtDlpException MissingYtDlp() => new("yt-dlp is not installed.");
    public static YtDlpException InvalidResponse() => new("Could not read video information from this link.");
}

public sealed record ParsedProgress(
    double Fraction,
    string? Speed,
    string? Eta,
    string? TotalSize
);

public static partial class YtDlpService
{
    public const string ProgressPrefix = "__YOINK_PROGRESS__:";
    public const string FilePrefix = "__YOINK_FILE__:";

    [GeneratedRegex(@"\d+(?:\.\d+)?%", RegexOptions.CultureInvariant)]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"at\s+(\S+/s)", RegexOptions.CultureInvariant)]
    private static partial Regex SpeedRegex();

    [GeneratedRegex(@"ETA\s+(\d{1,2}:\d{2}(?::\d{2})?)", RegexOptions.CultureInvariant)]
    private static partial Regex EtaRegex();

    [GeneratedRegex(@"of\s+(?:~\s*)?(\d+(?:\.\d+)?[KMGTP]i?B)", RegexOptions.CultureInvariant)]
    private static partial Regex SizeRegex();

    public static async Task<VideoMetadata> FetchMetadataAsync(
        string urlString,
        ToolPaths tools,
        bool useBrowserCookies,
        string browserName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(tools.YtDlp))
        {
            throw YtDlpException.MissingYtDlp();
        }

        var args = new List<string>
        {
            "--dump-single-json",
            "--no-playlist",
            "--skip-download",
            "--no-warnings",
            "--no-color",
            // yt-dlp.exe ignores PYTHONUTF8 and otherwise writes the ANSI code page, dropping characters.
            "--encoding", "utf-8",
            "--socket-timeout", "15"
        };

        AddJsRuntimeArguments(args, tools);

        if (useBrowserCookies && !string.IsNullOrWhiteSpace(browserName))
        {
            args.Add("--cookies-from-browser");
            args.Add(browserName);
        }

        args.Add("--");
        args.Add(urlString);

        var (exitCode, stdout, stderr) = await RunCapturedAsync(
            tools.YtDlp,
            args,
            tools.BuildEnvironment(),
            cancellationToken).ConfigureAwait(false);

        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            var rawErr = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            throw new YtDlpException(CleanErrorMessage(rawErr));
        }

        return ParseMetadataJson(urlString, stdout);
    }

    public static VideoMetadata ParseMetadataJson(string urlString, string stdout)
    {
        // yt-dlp occasionally outputs non-JSON lines before the JSON object.
        var braceIndex = stdout.IndexOf('{');
        if (braceIndex < 0)
        {
            throw YtDlpException.InvalidResponse();
        }

        var jsonText = stdout[braceIndex..];
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw YtDlpException.InvalidResponse();
            }

            var title = TryGetString(root, "title")?.Trim();
            var uploader = (TryGetString(root, "uploader")
                ?? TryGetString(root, "channel")
                ?? TryGetString(root, "creator"))?.Trim();

            double? duration = null;
            if (root.TryGetProperty("duration", out var durProp) && durProp.ValueKind == JsonValueKind.Number)
            {
                duration = durProp.GetDouble();
            }

            Uri? thumbnailUrl = null;
            var thumbRaw = TryGetString(root, "thumbnail");
            if (!string.IsNullOrWhiteSpace(thumbRaw) && Uri.TryCreate(thumbRaw, UriKind.Absolute, out var parsedThumb))
            {
                thumbnailUrl = parsedThumb;
            }

            var maxHeight = ReadResolution(root);
            if (root.TryGetProperty("formats", out var formatsProp) && formatsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var fmt in formatsProp.EnumerateArray())
                {
                    maxHeight = Math.Max(maxHeight, ReadResolution(fmt));
                }
            }

            return new VideoMetadata(
                Url: urlString,
                Title: string.IsNullOrEmpty(title) ? "Untitled Video" : title,
                Uploader: string.IsNullOrEmpty(uploader) ? null : uploader,
                DurationSeconds: duration,
                ThumbnailUrl: thumbnailUrl,
                MaxHeight: maxHeight > 0 ? maxHeight : null,
                Platform: UrlClassifier.Classify(urlString)
            );
        }
        catch (JsonException ex)
        {
            throw new YtDlpException("Could not read video information from this link.", ex);
        }
    }

    public static DownloadProcessHandle StartDownload(
        string urlString,
        DownloadOptions options,
        ToolPaths tools,
        Action<DownloadEvent> onEvent)
    {
        if (string.IsNullOrEmpty(tools.YtDlp))
        {
            throw YtDlpException.MissingYtDlp();
        }

        Directory.CreateDirectory(options.OutputDirectory);

        var args = BuildDownloadArguments(options, tools);
        // Put the URL last after `--` so URLs starting with `-` are always handled safely.
        args.Add("--");
        args.Add(urlString);

        var psi = new ProcessStartInfo
        {
            FileName = tools.YtDlp,
            WorkingDirectory = options.OutputDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        ToolLocator.ApplyEnvironment(psi, tools.BuildEnvironment());

        var process = new Process { StartInfo = psi };
        var handle = new DownloadProcessHandle(process);
        var errLines = new BoundedLines(80);
        string? trackedFile = null;
        var fileLock = new object();

        void ProcessLine(string rawLine, bool isError)
        {
            var line = rawLine.Trim();
            if (line.Length == 0) return;

            if (isError)
            {
                errLines.Append(line);
            }

            if (line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
            {
                var payload = line[ProgressPrefix.Length..];
                if (ParseProgressTemplate(payload) is { } parsed)
                {
                    onEvent(new DownloadEvent.StateChanged(DownloadStateKind.Downloading));
                    onEvent(new DownloadEvent.Progress(parsed.Fraction, parsed.Speed, parsed.Eta, parsed.TotalSize));
                }
                return;
            }

            if (line.StartsWith(FilePrefix, StringComparison.Ordinal))
            {
                var path = line[FilePrefix.Length..].Trim();
                if (path.Length > 0)
                {
                    lock (fileLock) { trackedFile = path; }
                    onEvent(new DownloadEvent.OutputFile(path));
                }
                return;
            }

            if (line.Contains("[Merger]", StringComparison.Ordinal) ||
                line.Contains("[ExtractAudio]", StringComparison.Ordinal) ||
                line.Contains("[EmbedThumbnail]", StringComparison.Ordinal) ||
                line.Contains("[EmbedSubtitle]", StringComparison.Ordinal) ||
                line.Contains("[SubtitlesConvertor]", StringComparison.Ordinal) ||
                line.Contains("[Metadata]", StringComparison.Ordinal) ||
                line.Contains("[VideoRemuxer]", StringComparison.Ordinal) ||
                line.Contains("[VideoConvertor]", StringComparison.Ordinal) ||
                line.Contains("[Fixup", StringComparison.Ordinal))
            {
                onEvent(new DownloadEvent.StateChanged(DownloadStateKind.Processing));
            }

            if (ExtractFilePath(line) is { } extracted)
            {
                lock (fileLock) { trackedFile = extracted; }
                onEvent(new DownloadEvent.OutputFile(extracted));
            }

            if (ParseStandardProgressLine(line) is { } fallback)
            {
                onEvent(new DownloadEvent.StateChanged(DownloadStateKind.Downloading));
                onEvent(new DownloadEvent.Progress(fallback.Fraction, fallback.Speed, fallback.Eta, fallback.TotalSize));
            }
        }

        onEvent(new DownloadEvent.StateChanged(DownloadStateKind.Preparing));
        if (!process.Start())
        {
            throw new YtDlpException("Failed to start yt-dlp process.");
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var outTask = ReadStreamLinesUtf8Async(process.StandardOutput.BaseStream, line => ProcessLine(line, false));
                var errTask = ReadStreamLinesUtf8Async(process.StandardError.BaseStream, line => ProcessLine(line, true));

                await Task.WhenAll(outTask, errTask, process.WaitForExitAsync()).ConfigureAwait(false);

                if (handle.WasCancelled)
                {
                    onEvent(new DownloadEvent.Finished(false, null));
                    return;
                }

                if (process.ExitCode == 0)
                {
                    string? finalFile;
                    lock (fileLock) { finalFile = trackedFile; }
                    if (!string.IsNullOrEmpty(finalFile))
                    {
                        onEvent(new DownloadEvent.OutputFile(finalFile));
                    }
                    onEvent(new DownloadEvent.Finished(true, null));
                }
                else
                {
                    onEvent(new DownloadEvent.Finished(false, CleanErrorMessage(errLines.Join())));
                }
            }
            catch (Exception ex)
            {
                if (handle.WasCancelled)
                {
                    onEvent(new DownloadEvent.Finished(false, null));
                }
                else
                {
                    onEvent(new DownloadEvent.Finished(false, ex.Message));
                }
            }
            finally
            {
                process.Dispose();
            }
        });

        return handle;
    }

    public static async Task<int> RunToolCommandAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        ToolPaths tools,
        Action<string> onOutput,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (var arg in arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            ToolLocator.ApplyEnvironment(psi, tools.BuildEnvironment());

            using var process = new Process { StartInfo = psi };
            if (!process.Start())
            {
                onOutput($"Failed to start {Path.GetFileName(executablePath)}.");
                return -1;
            }

            var outTask = ReadStreamLinesUtf8Async(process.StandardOutput.BaseStream, line =>
            {
                var trimmed = line.Trim();
                if (trimmed.Length > 0) onOutput(trimmed);
            }, cancellationToken);

            var errTask = ReadStreamLinesUtf8Async(process.StandardError.BaseStream, line =>
            {
                var trimmed = line.Trim();
                if (trimmed.Length > 0) onOutput(trimmed);
            }, cancellationToken);

            await Task.WhenAll(outTask, errTask, process.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            onOutput(ex.Message);
            return -1;
        }
    }

    public static List<string> BuildDownloadArguments(DownloadOptions options, ToolPaths tools)
    {
        // Keep progress, post-processing ([Merger], [ExtractAudio], etc.), and --print active together.
        var args = new List<string>
        {
            "--no-playlist",
            "--newline",
            "--no-color",
            "--no-warnings",
            "--no-quiet",
            // yt-dlp.exe ignores PYTHONUTF8 and otherwise writes the ANSI code page, dropping
            // characters from the reported file path so the finished file can't be found.
            "--encoding", "utf-8",
            "--progress",
            "--progress-template",
            $"download:{ProgressPrefix}%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s",
            "--print",
            $"after_move:{FilePrefix}%(filepath)s",
            "-P", options.OutputDirectory,
            "-o", BuildOutputTemplate(options.OutputDirectory)
        };

        AddJsRuntimeArguments(args, tools);

        if (!string.IsNullOrEmpty(tools.FFmpegDirectory))
        {
            args.Add("--ffmpeg-location");
            args.Add(tools.FFmpegDirectory);
        }

        var formatSelector = options.Quality.ToYtDlpFormatSelector(options.Container, tools.HasFFmpeg);
        args.Add("-f");
        args.Add(formatSelector);

        if (options.Quality.ToYtDlpFormatSort(options.Container, tools.HasFFmpeg) is { } formatSort)
        {
            args.AddRange(["-S", formatSort]);
        }

        if (options.Quality.IsAudioOnly())
        {
            if (tools.HasFFmpeg)
            {
                args.Add("-x");
                args.Add("--audio-format");
                args.Add(options.AudioFormat.ToYtDlpAudioFormat());
                args.Add("--audio-quality");
                args.Add(options.AudioFormat.ToYtDlpAudioQuality());
            }
        }
        else if (tools.HasFFmpeg)
        {
            switch (options.Container)
            {
                case VideoContainer.Mp4:
                    args.AddRange(["--merge-output-format", "mp4"]);
                    break;
                case VideoContainer.Mov:
                    args.AddRange(["--merge-output-format", "mov", "--remux-video", "mov"]);
                    break;
                case VideoContainer.Webm:
                    args.AddRange(["--merge-output-format", "webm/mkv", "--recode-video", "webm"]);
                    break;
                case VideoContainer.Mkv:
                    args.AddRange(["--merge-output-format", "mkv"]);
                    break;
                case VideoContainer.Original:
                    break;
            }
        }

        if (options.EmbedMetadata && tools.HasFFmpeg)
        {
            args.Add("--embed-metadata");
        }

        var supportsThumbnail = options.Quality.IsAudioOnly() || options.Container.SupportsEmbeddedThumbnail();
        if (options.EmbedThumbnail && tools.HasFFmpeg && supportsThumbnail)
        {
            args.Add("--embed-thumbnail");
        }

        if (options.DownloadSubtitles)
        {
            // Target standard English tracks without matching YouTube's auto-translated en-* fan-out (which can trigger HTTP 429).
            args.AddRange(["--write-subs", "--write-auto-subs", "--sub-langs", "en,en-orig,en-US,en-GB"]);
            if (tools.HasFFmpeg && !options.Quality.IsAudioOnly() && options.Container.SupportsEmbeddedSubtitles())
            {
                args.Add("--embed-subs");
            }
        }

        if (options.UseBrowserCookies && !string.IsNullOrWhiteSpace(options.BrowserName))
        {
            args.Add("--cookies-from-browser");
            args.Add(options.BrowserName);
        }

        return args;
    }

    /// <summary>
    /// Limits the title so the longest temporary file yt-dlp creates (for example
    /// "….f137-drc.mp4.part-Frag1234.part") stays inside Windows' default 260-character path limit.
    /// </summary>
    public static string BuildOutputTemplate(string outputDirectory)
    {
        const int maxPathLength = 259; // MAX_PATH without the terminating null.
        const int maxIdLength = 40;
        const int reserved = maxIdLength + 40; // " [id]", separator, format suffixes and extensions.
        // Counted in UTF-8 bytes ("B"), which is never fewer than the UTF-16 units Windows counts.
        var titleBytes = Math.Clamp(maxPathLength - outputDirectory.Length - reserved, 20, 180);
        return $"%(title).{titleBytes}B [%(id).{maxIdLength}s].%(ext)s";
    }

    /// <summary>yt-dlp only enables Deno by default, so Node.js has to be turned on explicitly.</summary>
    private static void AddJsRuntimeArguments(List<string> args, ToolPaths tools)
    {
        if (tools.UsesNodeRuntime && tools.SupportsJsRuntimeOption)
        {
            args.Add("--js-runtimes");
            args.Add($"node:{tools.JsRuntime}");
        }
    }

    /// <summary>Exit code WinGet returns when the package has no newer version.</summary>
    public const int WingetNoUpdateAvailable = unchecked((int)0x8A15002B);

    public static string DescribeUpdateResult(int exitCode, bool viaWinget, string output)
    {
        if (exitCode == 0 || (viaWinget && exitCode == WingetNoUpdateAvailable))
        {
            return "yt-dlp is up to date.";
        }

        if (viaWinget)
        {
            return "Could not update yt-dlp. Try running 'winget upgrade --id yt-dlp.yt-dlp -e' in Terminal.";
        }

        return string.IsNullOrWhiteSpace(output)
            ? "Could not update yt-dlp."
            : $"Could not update yt-dlp: {CleanErrorMessage(output)}";
    }

    public static ParsedProgress? ParseProgressTemplate(string payload)
    {
        var parts = payload.Split('|').Select(p => p.Trim()).ToArray();
        if (parts.Length < 6)
        {
            return null;
        }

        var downloaded = TryParseDouble(parts[0]);
        var total = TryParseDouble(parts[1]);
        var totalEstimate = TryParseDouble(parts[2]);
        var percentRaw = parts[3];
        var speedRaw = CleanField(parts[4]);
        var etaRaw = CleanField(parts[5]);

        var effectiveTotal = total ?? totalEstimate;
        var fraction = 0.0;

        if (downloaded is { } d && effectiveTotal is { } et && et > 0)
        {
            fraction = Math.Clamp(d / et, 0.0, 1.0);
        }
        else if (TryParseDouble(percentRaw.Replace("%", string.Empty, StringComparison.Ordinal).Trim()) is { } pct)
        {
            fraction = Math.Clamp(pct / 100.0, 0.0, 1.0);
        }

        string? formattedSize = effectiveTotal is > 0
            ? FormatByteCount((long)effectiveTotal.Value)
            : null;

        return new ParsedProgress(fraction, speedRaw, etaRaw, formattedSize);
    }

    public static ParsedProgress? ParseStandardProgressLine(string line)
    {
        if (!line.StartsWith("[download]", StringComparison.Ordinal) || !line.Contains('%', StringComparison.Ordinal))
        {
            return null;
        }

        var pctMatch = PercentRegex().Match(line);
        if (!pctMatch.Success || TryParseDouble(pctMatch.Value[..^1]) is not { } pct)
        {
            return null;
        }

        string? speed = null;
        var speedMatch = SpeedRegex().Match(line);
        if (speedMatch.Success)
        {
            speed = speedMatch.Groups[1].Value.Trim();
        }

        string? eta = null;
        var etaMatch = EtaRegex().Match(line);
        if (etaMatch.Success)
        {
            eta = etaMatch.Groups[1].Value.Trim();
        }

        string? size = null;
        var sizeMatch = SizeRegex().Match(line);
        if (sizeMatch.Success)
        {
            size = sizeMatch.Groups[1].Value.Trim();
        }

        return new ParsedProgress(Math.Clamp(pct / 100.0, 0.0, 1.0), speed, eta, size);
    }

    public static string? ExtractFilePath(string line)
    {
        const string mergerMarker = "[Merger] Merging formats into \"";
        var mergerIdx = line.IndexOf(mergerMarker, StringComparison.Ordinal);
        if (mergerIdx >= 0)
        {
            var rest = line[(mergerIdx + mergerMarker.Length)..];
            var endQuote = rest.LastIndexOf('"');
            if (endQuote >= 0)
            {
                return rest[..endQuote];
            }
        }

        const string audioMarker = "[ExtractAudio] Destination: ";
        var audioIdx = line.IndexOf(audioMarker, StringComparison.Ordinal);
        if (audioIdx >= 0)
        {
            return line[(audioIdx + audioMarker.Length)..].Trim();
        }

        const string remuxMarker = "[VideoRemuxer] Remuxing video from ";
        var remuxIdx = line.IndexOf(remuxMarker, StringComparison.Ordinal);
        if (remuxIdx >= 0)
        {
            var rest = line[(remuxIdx + remuxMarker.Length)..];
            const string destMarker = "; Destination: ";
            var toIdx = rest.IndexOf(destMarker, StringComparison.Ordinal);
            if (toIdx >= 0)
            {
                return rest[(toIdx + destMarker.Length)..].Trim();
            }
        }

        return null;
    }

    public static string CleanErrorMessage(string raw)
    {
        var lines = raw
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        var errorLine = lines.LastOrDefault(l => l.Contains("ERROR:", StringComparison.Ordinal));
        if (errorLine is not null)
        {
            var stripped = errorLine.Replace("ERROR:", string.Empty, StringComparison.Ordinal).Trim();
            var lower = stripped.ToLowerInvariant();
            if (lower.Contains("sign in to confirm", StringComparison.Ordinal) ||
                lower.Contains("login required", StringComparison.Ordinal))
            {
                return "This video requires sign-in. Try enabling browser cookies in Settings.";
            }
            if (lower.Contains("could not copy chrome cookie database", StringComparison.Ordinal) ||
                lower.Contains("dpapi", StringComparison.Ordinal) ||
                lower.Contains("failed to decrypt", StringComparison.Ordinal))
            {
                return "Could not read browser cookies. Close the browser and retry, or try Firefox.";
            }
            if (lower.Contains("private video", StringComparison.Ordinal))
            {
                return "This video is private and cannot be downloaded.";
            }
            if (lower.Contains("video unavailable", StringComparison.Ordinal) ||
                lower.Contains("video is unavailable", StringComparison.Ordinal))
            {
                return "This video is unavailable or has been removed.";
            }
            if (lower.Contains("unsupported url", StringComparison.Ordinal))
            {
                return "This link is not supported by yt-dlp.";
            }
            return stripped;
        }

        return lines.LastOrDefault() ?? "Download failed. Please verify the link and try again.";
    }

    public static string FormatByteCount(long bytes)
    {
        if (bytes < 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unitIndex = 0;
        while (value >= 1000.0 && unitIndex < units.Length - 1)
        {
            value /= 1000.0;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{bytes} B"
            : $"{value.ToString(value >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture)} {units[unitIndex]}";
    }

    private static string? CleanField(string raw)
    {
        var lower = raw.ToLowerInvariant();
        if (raw.Length == 0 || lower is "na" or "n/a" or "none" or "unknown")
        {
            return null;
        }

        return raw;
    }

    private static double? TryParseDouble(string raw)
    {
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && double.IsFinite(val)
            ? val
            : null;
    }

    /// <summary>
    /// Reads the shorter side, which resolutions are named after: a vertical 1080x1920 video is 1080p.
    /// </summary>
    private static int ReadResolution(JsonElement element)
    {
        var height = ReadInt(element, "height");
        var width = ReadInt(element, "width");
        return width > 0 ? Math.Min(width, height) : height;
    }

    private static int ReadInt(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.Number &&
        property.TryGetInt32(out var value)
            ? value
            : 0;

    private static string? TryGetString(JsonElement obj, string propertyName)
    {
        return obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunCapturedAsync(
        string executable,
        IReadOnlyList<string> arguments,
        IDictionary<string, string> environment,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        ToolLocator.ApplyEnvironment(psi, environment);

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
        {
            throw new YtDlpException($"Failed to start {Path.GetFileName(executable)}.");
        }

        var outTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errTask = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore kill errors during cancellation.
            }
            throw;
        }

        var stdout = await outTask.ConfigureAwait(false);
        var stderr = await errTask.ConfigureAwait(false);
        return (process.ExitCode, stdout, stderr);
    }

    private static async Task ReadStreamLinesUtf8Async(
        Stream stream,
        Action<string> onLine,
        CancellationToken cancellationToken = default)
    {
        var lineBuffer = new Utf8LineBuffer();
        var chunk = new byte[8192];
        while (true)
        {
            var bytesRead = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (bytesRead <= 0) break;

            foreach (var line in lineBuffer.Append(chunk.AsSpan(0, bytesRead)))
            {
                onLine(line);
            }
        }

        foreach (var line in lineBuffer.Flush())
        {
            onLine(line);
        }
    }
}

/// <summary>
/// Buffers raw bytes and splits only on ASCII CR/LF bytes (which can never appear inside a
/// multi-byte UTF-8 sequence), decoding each line only once complete.
/// </summary>
public sealed class Utf8LineBuffer
{
    private readonly List<byte> _buffer = [];

    public List<string> Append(ReadOnlySpan<byte> data)
    {
        var lines = new List<string>();
        if (data.IsEmpty) return lines;

        var previousCount = _buffer.Count;
        foreach (var b in data)
        {
            _buffer.Add(b);
        }

        var lineStart = 0;
        for (var i = previousCount; i < _buffer.Count; i++)
        {
            var b = _buffer[i];
            if (b is 0x0A or 0x0D)
            {
                if (i > lineStart)
                {
                    var slice = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_buffer)[lineStart..i];
                    lines.Add(Encoding.UTF8.GetString(slice));
                }
                lineStart = i + 1;
            }
        }

        if (lineStart == _buffer.Count)
        {
            _buffer.Clear();
        }
        else if (lineStart > 0)
        {
            _buffer.RemoveRange(0, lineStart);
        }

        return lines;
    }

    public List<string> Flush()
    {
        if (_buffer.Count == 0) return [];
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_buffer);
        var line = Encoding.UTF8.GetString(span);
        _buffer.Clear();
        return [line];
    }
}

internal sealed class BoundedLines(int maxLines)
{
    private readonly object _lock = new();
    private readonly Queue<string> _lines = new();

    public void Append(string line)
    {
        lock (_lock)
        {
            _lines.Enqueue(line);
            while (_lines.Count > maxLines)
            {
                _lines.Dequeue();
            }
        }
    }

    public string Join()
    {
        lock (_lock)
        {
            return string.Join('\n', _lines);
        }
    }
}
