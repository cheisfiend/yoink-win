using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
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
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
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

            return Parse(File.ReadAllText(FilePath));
        }
        catch
        {
            return new AppSettings();
        }
    }

    /// <summary>Reads each setting on its own so one unrecognized value can't reset the others.</summary>
    private static AppSettings Parse(string json)
    {
        var settings = new AppSettings();
        if (JsonNode.Parse(json) is not JsonObject root)
        {
            return settings;
        }

        foreach (var property in typeof(AppSettings).GetProperties())
        {
            try
            {
                if (root[property.Name].Deserialize(property.PropertyType, SerializerOptions) is { } value)
                {
                    property.SetValue(settings, value);
                }
            }
            catch (JsonException)
            {
                // Keep the default for this setting only.
            }
        }

        return settings;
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
        // Ask Windows first: the Downloads folder can be moved to another drive or into OneDrive.
        if (OperatingSystem.IsWindows() && GetKnownDownloadsFolder() is { Length: > 0 } known)
        {
            return known;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(userProfile)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            : Path.Combine(userProfile, "Downloads");
    }

    private static string? GetKnownDownloadsFolder()
    {
        var pathPointer = IntPtr.Zero;
        try
        {
            var downloadsFolderId = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            return SHGetKnownFolderPath(in downloadsFolderId, 0, IntPtr.Zero, out pathPointer) == 0
                ? Marshal.PtrToStringUni(pathPointer)
                : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pathPointer);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid folderId, uint flags, IntPtr token, out IntPtr path);

    public static string AbbreviatePath(string path)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile) &&
            path.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase) &&
            (path.Length == userProfile.Length || path[userProfile.Length] is '\\' or '/'))
        {
            var remainder = path[userProfile.Length..];
            return "~" + remainder;
        }

        return path;
    }
}
