using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Yoink.Core.Services;

public sealed record ToolPaths(
    string? YtDlp,
    string? FFmpeg,
    string? Winget,
    string? JsRuntime,
    string? YtDlpVersion = null
)
{
    public bool HasYtDlp => !string.IsNullOrEmpty(YtDlp);
    public bool HasFFmpeg => !string.IsNullOrEmpty(FFmpeg);
    public bool HasWinget => !string.IsNullOrEmpty(Winget);

    public bool UsesNodeRuntime =>
        "node".Equals(Path.GetFileNameWithoutExtension(JsRuntime), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// --js-runtimes was added in yt-dlp 2025.11.12; older versions reject it and fail outright,
    /// so an unknown version counts as unsupported.
    /// </summary>
    public bool SupportsJsRuntimeOption
    {
        get
        {
            var parts = (YtDlpVersion ?? string.Empty).Trim().Split('.');
            return parts.Length >= 3
                && int.TryParse(parts[0], out var year)
                && int.TryParse(parts[1], out var month)
                && int.TryParse(parts[2], out var day)
                && (year, month, day).CompareTo((2025, 11, 12)) >= 0;
        }
    }

    public string? FFmpegDirectory =>
        string.IsNullOrEmpty(FFmpeg) ? null : Path.GetDirectoryName(FFmpeg);

    /// <summary>
    /// Builds an environment dictionary with standard tool directories included in PATH
    /// so GUI-launched subprocesses can always find ffmpeg, ffprobe, deno, node, and yt-dlp.
    /// </summary>
    public Dictionary<string, string> BuildEnvironment()
    {
        var env = new Dictionary<string, string>(
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal);

        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                env[key] = value;
            }
        }

        var separator = Path.PathSeparator;
        var comparer = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var searchDirs = new List<string>(ToolLocator.GetStandardSearchDirectories());
        foreach (var toolPath in new[] { YtDlp, FFmpeg, Winget, JsRuntime })
        {
            if (!string.IsNullOrEmpty(toolPath))
            {
                var dir = Path.GetDirectoryName(toolPath);
                if (!string.IsNullOrEmpty(dir) && !searchDirs.Contains(dir, comparer))
                {
                    searchDirs.Insert(0, dir);
                }
            }
        }

        if (env.TryGetValue("PATH", out var existingPath) && !string.IsNullOrEmpty(existingPath))
        {
            foreach (var part in existingPath.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!searchDirs.Contains(part, comparer))
                {
                    searchDirs.Add(part);
                }
            }
        }

        env["PATH"] = string.Join(separator, searchDirs);
        env["PYTHONUNBUFFERED"] = "1";
        env["PYTHONUTF8"] = "1";
        return env;
    }
}

public static class ToolLocator
{
    public static IReadOnlyList<string> GetStandardSearchDirectories()
    {
        var dirs = new List<string>();
        var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        if (isWindows)
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            if (!string.IsNullOrEmpty(localAppData))
            {
                dirs.Add(Path.Combine(localAppData, "Yoink", "bin"));
                dirs.Add(Path.Combine(localAppData, "Microsoft", "WinGet", "Links"));
                dirs.Add(Path.Combine(localAppData, "Microsoft", "WindowsApps"));
                dirs.Add(Path.Combine(localAppData, "Programs", "yt-dlp"));
                dirs.Add(Path.Combine(localAppData, "Programs", "ffmpeg", "bin"));
            }

            if (!string.IsNullOrEmpty(userProfile))
            {
                dirs.Add(Path.Combine(userProfile, "scoop", "shims"));
                dirs.Add(Path.Combine(userProfile, ".deno", "bin"));
                dirs.Add(Path.Combine(userProfile, ".local", "bin"));
            }

            if (!string.IsNullOrEmpty(appData))
            {
                dirs.Add(Path.Combine(appData, "npm"));
            }

            dirs.Add(@"C:\ProgramData\chocolatey\bin");
            dirs.Add(@"C:\ffmpeg\bin");
            dirs.Add(@"C:\yt-dlp");

            if (!string.IsNullOrEmpty(programFiles))
            {
                dirs.Add(Path.Combine(programFiles, "ffmpeg", "bin"));
                dirs.Add(Path.Combine(programFiles, "nodejs"));
            }
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                dirs.Add(Path.Combine(home, ".local", "share", "Yoink", "bin"));
                dirs.Add(Path.Combine(home, ".local", "bin"));
                dirs.Add(Path.Combine(home, ".deno", "bin"));
            }

