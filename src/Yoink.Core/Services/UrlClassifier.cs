using System.Text.RegularExpressions;
using Yoink.Core.Models;

namespace Yoink.Core.Services;

public static partial class UrlClassifier
{
    [GeneratedRegex(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HttpUrlRegex();

    public static string? ExtractValidUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();

        // Direct URL check. Uri accepts embedded whitespace and would escape any trailing text into the link.
        if (!trimmed.Any(char.IsWhiteSpace) && Validate(trimmed) is { } direct)
        {
            return direct;
        }

        // If pasted text contains surrounding words, grab the first http(s) URL.
        var match = HttpUrlRegex().Match(trimmed);
        if (match.Success)
        {
            // Strip common trailing punctuation pasted from prose/chat.
            var candidate = TrimTrailingPunctuation(match.Value);
            if (Validate(candidate) is { } extracted)
            {
                return extracted;
            }
        }

        // Handle bare domains like youtube.com/watch?v=...
        if (!trimmed.Any(char.IsWhiteSpace) && trimmed.Contains('.') && !trimmed.Contains("://", StringComparison.Ordinal))
        {
            return Validate($"https://{trimmed}");
        }

        return null;
    }

    public static VideoPlatform Classify(string urlString)
    {
        if (!Uri.TryCreate(urlString, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return VideoPlatform.Other;
        }

        var host = uri.Host.ToLowerInvariant();

        if (MatchesDomain(host, "youtube.com") ||
            MatchesDomain(host, "youtu.be") ||
            MatchesDomain(host, "youtube-nocookie.com"))
        {
            return VideoPlatform.YouTube;
        }
        if (MatchesDomain(host, "tiktok.com"))
        {
            return VideoPlatform.TikTok;
        }
        if (MatchesDomain(host, "instagram.com") ||
            MatchesDomain(host, "instagr.am"))
        {
            return VideoPlatform.Instagram;
        }
        if (MatchesDomain(host, "x.com") ||
            MatchesDomain(host, "twitter.com") ||
            MatchesDomain(host, "t.co"))
        {
            return VideoPlatform.Twitter;
        }
        if (MatchesDomain(host, "reddit.com") ||
            MatchesDomain(host, "redd.it"))
        {
            return VideoPlatform.Reddit;
        }
        if (MatchesDomain(host, "vimeo.com"))
        {
            return VideoPlatform.Vimeo;
        }
        if (MatchesDomain(host, "twitch.tv"))
        {
            return VideoPlatform.Twitch;
        }
        if (MatchesDomain(host, "facebook.com") ||
            MatchesDomain(host, "fb.watch") ||
            MatchesDomain(host, "fb.com"))
        {
            return VideoPlatform.Facebook;
        }
        if (MatchesDomain(host, "threads.net") ||
            MatchesDomain(host, "threads.com"))
        {
            return VideoPlatform.Threads;
        }

        return VideoPlatform.Other;
    }

    private static bool MatchesDomain(string host, string domain) =>
        host.Equals(domain, StringComparison.Ordinal) ||
        host.EndsWith("." + domain, StringComparison.Ordinal);

    private static string TrimTrailingPunctuation(string url)
    {
        while (url.Length > 0)
        {
            var last = url[^1];
            var isUnmatchedBracket =
                (last == ')' && url.Count(c => c == ')') > url.Count(c => c == '(')) ||
                (last == ']' && url.Count(c => c == ']') > url.Count(c => c == '['));
            if (last is not ('.' or ',' or ';' or '!' or '?') && !isUnmatchedBracket)
            {
                break;
            }

            url = url[..^1];
        }

        return url;
    }

    private static string? Validate(string candidate)
    {
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is not ("http" or "https"))
        {
            return null;
        }

        if (string.IsNullOrEmpty(uri.Host) || !uri.Host.Contains('.'))
        {
            return null;
        }

        return uri.AbsoluteUri;
    }
}
