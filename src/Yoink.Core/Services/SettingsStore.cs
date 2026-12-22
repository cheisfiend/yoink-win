using System.Text.Json;
using System.Text.Json.Serialization;
using Yoink.Core.Models;

namespace Yoink.Core.Services;

public sealed class AppSettings
{
    public string DownloadDirectoryPath { get; set; } = string.Empty;
    public VideoQuality DefaultQuality { get; set; } = VideoQuality.Best;
    public VideoContainer DefaultContainer { get; set; } = VideoContainer.Mp4;
    public AudioFormat DefaultAudioFormat { get; set; } = AudioFormat.M4a;
    public bool EmbedMetadata { get; set; } = true;
    public bool EmbedThumbnail { get; set; } = true;
    public bool DownloadSubtitles { get; set; } = false;
    public bool UseBrowserCookies { get; set; } = false;
    public string BrowserName { get; set; } = "edge";
    public bool AutoFetchPreview { get; set; } = true;
    public string CustomYtDlpPath { get; set; } = string.Empty;
    public string CustomFFmpegPath { get; set; } = string.Empty;
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string FilePath { get; }

    public SettingsStore(string? customFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customFilePath))
        {
            FilePath = customFilePath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            FilePath = Path.Combine(appData, "Yoink", "settings.json");
        }
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, SerializerOptions);
            File.WriteAllText(FilePath, json);
        }
        catch
        {
            // Ignore write errors so UI stays responsive.
        }
    }

    public static string GetDefaultDownloadsDirectory()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            var downloads = Path.Combine(userProfile, "Downloads");
            if (Directory.Exists(downloads))
            {
                return downloads;
            }

            return downloads;
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    public static string AbbreviatePath(string path)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile) &&
            path.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = path[userProfile.Length..];
            return "~" + remainder;
        }

        return path;
    }
}
