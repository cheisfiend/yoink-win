using System.Text;
using Yoink.Core.Models;
using Yoink.Core.Services;
using Xunit;

namespace Yoink.Core.Tests;

public sealed class UrlClassifierTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("youtube.com/watch?v=abc123", "https://youtube.com/watch?v=abc123")]
    [InlineData("Check this out: https://youtu.be/dQw4w9WgXcQ!", "https://youtu.be/dQw4w9WgXcQ")]
    [InlineData("  https://x.com/user/status/12345  ", "https://x.com/user/status/12345")]
    [InlineData("https://youtu.be/abc Check this out", "https://youtu.be/abc")]
    [InlineData("https://youtu.be/abc\nhttps://youtu.be/def", "https://youtu.be/abc")]
    [InlineData("see https://en.example.org/wiki/A_(b)", "https://en.example.org/wiki/A_(b)")]
    [InlineData("(https://youtu.be/abc).", "https://youtu.be/abc")]
    public void ExtractValidUrl_ReturnsNormalizedUrl(string input, string expected)
    {
        Assert.Equal(expected, UrlClassifier.ExtractValidUrl(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("example.com/video\nmore text")]
    [InlineData("ftp://example.com/file")]
    [InlineData("https://localhost/video")]
    public void ExtractValidUrl_RejectsInvalidInput(string? input)
    {
        Assert.Null(UrlClassifier.ExtractValidUrl(input));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=1", VideoPlatform.YouTube)]
    [InlineData("https://youtu.be/1", VideoPlatform.YouTube)]
    [InlineData("https://www.tiktok.com/@a/video/1", VideoPlatform.TikTok)]
    [InlineData("https://www.instagram.com/reel/abc/", VideoPlatform.Instagram)]
    [InlineData("https://x.com/foo/status/123", VideoPlatform.Twitter)]
    [InlineData("https://twitter.com/foo/status/123", VideoPlatform.Twitter)]
    [InlineData("https://www.reddit.com/r/videos/comments/abc/", VideoPlatform.Reddit)]
    [InlineData("https://vimeo.com/12345", VideoPlatform.Vimeo)]
    [InlineData("https://www.twitch.tv/videos/12345", VideoPlatform.Twitch)]
    [InlineData("https://fb.watch/abc/", VideoPlatform.Facebook)]
    [InlineData("https://www.threads.net/@a/post/1", VideoPlatform.Threads)]
    [InlineData("https://example.org/video.mp4", VideoPlatform.Other)]
    public void Classify_DetectsPlatform(string url, VideoPlatform expected)
    {
        Assert.Equal(expected, UrlClassifier.Classify(url));
    }
}

public sealed class DownloadOptionsTests
{
    [Fact]
    public void FormatSelectors_HandleAudioAndVideoWithAndWithoutFFmpeg()
    {
        Assert.Equal("bestaudio/best", VideoQuality.AudioOnly.ToYtDlpFormatSelector(VideoContainer.Mp4, hasFFmpeg: true));
        Assert.Equal("bestaudio[ext=m4a]/bestaudio/best", VideoQuality.AudioOnly.ToYtDlpFormatSelector(VideoContainer.Mp4, hasFFmpeg: false));
        Assert.Equal("best[aspect_ratio<1][width<=?1080][ext=mp4]/best[aspect_ratio<1][width<=?1080]/" +
            "best[height<=?1080][ext=mp4]/best[height<=?1080]/best[ext=mp4]/best", VideoQuality.P1080.ToYtDlpFormatSelector(VideoContainer.Mp4, hasFFmpeg: false));
        Assert.Equal("best[aspect_ratio<1][width<=?720][ext=webm]/best[aspect_ratio<1][width<=?720]/" +
            "best[height<=?720][ext=webm]/best[height<=?720]/best[ext=webm]/best", VideoQuality.P720.ToYtDlpFormatSelector(VideoContainer.Webm, hasFFmpeg: false));
        Assert.Equal("bv*[aspect_ratio<1][width<=?2160]+ba/b[aspect_ratio<1][width<=?2160]/" +
            "bv*[height<=?2160]+ba/b[height<=?2160]/bv*+ba/b", VideoQuality.P2160.ToYtDlpFormatSelector(VideoContainer.Mp4, hasFFmpeg: true));
        Assert.Contains("[vcodec^=avc]", VideoQuality.Best.ToYtDlpFormatSelector(VideoContainer.Mov, hasFFmpeg: true));
        Assert.Contains("[ext=webm]", VideoQuality.P1080.ToYtDlpFormatSelector(VideoContainer.Webm, hasFFmpeg: true));
    }

    [Fact]
    public void AudioFormat_MapsQualityAndContainer()
    {
        Assert.Equal("mp3", AudioFormat.Mp3Low.ToYtDlpAudioFormat());
        Assert.Equal("128", AudioFormat.Mp3Low.ToYtDlpAudioQuality());
        Assert.Equal("mp3", AudioFormat.Mp3High.ToYtDlpAudioFormat());
        Assert.Equal("320", AudioFormat.Mp3High.ToYtDlpAudioQuality());
        Assert.Equal("flac", AudioFormat.Lossless.ToYtDlpAudioFormat());
        Assert.Equal("m4a", AudioFormat.M4a.ToYtDlpAudioFormat());
    }
}

public sealed class YtDlpServiceTests
{
    [Fact]
    public void BuildDownloadArguments_IncludesExpectedFlagsForMp4WithFFmpeg()
    {
        var toolsDir = Path.Combine(Path.GetTempPath(), "yoink-tools");
        var tools = new ToolPaths(
            Path.Combine(toolsDir, "yt-dlp.exe"),
            Path.Combine(toolsDir, "ffmpeg", "ffmpeg.exe"),
            null,
            null);
        var options = new DownloadOptions(
            Quality: VideoQuality.P1080,
            Container: VideoContainer.Mp4,
            AudioFormat: AudioFormat.M4a,
            OutputDirectory: Path.Combine(Path.GetTempPath(), "yoink-downloads"),
            EmbedMetadata: true,
            EmbedThumbnail: true,
            DownloadSubtitles: true,
            UseBrowserCookies: true,
            BrowserName: "edge"
        );

        var args = YtDlpService.BuildDownloadArguments(options, tools);

        Assert.Contains("--no-quiet", args);
        Assert.Equal("utf-8", args[args.IndexOf("--encoding") + 1]);
        Assert.Contains("--ffmpeg-location", args);
        Assert.Contains("--merge-output-format", args);
        Assert.Contains("mp4", args);
        Assert.Contains("--embed-metadata", args);
        Assert.Contains("--embed-thumbnail", args);
        Assert.Contains("--sub-langs", args);
        Assert.Contains("en,en-orig,en-US,en-GB", args);
        Assert.DoesNotContain("en.*", args);
        Assert.Contains("--embed-subs", args);
        Assert.Contains("--cookies-from-browser", args);
        Assert.Contains("edge", args);
    }

    [Fact]
    public void BuildDownloadArguments_SkipsThumbnailForWebmAndUsesRecode()
    {
        var tools = new ToolPaths("yt-dlp", "ffmpeg", null, null);
        var options = new DownloadOptions(
            Quality: VideoQuality.Best,
            Container: VideoContainer.Webm,
            AudioFormat: AudioFormat.M4a,
            OutputDirectory: "/tmp",
            EmbedMetadata: false,
            EmbedThumbnail: true,
            DownloadSubtitles: false,
            UseBrowserCookies: false,
            BrowserName: "edge"
        );

        var args = YtDlpService.BuildDownloadArguments(options, tools);

        Assert.Contains("--recode-video", args);
        Assert.Contains("webm", args);
        Assert.DoesNotContain("--embed-thumbnail", args);
    }

    [Theory]
    [InlineData(VideoQuality.P480, VideoContainer.Mp4, true, "res:480,ext:mp4:m4a")]
    [InlineData(VideoQuality.P720, VideoContainer.Mov, true, "vcodec:h264,res:720,acodec:aac")]
    [InlineData(VideoQuality.P1080, VideoContainer.Webm, true, "res:1080,ext:webm,vcodec:vp9,acodec:opus")]
    [InlineData(VideoQuality.P2160, VideoContainer.Mkv, true, "lang,res:2160")]
    [InlineData(VideoQuality.P480, VideoContainer.Mp4, false, "lang,res:480")]
    [InlineData(VideoQuality.Best, VideoContainer.Mp4, true, "res,ext:mp4:m4a")]
    [InlineData(VideoQuality.Best, VideoContainer.Mkv, true, null)]
    [InlineData(VideoQuality.Best, VideoContainer.Mp4, false, null)]
    [InlineData(VideoQuality.AudioOnly, VideoContainer.Mp4, true, null)]
    public void ToYtDlpFormatSort_PrefersClosestResolutionToLimit(
        VideoQuality quality, VideoContainer container, bool hasFFmpeg, string? expected)
    {
        Assert.Equal(expected, quality.ToYtDlpFormatSort(container, hasFFmpeg));

        var args = YtDlpService.BuildDownloadArguments(
            new DownloadOptions(quality, container, AudioFormat.M4a, "/tmp", true, true, false, false, "edge"),
            new ToolPaths("yt-dlp", hasFFmpeg ? "ffmpeg" : null, null, null));
        var sortIndex = args.IndexOf("-S");
        Assert.Equal(expected, sortIndex < 0 ? null : args[sortIndex + 1]);
        Assert.Equal(sortIndex, args.LastIndexOf("-S"));
    }

    [Fact]
    public void BuildDownloadArguments_SkipsThumbnailForOriginal()
    {
        var args = BuildArgs(new ToolPaths("yt-dlp", "ffmpeg", null, null), VideoContainer.Original);
        Assert.DoesNotContain("--embed-thumbnail", args);
    }

    [Theory]
    [InlineData("node.exe", "2025.11.12", true)]
    [InlineData("node.exe", "2026.12.12.232900", true)]
    [InlineData("node", "2026.01.01", true)]
    [InlineData("node.exe", "2025.10.22", false)]
    [InlineData("node.exe", null, false)]
    [InlineData("node.exe", "unknown", false)]
    [InlineData("deno.exe", "2026.12.12", false)]
    [InlineData(null, "2026.12.12", false)]
    public void BuildDownloadArguments_EnablesNodeOnlyWhenNeededAndSupported(string? runtime, string? version, bool expected)
    {
        var args = BuildArgs(new ToolPaths("yt-dlp", null, null, runtime, version), VideoContainer.Mp4);
        Assert.Equal(expected, args.Contains("--js-runtimes"));
        Assert.Equal(expected, args.Contains($"node:{runtime}"));
    }

    [Theory]
    [InlineData(30, 149)]
    [InlineData(77, 102)]
    [InlineData(3, 176)]
    [InlineData(300, 20)]
    public void BuildOutputTemplate_ShrinksTitleForDeepFolders(int folderLength, int expectedTitleBytes)
    {
        var template = YtDlpService.BuildOutputTemplate(new string('a', folderLength));
        Assert.Equal($"%(title).{expectedTitleBytes}B [%(id).40s].%(ext)s", template);
    }

    [Fact]
    public void DescribeUpdateResult_DoesNotReportFailureAsSuccess()
    {
        const string upToDate = "yt-dlp is up to date.";
        Assert.Equal(upToDate, YtDlpService.DescribeUpdateResult(0, viaWinget: false, ""));
        Assert.Equal(upToDate, YtDlpService.DescribeUpdateResult(YtDlpService.WingetNoUpdateAvailable, viaWinget: true, ""));
        Assert.StartsWith("Could not update", YtDlpService.DescribeUpdateResult(1, viaWinget: true, ""));
        Assert.Equal("Could not update yt-dlp.", YtDlpService.DescribeUpdateResult(-1, viaWinget: false, ""));
        Assert.Equal(
            "Could not update yt-dlp: Unable to write to yt-dlp.exe",
            YtDlpService.DescribeUpdateResult(100, viaWinget: false, "Updating\nERROR: Unable to write to yt-dlp.exe"));
    }

    private static List<string> BuildArgs(ToolPaths tools, VideoContainer container) =>
        YtDlpService.BuildDownloadArguments(
            new DownloadOptions(VideoQuality.Best, container, AudioFormat.M4a, "/tmp", true, true, false, false, "edge"),
            tools);

    [Fact]
    public void ParseProgressTemplate_ComputesFractionAndMetadata()
    {
        var parsed = YtDlpService.ParseProgressTemplate("524288|1048576|NA|50.0%|4.20MiB/s|00:05");
        Assert.NotNull(parsed);
        Assert.Equal(0.5, parsed.Fraction, 3);
        Assert.Equal("4.20MiB/s", parsed.Speed);
        Assert.Equal("00:05", parsed.Eta);
        Assert.Equal("1 MB", parsed.TotalSize);
    }

    [Fact]
    public void ParseStandardProgressLine_ParsesFallbackFormat()
    {
        var parsed = YtDlpService.ParseStandardProgressLine("[download]  42.5% of ~  12.40MiB at  3.10MiB/s ETA 00:04");
        Assert.NotNull(parsed);
        Assert.Equal(0.425, parsed.Fraction, 3);
        Assert.Equal("3.10MiB/s", parsed.Speed);
        Assert.Equal("00:04", parsed.Eta);
        Assert.Equal("12.40MiB", parsed.TotalSize);
    }

    [Fact]
    public void ExtractFilePath_HandlesWindowsAndUnixPaths()
    {
        var merged = YtDlpService.ExtractFilePath("""[Merger] Merging formats into "C:\Users\Alice\Downloads\My Video [abc].mp4" """);
        Assert.Equal(@"C:\Users\Alice\Downloads\My Video [abc].mp4", merged);

        var audio = YtDlpService.ExtractFilePath(@"[ExtractAudio] Destination: C:\Users\Alice\Music\Track.mp3");
        Assert.Equal(@"C:\Users\Alice\Music\Track.mp3", audio);

        var remux = YtDlpService.ExtractFilePath("[VideoRemuxer] Remuxing video from a.mkv; Destination: a.mov");
        Assert.Equal("a.mov", remux);
    }

    [Fact]
    public void Utf8LineBuffer_PreservesSplitMultiByteCharacters()
    {
        // "日本語 🎬" encoded as UTF-8, split right through the middle of multi-byte characters.
        var fullLine = "__YOINK_FILE__:日本語 🎬 [id].mp4\r\n";
        var bytes = Encoding.UTF8.GetBytes(fullLine);

        var buffer = new Utf8LineBuffer();
        var collected = new List<string>();
        foreach (var chunk in bytes.Chunk(3))
        {
            collected.AddRange(buffer.Append(chunk));
        }
        collected.AddRange(buffer.Flush());

        Assert.Single(collected);
        Assert.Equal("__YOINK_FILE__:日本語 🎬 [id].mp4", collected[0]);
    }

    [Theory]
    [InlineData("""{"title":"T","width":1080,"height":1920}""", "1080p")]
    [InlineData("""{"title":"T","formats":[{"width":720,"height":1280},{"width":1080,"height":1920}]}""", "1080p")]
    [InlineData("""{"title":"T","width":1920,"height":1080}""", "1080p")]
    [InlineData("""{"title":"T","width":null,"height":720}""", "720p")]
    [InlineData("""{"title":"T","width":1280}""", null)]
    public void ParseMetadataJson_NamesResolutionAfterShorterSide(string json, string? expected)
    {
        Assert.Equal(expected, YtDlpService.ParseMetadataJson("https://example.com/v", json).ResolutionLabel);
    }

    [Fact]
    public void ParseMetadataJson_ExtractsMaxHeightAndFields()
    {
        const string stdout = """
            WARNING: something before json
            {"title":"Demo Video","uploader":"Alice","duration":3725,"thumbnail":"https://example.com/t.jpg","height":720,"formats":[{"height":1080},{"height":2160}]}
            """;

        var meta = YtDlpService.ParseMetadataJson("https://www.youtube.com/watch?v=123", stdout);

        Assert.Equal("Demo Video", meta.Title);
        Assert.Equal("Alice", meta.Uploader);
        Assert.Equal("1:02:05", meta.FormattedDuration);
        Assert.Equal("4K", meta.ResolutionLabel);
        Assert.Equal(VideoPlatform.YouTube, meta.Platform);
    }

    [Fact]
    public void CleanErrorMessage_ReturnsFriendlyMessages()
    {
        Assert.Contains("sign-in", YtDlpService.CleanErrorMessage("ERROR: Sign in to confirm you're not a bot"));
        Assert.Contains("browser cookies", YtDlpService.CleanErrorMessage("ERROR: Could not copy Chrome cookie database"));
        Assert.Contains("private", YtDlpService.CleanErrorMessage("ERROR: Private video"));
        Assert.Equal("This video is unavailable or has been removed.", YtDlpService.CleanErrorMessage("ERROR: [youtube] 00000000000: This video is unavailable"));
    }

    [Fact]
    public void DownloadItem_ShowProgressPercent_HiddenWhenIndeterminateOrInactive()
    {
        var item = new DownloadItem(
            "https://www.youtube.com/watch?v=jNQXAC9IVRw",
            VideoPlatform.YouTube,
            VideoQuality.Best,
            VideoContainer.Mp4,
            AudioFormat.M4a,
            Path.GetTempPath());

        Assert.False(item.ShowProgressPercent);

        item.State = DownloadStateKind.Downloading;
        Assert.False(item.ShowProgressPercent);

        item.Progress = 0.42;
        Assert.True(item.ShowProgressPercent);

        item.State = DownloadStateKind.Processing;
        Assert.False(item.ShowProgressPercent);

        item.State = DownloadStateKind.Completed;
        Assert.False(item.ShowProgressPercent);
    }
}

public sealed class ToolLocatorAndSettingsTests
{
    [Fact]
    public void GetCandidateFileNames_IncludesExeOnWindows()
    {
        // Batch files are deliberately excluded: cmd.exe would run anything after "&" in a link.
        Assert.Equal(["yt-dlp.exe"], ToolLocator.GetCandidateFileNames("yt-dlp", isWindows: true));

        var unixCandidates = ToolLocator.GetCandidateFileNames("yt-dlp", isWindows: false);
        Assert.Equal(["yt-dlp"], unixCandidates);
    }

    [Theory]
    [InlineData("yt-dlp.exe", true, true)]
    [InlineData("YT-DLP.EXE", true, true)]
    [InlineData("yt-dlp.cmd", true, false)]
    [InlineData("yt-dlp.bat", true, false)]
    [InlineData("yt-dlp", true, false)]
    [InlineData("yt-dlp", false, true)]
    public void IsAllowedExecutable_OnlyAllowsExeOnWindows(string path, bool isWindows, bool expected)
    {
        Assert.Equal(expected, ToolLocator.IsAllowedExecutable(path, isWindows));
    }

    [Fact]
    public void AbbreviatePath_OnlyMatchesWholeFolderNames()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal("~/Videos", SettingsStore.AbbreviatePath(home + "/Videos"));
        Assert.Equal(home + "by/Videos", SettingsStore.AbbreviatePath(home + "by/Videos"));
    }

    [Fact]
    public void SettingsStore_KeepsOtherSettingsWhenSomeAreInvalid()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempFile, """
                {"DownloadDirectoryPath":"D:\\Videos","DefaultQuality":"P1440","DefaultContainer":99,
                 "BrowserName":null,"EmbedMetadata":"yes","DownloadSubtitles":true}
                """);
            var loaded = new SettingsStore(tempFile).Load();

            Assert.Equal(@"D:\Videos", loaded.DownloadDirectoryPath);
            Assert.True(loaded.DownloadSubtitles);
            Assert.Equal(VideoQuality.Best, loaded.DefaultQuality);
            Assert.Equal(VideoContainer.Mp4, loaded.DefaultContainer);
            Assert.Equal("edge", loaded.BrowserName);
            Assert.True(loaded.EmbedMetadata);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void SettingsStore_RoundTripsSettings()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"yoink-settings-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tempFile);
            var original = new AppSettings
            {
                DownloadDirectoryPath = @"C:\Videos",
                DefaultQuality = VideoQuality.P1080,
                DefaultContainer = VideoContainer.Mkv,
                DefaultAudioFormat = AudioFormat.Mp3High,
                DownloadSubtitles = true,
                BrowserName = "firefox"
            };

            store.Save(original);
            var loaded = store.Load();

            Assert.Equal(@"C:\Videos", loaded.DownloadDirectoryPath);
            Assert.Equal(VideoQuality.P1080, loaded.DefaultQuality);
            Assert.Equal(VideoContainer.Mkv, loaded.DefaultContainer);
            Assert.Equal(AudioFormat.Mp3High, loaded.DefaultAudioFormat);
            Assert.True(loaded.DownloadSubtitles);
            Assert.Equal("firefox", loaded.BrowserName);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
