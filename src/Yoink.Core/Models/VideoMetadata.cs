namespace Yoink.Core.Models;

public sealed record VideoMetadata(
    string Url,
    string Title,
    string? Uploader,
    double? DurationSeconds,
    Uri? ThumbnailUrl,
    int? MaxHeight,
    VideoPlatform Platform
)
{
    public string? FormattedDuration
    {
        get
        {
            if (DurationSeconds is not { } d || !double.IsFinite(d) || d <= 0)
            {
                return null;
            }

            var total = (int)Math.Round(d);
            var hours = total / 3600;
            var minutes = (total % 3600) / 60;
            var seconds = total % 60;
            return hours > 0
                ? $"{hours}:{minutes:D2}:{seconds:D2}"
                : $"{minutes}:{seconds:D2}";
        }
    }

    public string? ResolutionLabel
    {
        get
        {
            if (MaxHeight is not { } h || h <= 0)
            {
                return null;
            }

            if (h >= 2160) return "4K";
            if (h >= 1440) return "1440p";
            return $"{h}p";
        }
    }
}
