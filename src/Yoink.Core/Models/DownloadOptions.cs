namespace Yoink.Core.Models;

public enum VideoQuality
{
    Best,
    P2160,
    P1080,
    P720,
    P480,
    AudioOnly
}

public enum VideoContainer
{
    Mp4,
    Mov,
    Webm,
    Mkv,
    Original
}

public enum AudioFormat
{
    M4a,
    Mp3Low,
    Mp3High,
    Lossless
}

public sealed record DownloadOptions(
    VideoQuality Quality,
    VideoContainer Container,
    AudioFormat AudioFormat,
    string OutputDirectory,
    bool EmbedMetadata,
    bool EmbedThumbnail,
    bool DownloadSubtitles,
    bool UseBrowserCookies,
    string BrowserName
);

public static class DownloadOptionExtensions
{
    public static string Label(this VideoQuality quality) => quality switch
    {
        VideoQuality.Best => "Best Available",
        VideoQuality.P2160 => "4K (2160p)",
        VideoQuality.P1080 => "1080p HD",
        VideoQuality.P720 => "720p HD",
        VideoQuality.P480 => "480p",
        VideoQuality.AudioOnly => "Audio Only",
        _ => "Best Available"
    };

    public static string ShortLabel(this VideoQuality quality) => quality switch
    {
        VideoQuality.Best => "Best",
        VideoQuality.P2160 => "4K",
        VideoQuality.P1080 => "1080p",
        VideoQuality.P720 => "720p",
        VideoQuality.P480 => "480p",
        VideoQuality.AudioOnly => "Audio",
        _ => "Best"
    };

    public static bool IsAudioOnly(this VideoQuality quality) => quality == VideoQuality.AudioOnly;

    /// <summary>
    /// Builds a yt-dlp format selector string preferring high quality and compatible codecs.
    /// </summary>
    public static string ToYtDlpFormatSelector(this VideoQuality quality, VideoContainer container, bool hasFFmpeg)
    {
        if (quality == VideoQuality.AudioOnly)
        {
            return hasFFmpeg ? "bestaudio/best" : "bestaudio[ext=m4a]/bestaudio/best";
        }

        if (quality.MaxHeight() is not { } maxHeight)
        {
            return BuildVideoSelector(container, hasFFmpeg, sizeClause: string.Empty);
        }

        // Resolutions are named after the shorter side, which is the width for vertical videos.
        // "?" also accepts formats whose size the site doesn't report. When everything is above the
        // limit, the last selector applies and the "res:<limit>" sort picks the smallest one.
        return string.Join('/',
            BuildVideoSelector(container, hasFFmpeg, $"[aspect_ratio<1][width<=?{maxHeight}]"),
            BuildVideoSelector(container, hasFFmpeg, $"[height<=?{maxHeight}]"),
            BuildVideoSelector(container, hasFFmpeg, sizeClause: string.Empty));
    }

    /// <summary>
    /// Builds the yt-dlp format sort order, or null to keep yt-dlp's default. "res:480" means the
    /// largest resolution up to 480p or, if there is none, the smallest one above it.
    /// </summary>
    public static string? ToYtDlpFormatSort(this VideoQuality quality, VideoContainer container, bool hasFFmpeg)
    {
        if (quality == VideoQuality.AudioOnly)
        {
            return null;
        }

        var maxHeight = quality.MaxHeight();
        var resolution = maxHeight is null ? "res" : $"res:{maxHeight}";
        return (hasFFmpeg ? container : VideoContainer.Original) switch
        {
            VideoContainer.Mp4 => $"{resolution},ext:mp4:m4a",
            VideoContainer.Mov => $"vcodec:h264,{resolution},acodec:aac",
            VideoContainer.Webm => $"{resolution},ext:webm,vcodec:vp9,acodec:opus",
            _ => maxHeight is null ? null : $"lang,{resolution}"
        };
    }

    private static int? MaxHeight(this VideoQuality quality) => quality switch
    {
        VideoQuality.P2160 => 2160,
        VideoQuality.P1080 => 1080,
        VideoQuality.P720 => 720,
        VideoQuality.P480 => 480,
        _ => null
    };

    private static string BuildVideoSelector(VideoContainer container, bool hasFFmpeg, string sizeClause)
    {
        if (!hasFFmpeg)
        {
            var extension = container == VideoContainer.Webm ? "webm" : "mp4";
            return $"best{sizeClause}[ext={extension}]/best{sizeClause}";
        }

        return container switch
        {
            VideoContainer.Mov =>
                $"bv*{sizeClause}[vcodec^=avc]+ba[acodec^=mp4a]/bv*{sizeClause}[vcodec^=avc]+ba[ext=m4a]/b{sizeClause}[vcodec^=avc]/bv*{sizeClause}[ext=mp4]+ba[ext=m4a]/b{sizeClause}[ext=mp4]/bv*{sizeClause}+ba/b{sizeClause}",
            VideoContainer.Webm =>
                $"bv*{sizeClause}[ext=webm]+ba[ext=webm]/bv*{sizeClause}+ba/b{sizeClause}",
            _ => $"bv*{sizeClause}+ba/b{sizeClause}"
        };
    }

    public static string Label(this VideoContainer container) => container switch
    {
        VideoContainer.Mp4 => "MP4 (Compatible)",
        VideoContainer.Mov => "MOV (QuickTime)",
        VideoContainer.Webm => "WebM",
        VideoContainer.Mkv => "MKV",
        VideoContainer.Original => "Original",
        _ => "MP4 (Compatible)"
    };

    public static string ShortLabel(this VideoContainer container) => container switch
    {
        VideoContainer.Mp4 => "MP4",
        VideoContainer.Mov => "MOV",
        VideoContainer.Webm => "WebM",
        VideoContainer.Mkv => "MKV",
        VideoContainer.Original => "Auto",
        _ => "MP4"
    };

    public static bool SupportsEmbeddedSubtitles(this VideoContainer container) =>
        container is VideoContainer.Mp4 or VideoContainer.Webm or VideoContainer.Mkv;

    /// <summary>
    /// "Original" may turn out to be WebM, which can't hold cover art: yt-dlp would then report
    /// the finished download as failed.
    /// </summary>
    public static bool SupportsEmbeddedThumbnail(this VideoContainer container) =>
        container is not (VideoContainer.Webm or VideoContainer.Original);

    public static string Label(this AudioFormat format) => format switch
    {
        AudioFormat.M4a => "M4A (AAC)",
        AudioFormat.Mp3Low => "MP3 (Low — 128 kbps)",
        AudioFormat.Mp3High => "MP3 (High — 320 kbps)",
        AudioFormat.Lossless => "Lossless (FLAC)",
        _ => "M4A (AAC)"
    };

    public static string ShortLabel(this AudioFormat format) => format switch
    {
        AudioFormat.M4a => "M4A",
        AudioFormat.Mp3Low => "MP3 128k",
        AudioFormat.Mp3High => "MP3 320k",
        AudioFormat.Lossless => "FLAC",
        _ => "M4A"
    };

    public static string ToYtDlpAudioFormat(this AudioFormat format) => format switch
    {
        AudioFormat.M4a => "m4a",
        AudioFormat.Mp3Low or AudioFormat.Mp3High => "mp3",
        AudioFormat.Lossless => "flac",
        _ => "m4a"
    };

    public static string ToYtDlpAudioQuality(this AudioFormat format) => format switch
    {
        AudioFormat.M4a => "0",
        AudioFormat.Mp3Low => "128",
        AudioFormat.Mp3High => "320",
        AudioFormat.Lossless => "0",
        _ => "0"
    };
}