            dirs.Add("/opt/homebrew/bin");
            dirs.Add("/usr/local/bin");
            dirs.Add("/usr/bin");
            dirs.Add("/bin");
        }

        return dirs;
    }

    public static ToolPaths LocateAll(string customYtDlpPath = "", string customFFmpegPath = "")
    {
        var ytDlp = FindExecutable("yt-dlp", customYtDlpPath);
        var ffmpeg = FindExecutable("ffmpeg", customFFmpegPath);
        var winget = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? FindExecutable("winget", string.Empty)
            : null;
        var jsRuntime = FindExecutable("deno", string.Empty) ?? FindExecutable("node", string.Empty);

        return new ToolPaths(ytDlp, ffmpeg, winget, jsRuntime);
    }

    public static string? FindExecutable(string name, string customPath = "", IEnumerable<string>? additionalSearchDirectories = null)
    {
        var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        if (!string.IsNullOrWhiteSpace(customPath))
        {
            var expanded = ExpandPath(customPath.Trim());
            if (IsAllowedExecutable(expanded, isWindows) && File.Exists(expanded))
            {
                return Path.GetFullPath(expanded);
            }
        }

        var comparer = isWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var dirs = new List<string>();
        if (additionalSearchDirectories is not null)
        {
            dirs.AddRange(additionalSearchDirectories);
        }
        else
        {
            dirs.AddRange(GetStandardSearchDirectories());

            var envPath = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(envPath))
            {
                foreach (var part in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!dirs.Contains(part, comparer))
                    {
                        dirs.Add(part);
                    }
                }
            }
        }

        var candidateNames = GetCandidateFileNames(name, isWindows);

        foreach (var dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            foreach (var candidateName in candidateNames)
            {
                var candidate = Path.Combine(dir, candidateName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        // On Windows, winget sometimes extracts portable zips (e.g. Gyan.FFmpeg) into Packages without updating Links.
        if (isWindows && additionalSearchDirectories is null)
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var wingetPackages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(wingetPackages))
            {
                foreach (var candidateName in candidateNames)
                {
                    var match = TryFindInWingetPackages(wingetPackages, name, candidateName);
                    if (match is not null)
                    {
                        return match;
                    }
                }
            }
        }

        return null;
    }

    public static IReadOnlyList<string> GetCandidateFileNames(string name, bool isWindows)
    {
        if (!isWindows)
        {
            return [name];
        }

        return [$"{name}.exe"];
    }

    /// <summary>
    /// Only .exe files may be launched on Windows. Batch files run through cmd.exe, which would
    /// treat characters such as &amp; in a pasted link as the start of another command.
    /// </summary>
    public static bool IsAllowedExecutable(string path, bool isWindows) =>
        !isWindows || Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    private static string? TryFindInWingetPackages(string wingetPackagesDir, string toolName, string fileName)
    {
        try
        {
            var searchPattern = toolName.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase)
                ? "*FFmpeg*"
                : $"*{toolName}*";

            foreach (var packageDir in Directory.EnumerateDirectories(wingetPackagesDir, searchPattern))
            {
                var direct = Path.Combine(packageDir, fileName);
                if (File.Exists(direct)) return direct;

                var bin = Path.Combine(packageDir, "bin", fileName);
                if (File.Exists(bin)) return bin;

                foreach (var subDir in Directory.EnumerateDirectories(packageDir))
                {
                    var nested = Path.Combine(subDir, fileName);
                    if (File.Exists(nested)) return nested;

                    var nestedBin = Path.Combine(subDir, "bin", fileName);
                    if (File.Exists(nestedBin)) return nestedBin;
                }
            }
        }
        catch
        {
            // Ignore unreadable package directories.
        }

        return null;
    }

    public static string ExpandPath(string rawPath)
    {
        var expanded = Environment.ExpandEnvironmentVariables(rawPath);
        if (expanded.StartsWith("~/", StringComparison.Ordinal) || expanded.StartsWith("~\\", StringComparison.Ordinal))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            expanded = Path.Combine(home, expanded[2..]);
        }

        return expanded;
    }

    public static async Task<string?> ReadVersionAsync(
        string executablePath,
        string[]? arguments = null,
        ToolPaths? tools = null,
        CancellationToken cancellationToken = default)
    {
        var args = arguments ?? ["--version"];
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };

            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            if (tools is not null)
            {
                ApplyEnvironment(psi, tools.BuildEnvironment());
            }

            using var process = Process.Start(psi);
            if (process is null) return null;

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            var text = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            var firstLine = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return firstLine?.Trim();
        }
        catch
        {
            return null;
        }
    }

    internal static void ApplyEnvironment(ProcessStartInfo psi, IDictionary<string, string> environment)
    {
        psi.Environment.Clear();
        foreach (var (key, value) in environment)
        {
            psi.Environment[key] = value;
        }
    }
}
