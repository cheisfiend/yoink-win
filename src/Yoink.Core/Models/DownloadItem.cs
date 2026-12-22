using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Yoink.Core.Models;

public enum DownloadStateKind
{
    Queued,
    Preparing,
    Downloading,
    Processing,
    Completed,
    Cancelled,
    Failed
}

public static class DownloadStateKindExtensions
{
    public static bool IsActive(this DownloadStateKind state) =>
        state is DownloadStateKind.Queued
            or DownloadStateKind.Preparing
            or DownloadStateKind.Downloading
            or DownloadStateKind.Processing;

    public static string DefaultStatusText(this DownloadStateKind state, string? errorMessage = null) => state switch
    {
        DownloadStateKind.Queued => "Queued",
        DownloadStateKind.Preparing => "Preparing…",
        DownloadStateKind.Downloading => "Downloading…",
        DownloadStateKind.Processing => "Merging & finalizing…",
        DownloadStateKind.Completed => "Completed",
        DownloadStateKind.Cancelled => "Cancelled",
        DownloadStateKind.Failed => errorMessage ?? "Download failed.",
        _ => string.Empty
    };
}

public sealed class DownloadItem : INotifyPropertyChanged
{
    private string _title;
    private string? _uploader;
    private VideoPlatform _platform;
    private Uri? _thumbnailUrl;
    private DownloadStateKind _state;
    private string? _errorMessage;
    private double _progress;
    private string? _speed;
    private string? _eta;
    private string? _totalSize;
    private string? _outputFilePath;

