namespace Yoink.Core.Models;

public enum VideoPlatform
{
    YouTube,
    TikTok,
    Instagram,
    Twitter,
    Reddit,
    Vimeo,
    Twitch,
    Facebook,
    Threads,
    Other
}

public static class VideoPlatformExtensions
{
    public static string DisplayName(this VideoPlatform platform) => platform switch
    {
        VideoPlatform.YouTube => "YouTube",
        VideoPlatform.TikTok => "TikTok",
        VideoPlatform.Instagram => "Instagram",
        VideoPlatform.Twitter => "X / Twitter",
        VideoPlatform.Reddit => "Reddit",
        VideoPlatform.Vimeo => "Vimeo",
        VideoPlatform.Twitch => "Twitch",
        VideoPlatform.Facebook => "Facebook",
        VideoPlatform.Threads => "Threads",
        _ => "Video"
    };
}