    public DownloadItem(
        string url,
        VideoPlatform platform,
        VideoQuality quality,
        VideoContainer container,
        AudioFormat audioFormat,
        string outputDirectory,
        string? title = null,
        string? uploader = null,
        Uri? thumbnailUrl = null,
        DownloadStateKind state = DownloadStateKind.Preparing,
        Guid? id = null,
        DateTimeOffset? createdAt = null)
    {
        Id = id ?? Guid.NewGuid();
        Url = url;
        _platform = platform;
        Quality = quality;
        Container = container;
        AudioFormat = audioFormat;
        OutputDirectory = outputDirectory;
        _title = string.IsNullOrWhiteSpace(title) ? FallbackTitle(url, platform) : title;
        _uploader = uploader;
        _thumbnailUrl = thumbnailUrl;
        _state = state;
        CreatedAt = createdAt ?? DateTimeOffset.Now;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid Id { get; }
    public string Url { get; }
    public VideoQuality Quality { get; }
    public VideoContainer Container { get; }
    public AudioFormat AudioFormat { get; }
    public string OutputDirectory { get; }
    public DateTimeOffset CreatedAt { get; }

    public string Title
    {
        get => _title;
        set => SetField(ref _title, value);
    }

    public string? Uploader
    {
        get => _uploader;
        set => SetField(ref _uploader, value);
    }

    public VideoPlatform Platform
    {
        get => _platform;
        set
        {
            if (SetField(ref _platform, value))
            {
                OnPropertyChanged(nameof(PlatformName));
            }
        }
    }

    public string PlatformName => _platform.DisplayName();

    public Uri? ThumbnailUrl
    {
        get => _thumbnailUrl;
        set => SetField(ref _thumbnailUrl, value);
    }

    public DownloadStateKind State
    {
        get => _state;
        set
        {
            if (SetField(ref _state, value))
            {
                NotifyDerivedState();
            }
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (SetField(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(DetailText));
            }
        }
    }

    public double Progress
    {
        get => _progress;
        set
        {
            var clamped = Math.Clamp(value, 0.0, 1.0);
            if (SetField(ref _progress, clamped))
            {
                OnPropertyChanged(nameof(ProgressPercent));
                OnPropertyChanged(nameof(ProgressPercentText));
                OnPropertyChanged(nameof(IsIndeterminate));
                OnPropertyChanged(nameof(ShowProgressPercent));
            }
        }
    }

    public double ProgressPercent => _progress * 100.0;
    public string ProgressPercentText => $"{(int)Math.Round(_progress * 100.0)}%";

    public string? Speed
    {
        get => _speed;
        set
        {
            if (SetField(ref _speed, value))
            {
                OnPropertyChanged(nameof(DetailText));
            }
        }
    }

    public string? Eta
    {
        get => _eta;
        set
        {
            if (SetField(ref _eta, value))
            {
                OnPropertyChanged(nameof(DetailText));
            }
        }
    }

    public string? TotalSize
    {
        get => _totalSize;
        set
        {
            if (SetField(ref _totalSize, value))
            {
                OnPropertyChanged(nameof(DetailText));
            }
        }
    }

    public string? OutputFilePath
    {
        get => _outputFilePath;
        set
        {
            if (SetField(ref _outputFilePath, value))
            {
                OnPropertyChanged(nameof(DetailText));
            }
        }
    }

    public bool IsActive => _state.IsActive();
    public bool IsCompleted => _state == DownloadStateKind.Completed;
    public bool IsFailed => _state == DownloadStateKind.Failed;
    public bool IsCancelled => _state == DownloadStateKind.Cancelled;
    public bool ShowProgressBar => _state is DownloadStateKind.Preparing or DownloadStateKind.Downloading or DownloadStateKind.Processing;
    public bool IsIndeterminate => !(_state == DownloadStateKind.Downloading && _progress > 0);
    public bool ShowProgressPercent => ShowProgressBar && !IsIndeterminate;
    public bool ShowRetryRemove => !_state.IsActive() && _state != DownloadStateKind.Completed;
    public bool IsAudioOnly => Quality.IsAudioOnly();
    public string OpenActionLabel => IsAudioOnly ? "Open Audio" : "Open Video";

    public string FormatSummary => IsAudioOnly
        ? AudioFormat.ShortLabel()
        : $"{Quality.ShortLabel()} • {Container.ShortLabel()}";

    public string DetailText
    {
        get
        {
            switch (_state)
            {
                case DownloadStateKind.Downloading:
                {
                    var parts = new List<string>(3);
                    if (!string.IsNullOrWhiteSpace(_totalSize)) parts.Add(_totalSize);
                    if (!string.IsNullOrWhiteSpace(_speed)) parts.Add(_speed);
                    if (!string.IsNullOrWhiteSpace(_eta)) parts.Add($"ETA {_eta}");
                    return parts.Count == 0 ? "Downloading…" : string.Join(" • ", parts);
                }
                case DownloadStateKind.Completed:
                {
                    if (!string.IsNullOrWhiteSpace(_outputFilePath))
                    {
                        return Path.GetFileName(_outputFilePath);
                    }

                    if (!string.IsNullOrWhiteSpace(_totalSize))
                    {
                        return _totalSize;
                    }

                    var folder = Path.GetFileName(OutputDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    return $"Saved to {folder}";
                }
                case DownloadStateKind.Cancelled:
                    return "Stopped before finishing";
                case DownloadStateKind.Failed:
                    return string.IsNullOrWhiteSpace(_errorMessage) ? "Download failed." : _errorMessage;
                default:
                    return _state.DefaultStatusText();
            }
        }
    }

    private void NotifyDerivedState()
    {
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(IsCancelled));
        OnPropertyChanged(nameof(ShowProgressBar));
        OnPropertyChanged(nameof(IsIndeterminate));
        OnPropertyChanged(nameof(ShowProgressPercent));
        OnPropertyChanged(nameof(ShowRetryRemove));
        OnPropertyChanged(nameof(DetailText));
    }

    public static string FallbackTitle(string urlString, VideoPlatform platform)
    {
        if (Uri.TryCreate(urlString, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
        {
            var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? uri.Host[4..]
                : uri.Host;
            return $"{platform.DisplayName()} • {host}";
        }

        return $"{platform.DisplayName()} Video";
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
