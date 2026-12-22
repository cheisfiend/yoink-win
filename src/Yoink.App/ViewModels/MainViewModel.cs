using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using Microsoft.Win32;
using Yoink.Core.Models;
using Yoink.Core.Services;

namespace Yoink.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    public const string WingetYtDlpId = "yt-dlp.yt-dlp";
    public const string WingetFFmpegId = "Gyan.FFmpeg";

    private readonly SettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly Dictionary<Guid, DownloadProcessHandle> _activeHandles = [];
    private CancellationTokenSource? _previewCts;

    private string _urlInput = string.Empty;
    private string? _normalizedUrl;
    private VideoPlatform? _detectedPlatform;
    private VideoMetadata? _previewMetadata;
    private bool _isFetchingPreview;
    private string? _previewError;

    private ToolPaths _tools;
    private string? _ytDlpVersion;
    private string? _ffmpegVersion;
    private bool _isInstallingDependency;
    private string _dependencyLog = string.Empty;
    private string? _dependencyStatusMessage;

    private VideoQuality _selectedQuality;
    private VideoContainer _selectedContainer;
    private AudioFormat _selectedAudioFormat;
    private string _outputDirectory;

    public MainViewModel()
    {
        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();

        _selectedQuality = _settings.DefaultQuality;
        _selectedContainer = _settings.DefaultContainer;
        _selectedAudioFormat = _settings.DefaultAudioFormat;

        var savedDir = _settings.DownloadDirectoryPath;
        _outputDirectory = !string.IsNullOrWhiteSpace(savedDir) && Directory.Exists(savedDir)
            ? savedDir
            : SettingsStore.GetDefaultDownloadsDirectory();

        _tools = ToolLocator.LocateAll(_settings.CustomYtDlpPath, _settings.CustomFFmpegPath);

        Qualities = [.. Enum.GetValues<VideoQuality>().Select(q => new PickerOption(q, q.Label()))];
        VideoContainers = [.. Enum.GetValues<VideoContainer>().Select(c => new PickerOption(c, c.Label()))];
        AudioFormats = [.. Enum.GetValues<AudioFormat>().Select(f => new PickerOption(f, f.Label()))];
        Browsers =
        [
            new("edge", "Edge"),
            new("chrome", "Chrome"),
            new("firefox", "Firefox"),
            new("brave", "Brave"),
            new("opera", "Opera"),
            new("vivaldi", "Vivaldi")
        ];

        Downloads = [];

        PasteCommand = new RelayCommand(PasteFromClipboard);
        ClearUrlCommand = new RelayCommand(ClearUrl);
        StartDownloadCommand = new RelayCommand(StartDownload, () => CanDownload);
        ChooseFolderCommand = new RelayCommand(ChooseOutputDirectory);
        OpenDownloadsFolderCommand = new RelayCommand(RevealOutputDirectory);
        ClearFinishedCommand = new RelayCommand(ClearFinishedDownloads, () => HasCompletedOrFinishedDownloads);

        Downloads.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasDownloads));
            OnPropertyChanged(nameof(IsQueueEmpty));
            OnPropertyChanged(nameof(DownloadCount));
            OnPropertyChanged(nameof(HasCompletedOrFinishedDownloads));
            ClearFinishedCommand.RaiseCanExecuteChanged();
        };
        CancelDownloadCommand = new RelayCommand(p => { if (p is DownloadItem item) CancelDownload(item); });
        RetryDownloadCommand = new RelayCommand(p => { if (p is DownloadItem item) RetryDownload(item); });
        RemoveDownloadCommand = new RelayCommand(p => { if (p is DownloadItem item) RemoveDownload(item); });
        RevealItemCommand = new RelayCommand(p => { if (p is DownloadItem item) RevealInExplorer(item); });
        OpenItemCommand = new RelayCommand(p => { if (p is DownloadItem item) OpenFile(item); });
        InstallMissingCommand = new RelayCommand(InstallBannerDependency);
        CopyInstallCommand = new RelayCommand(CopyBannerCommand);
        LocateMissingCommand = new RelayCommand(LocateBannerBinary);
        RefreshToolsCommand = new RelayCommand(RefreshTools);
        ResetCustomPathsCommand = new RelayCommand(ResetCustomPaths);
        UpdateYtDlpCommand = new RelayCommand(UpdateYtDlp);

        _ = LoadToolVersionsAsync();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // Collections for dropdowns
    public PickerOption[] Qualities { get; }
    public PickerOption[] VideoContainers { get; }
    public PickerOption[] AudioFormats { get; }
    public PickerOption[] Browsers { get; }
    public ObservableCollection<DownloadItem> Downloads { get; }

    // Commands
    public RelayCommand PasteCommand { get; }
    public RelayCommand ClearUrlCommand { get; }
    public RelayCommand StartDownloadCommand { get; }
    public RelayCommand ChooseFolderCommand { get; }
    public RelayCommand OpenDownloadsFolderCommand { get; }
    public RelayCommand ClearFinishedCommand { get; }
    public RelayCommand CancelDownloadCommand { get; }
    public RelayCommand RetryDownloadCommand { get; }
    public RelayCommand RemoveDownloadCommand { get; }
    public RelayCommand RevealItemCommand { get; }
    public RelayCommand OpenItemCommand { get; }
    public RelayCommand InstallMissingCommand { get; }
    public RelayCommand CopyInstallCommand { get; }
    public RelayCommand LocateMissingCommand { get; }
    public RelayCommand RefreshToolsCommand { get; }
    public RelayCommand ResetCustomPathsCommand { get; }
    public RelayCommand UpdateYtDlpCommand { get; }

    // URL & Preview
    public string UrlInput
    {
        get => _urlInput;
        set
        {
            if (SetField(ref _urlInput, value))
            {
                OnPropertyChanged(nameof(HasUrlInput));
                HandleUrlInputChanged();
            }
        }
    }

    public bool HasUrlInput => !string.IsNullOrEmpty(_urlInput);

    public string? NormalizedUrl
    {
        get => _normalizedUrl;
        private set
        {
            if (SetField(ref _normalizedUrl, value))
            {
                OnPropertyChanged(nameof(CanDownload));
                OnPropertyChanged(nameof(ShowInvalidUrlHint));
                OnPropertyChanged(nameof(DownloadTooltip));
                StartDownloadCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool ShowInvalidUrlHint => !string.IsNullOrWhiteSpace(_urlInput) && _normalizedUrl is null;

    public VideoPlatform? DetectedPlatform
    {
        get => _detectedPlatform;
        private set
        {
            if (SetField(ref _detectedPlatform, value))
            {
                OnPropertyChanged(nameof(DetectedPlatformLabel));
            }
        }
    }

    public string DetectedPlatformLabel => _detectedPlatform?.DisplayName() ?? string.Empty;

    public VideoMetadata? PreviewMetadata
    {
        get => _previewMetadata;
        private set
        {
            if (SetField(ref _previewMetadata, value))
            {
                OnPropertyChanged(nameof(ShowPreviewSection));
                OnPropertyChanged(nameof(HasPreviewMetadata));
            }
        }
    }

    public bool HasPreviewMetadata => _previewMetadata is not null;

    public bool IsFetchingPreview
    {
        get => _isFetchingPreview;
        private set
        {
            if (SetField(ref _isFetchingPreview, value))
            {
                OnPropertyChanged(nameof(ShowPreviewSection));
            }
        }
    }

    public string? PreviewError
    {
        get => _previewError;
        private set
        {
            if (SetField(ref _previewError, value))
            {
                OnPropertyChanged(nameof(ShowPreviewSection));
                OnPropertyChanged(nameof(ShowPreviewErrorOnly));
            }
        }
    }

    public bool ShowPreviewSection => _isFetchingPreview || _previewMetadata is not null || !string.IsNullOrEmpty(_previewError);
    public bool ShowPreviewErrorOnly => !_isFetchingPreview && _previewMetadata is null && !string.IsNullOrEmpty(_previewError);

    // Queue derived state
    public bool HasDownloads => Downloads.Count > 0;
    public bool IsQueueEmpty => Downloads.Count == 0;
    public int DownloadCount => Downloads.Count;
    public bool HasCompletedOrFinishedDownloads => Downloads.Any(d => !d.IsActive);

    // Options
    public VideoQuality SelectedQuality
    {
        get => _selectedQuality;
        set
        {
            if (SetField(ref _selectedQuality, value))
            {
                _settings.DefaultQuality = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged(nameof(IsAudioOnlySelected));
                OnPropertyChanged(nameof(DownloadTooltip));
            }
        }
    }

    public bool IsAudioOnlySelected => _selectedQuality.IsAudioOnly();

    public VideoContainer SelectedContainer
    {
        get => _selectedContainer;
        set
        {
            if (SetField(ref _selectedContainer, value))
            {
                _settings.DefaultContainer = value;
                _settingsStore.Save(_settings);
            }
        }
    }

    public AudioFormat SelectedAudioFormat
    {
        get => _selectedAudioFormat;
        set
        {
            if (SetField(ref _selectedAudioFormat, value))
            {
                _settings.DefaultAudioFormat = value;
                _settingsStore.Save(_settings);
            }
        }
    }

    public string OutputDirectory
    {
        get => _outputDirectory;
        set
        {
            if (SetField(ref _outputDirectory, value))
            {
                _settings.DownloadDirectoryPath = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged(nameof(AbbreviatedOutputPath));
            }
        }
    }

    public string AbbreviatedOutputPath => SettingsStore.AbbreviatePath(_outputDirectory);

    // Persisted behavior settings
    public bool AutoFetchPreview
    {
        get => _settings.AutoFetchPreview;
        set
        {
            if (_settings.AutoFetchPreview != value)
            {
                _settings.AutoFetchPreview = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged();
            }
        }
    }

    public bool EmbedMetadata
    {
        get => _settings.EmbedMetadata;
        set
        {
            if (_settings.EmbedMetadata != value)
            {
                _settings.EmbedMetadata = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged();
            }
        }
    }

    public bool EmbedThumbnail
    {
        get => _settings.EmbedThumbnail;
        set
        {
            if (_settings.EmbedThumbnail != value)
            {
                _settings.EmbedThumbnail = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged();
            }
        }
    }

    public bool DownloadSubtitles
    {
        get => _settings.DownloadSubtitles;
        set
        {
            if (_settings.DownloadSubtitles != value)
            {
                _settings.DownloadSubtitles = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged();
            }
        }
    }

    public bool UseBrowserCookies
    {
        get => _settings.UseBrowserCookies;
        set
        {
            if (_settings.UseBrowserCookies != value)
            {
                _settings.UseBrowserCookies = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged();
            }
        }
    }

    public string BrowserName
    {
        get => _settings.BrowserName;
        set
        {
            if (_settings.BrowserName != value)
            {
                _settings.BrowserName = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged();
            }
        }
    }

    public string CustomYtDlpPath
    {
        get => _settings.CustomYtDlpPath;
        set
        {
            if (_settings.CustomYtDlpPath != value)
            {
                _settings.CustomYtDlpPath = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasCustomPaths));
                RefreshTools();
            }
        }
    }

    public string CustomFFmpegPath
    {
        get => _settings.CustomFFmpegPath;
        set
        {
            if (_settings.CustomFFmpegPath != value)
            {
                _settings.CustomFFmpegPath = value;
                _settingsStore.Save(_settings);
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasCustomPaths));
                RefreshTools();
            }
        }
    }

    public bool HasCustomPaths =>
        !string.IsNullOrWhiteSpace(_settings.CustomYtDlpPath) ||
        !string.IsNullOrWhiteSpace(_settings.CustomFFmpegPath);

    // Dependencies & Banner
    public ToolPaths Tools
    {
        get => _tools;
        private set
        {
            if (SetField(ref _tools, value))
            {
                OnPropertyChanged(nameof(CanDownload));
                OnPropertyChanged(nameof(ShowDependencyBanner));
                OnPropertyChanged(nameof(IsYtDlpMissing));
                OnPropertyChanged(nameof(IsFFmpegMissingOptional));
                OnPropertyChanged(nameof(BannerTitle));
                OnPropertyChanged(nameof(BannerSubtitle));
                OnPropertyChanged(nameof(BannerPrimaryButtonLabel));
                OnPropertyChanged(nameof(YtDlpPathDisplay));
                OnPropertyChanged(nameof(FFmpegPathDisplay));
                OnPropertyChanged(nameof(JsRuntimeDisplay));
                OnPropertyChanged(nameof(CanInstallYtDlp));
                OnPropertyChanged(nameof(CanInstallFFmpeg));
                OnPropertyChanged(nameof(CanUpdateYtDlp));
                OnPropertyChanged(nameof(HasWinget));
                OnPropertyChanged(nameof(DownloadTooltip));
                StartDownloadCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Tool paths plus the yt-dlp version, which decides the options that can be passed to it.</summary>
    private ToolPaths ToolsForRun => _tools with { YtDlpVersion = _ytDlpVersion };

    public bool HasWinget => _tools.HasWinget;
    public bool CanDownload => _normalizedUrl is not null && _tools.HasYtDlp;
    public bool ShowDependencyBanner => !_tools.HasYtDlp || !_tools.HasFFmpeg;
    public bool IsYtDlpMissing => !_tools.HasYtDlp;
    public bool IsFFmpegMissingOptional => _tools.HasYtDlp && !_tools.HasFFmpeg;
    public bool CanInstallYtDlp => !_tools.HasYtDlp && _tools.HasWinget && !_isInstallingDependency;
    public bool CanInstallFFmpeg => !_tools.HasFFmpeg && _tools.HasWinget && !_isInstallingDependency;
    public bool CanUpdateYtDlp => _tools.HasYtDlp && !_isInstallingDependency;

    public string YtDlpPathDisplay => _tools.YtDlp ?? "Not found";
    public string FFmpegPathDisplay => _tools.FFmpeg ?? "Not found";
    public string JsRuntimeDisplay => _tools.JsRuntime is not null ? Path.GetFileName(_tools.JsRuntime) : "Not found (optional)";

    public string DownloadTooltip => CanDownload
        ? (IsAudioOnlySelected ? "Download audio (Ctrl+Enter)" : "Download video (Ctrl+Enter)")
        : (!_tools.HasYtDlp ? "Install yt-dlp first" : "Paste a valid video link first");

    public string BannerTitle => !_tools.HasYtDlp
        ? "yt-dlp is needed to download videos"
        : "ffmpeg not found (optional)";

    public string BannerSubtitle
    {
        get
        {
            if (_isInstallingDependency)
            {
                return string.IsNullOrWhiteSpace(_dependencyLog)
                    ? (!_tools.HasYtDlp ? "Installing yt-dlp via WinGet…" : "Installing ffmpeg via WinGet…")
                    : _dependencyLog;
            }

            if (!_tools.HasYtDlp)
            {
                return _dependencyStatusMessage ?? "Install yt-dlp once with WinGet, or locate an existing yt-dlp.exe.";
            }

            return _dependencyStatusMessage ?? "Install ffmpeg to merge highest-quality 4K/HD video and audio into MP4.";
        }
    }

    public string BannerPrimaryButtonLabel => _tools.HasWinget ? "Install" : "Copy Command";

    public string? YtDlpVersion
    {
        get => _ytDlpVersion;
        private set => SetField(ref _ytDlpVersion, value);
    }

    public string? FFmpegVersion
    {
        get => _ffmpegVersion;
        private set => SetField(ref _ffmpegVersion, value);
    }

    public bool IsInstallingDependency
    {
        get => _isInstallingDependency;
        private set
        {
            if (SetField(ref _isInstallingDependency, value))
            {
                OnPropertyChanged(nameof(BannerSubtitle));
                OnPropertyChanged(nameof(CanInstallYtDlp));
                OnPropertyChanged(nameof(CanInstallFFmpeg));
                OnPropertyChanged(nameof(CanUpdateYtDlp));
            }
        }
    }

    public string DependencyLog
    {
        get => _dependencyLog;
        private set
        {
            if (SetField(ref _dependencyLog, value))
            {
                OnPropertyChanged(nameof(BannerSubtitle));
            }
        }
    }

    public string? DependencyStatusMessage
    {
        get => _dependencyStatusMessage;
        private set
        {
            if (SetField(ref _dependencyStatusMessage, value))
            {
                OnPropertyChanged(nameof(BannerSubtitle));
            }
        }
    }

    // Actions
    public void PasteFromClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText()) return;
            var cleaned = Clipboard.GetText().Trim();
            if (!string.IsNullOrEmpty(cleaned))
            {
                UrlInput = cleaned;
            }
        }
        catch
        {
            // Clipboard may be briefly locked by another app on Windows.
        }
    }

    public void HandleDroppedString(string dropped)
    {
        if (UrlClassifier.ExtractValidUrl(dropped) is { } valid)
        {
            UrlInput = valid;
        }
    }

    public void ClearUrl()
    {
        _previewCts?.Cancel();
        _urlInput = string.Empty;
        OnPropertyChanged(nameof(UrlInput));
        OnPropertyChanged(nameof(HasUrlInput));
        NormalizedUrl = null;
        OnPropertyChanged(nameof(ShowInvalidUrlHint));
        DetectedPlatform = null;
        PreviewMetadata = null;
        PreviewError = null;
        IsFetchingPreview = false;
    }

    private void HandleUrlInputChanged()
    {
        var valid = UrlClassifier.ExtractValidUrl(_urlInput);
        if (valid is not null && valid == _normalizedUrl)
        {
            // The edit didn't change the link (e.g. a trailing space), so keep the preview that is
            // loaded or still loading.
            return;
        }

        _previewCts?.Cancel();
        PreviewError = null;
        PreviewMetadata = null;
        IsFetchingPreview = false;

        if (valid is null)
        {
            NormalizedUrl = null;
            OnPropertyChanged(nameof(ShowInvalidUrlHint));
            DetectedPlatform = null;
            return;
        }

        NormalizedUrl = valid;
        OnPropertyChanged(nameof(ShowInvalidUrlHint));
        DetectedPlatform = UrlClassifier.Classify(valid);

        if (AutoFetchPreview && _tools.HasYtDlp)
        {
            SchedulePreviewFetch(valid, immediate: false);
        }
    }

    public void FetchPreviewNow()
    {
        if (_normalizedUrl is null) return;
        _previewCts?.Cancel();
        SchedulePreviewFetch(_normalizedUrl, immediate: true);
    }

    private void SchedulePreviewFetch(string url, bool immediate)
    {
        IsFetchingPreview = true;
        PreviewError = null;

        var cts = new CancellationTokenSource();
        _previewCts = cts;
        var currentTools = ToolsForRun;
        var useCookies = UseBrowserCookies;
        var browser = BrowserName;

        _ = Task.Run(async () =>
        {
            try
            {
                if (!immediate)
                {
                    await Task.Delay(450, cts.Token).ConfigureAwait(false);
                }

                var metadata = await YtDlpService.FetchMetadataAsync(
                    url,
                    currentTools,
                    useCookies,
                    browser,
                    cts.Token).ConfigureAwait(false);

                if (cts.IsCancellationRequested) return;

                Dispatch(() =>
                {
                    if (cts.IsCancellationRequested || _normalizedUrl != url) return;
                    PreviewMetadata = metadata;
                    IsFetchingPreview = false;
                });
            }
            catch (OperationCanceledException)
            {
                // Ignore cancelled preview fetches.
            }
            catch (Exception ex)
            {
                if (cts.IsCancellationRequested) return;
                Dispatch(() =>
                {
                    if (cts.IsCancellationRequested || _normalizedUrl != url) return;
                    PreviewMetadata = null;
                    IsFetchingPreview = false;
                    PreviewError = ex.Message;
                });
            }
        });
    }

    public void ChooseOutputDirectory()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose Download Folder",
            InitialDirectory = Directory.Exists(_outputDirectory)
                ? _outputDirectory
                : SettingsStore.GetDefaultDownloadsDirectory(),
            Multiselect = false
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            OutputDirectory = dialog.FolderName;
        }
    }

    public void RevealOutputDirectory()
    {
        try
        {
            Directory.CreateDirectory(_outputDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_outputDirectory}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowError("Unable to Open Folder", ex.Message);
        }
    }

    public void StartDownload()
    {
        if (_normalizedUrl is null) return;
        if (!_tools.HasYtDlp)
        {
            ShowError("Unable to Download",
                "yt-dlp is required to download videos. Install it using the banner above or locate yt-dlp.exe in Settings.");
            return;
        }

        var url = _normalizedUrl;
        var matchingPreview = _previewMetadata?.Url == url ? _previewMetadata : null;

        var item = new DownloadItem(
            url: url,
            platform: matchingPreview?.Platform ?? UrlClassifier.Classify(url),
            quality: _selectedQuality,
            container: _selectedContainer,
            audioFormat: _selectedAudioFormat,
            outputDirectory: _outputDirectory,
            title: matchingPreview?.Title,
            uploader: matchingPreview?.Uploader,
            thumbnailUrl: matchingPreview?.ThumbnailUrl,
            state: DownloadStateKind.Preparing
        );

        item.PropertyChanged += OnDownloadItemPropertyChanged;
        Downloads.Insert(0, item);

        var options = new DownloadOptions(
            Quality: _selectedQuality,
            Container: _selectedContainer,
            AudioFormat: _selectedAudioFormat,
            OutputDirectory: _outputDirectory,
            EmbedMetadata: EmbedMetadata,
            EmbedThumbnail: EmbedThumbnail,
            DownloadSubtitles: DownloadSubtitles,
            UseBrowserCookies: UseBrowserCookies,
            BrowserName: BrowserName
        );

        LaunchDownload(item, options);
        ClearUrl();
    }

    public void RetryDownload(DownloadItem item)
    {
        if (!_tools.HasYtDlp)
        {
            ShowError("Unable to Download", "yt-dlp is required to download videos.");
            return;
        }

        item.State = DownloadStateKind.Preparing;
        item.ErrorMessage = null;
        item.Progress = 0;
        item.Speed = null;
        item.Eta = null;
        item.OutputFilePath = null;

        var options = new DownloadOptions(
            Quality: item.Quality,
            Container: item.Container,
            AudioFormat: item.AudioFormat,
            OutputDirectory: item.OutputDirectory,
            EmbedMetadata: EmbedMetadata,
            EmbedThumbnail: EmbedThumbnail,
            DownloadSubtitles: DownloadSubtitles,
            UseBrowserCookies: UseBrowserCookies,
            BrowserName: BrowserName
        );

        LaunchDownload(item, options);
    }

    public void CancelDownload(DownloadItem item)
    {
        if (_activeHandles.TryGetValue(item.Id, out var handle))
        {
            handle.Cancel();
            _activeHandles.Remove(item.Id);
        }

        item.State = DownloadStateKind.Cancelled;
        item.Speed = null;
        item.Eta = null;
    }

    public void RemoveDownload(DownloadItem item)
    {
        if (item.IsActive)
        {
            CancelDownload(item);
        }

        item.PropertyChanged -= OnDownloadItemPropertyChanged;
        Downloads.Remove(item);
    }

    public void ClearFinishedDownloads()
    {
        var finished = Downloads.Where(d => !d.IsActive).ToList();
        foreach (var item in finished)
        {
            item.PropertyChanged -= OnDownloadItemPropertyChanged;
            Downloads.Remove(item);
        }
    }

    public void RevealInExplorer(DownloadItem item)
    {
        try
        {
            if (!string.IsNullOrEmpty(item.OutputFilePath) && File.Exists(item.OutputFilePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.OutputFilePath}\"")
                {
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(item.OutputDirectory))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{item.OutputDirectory}\"")
                {
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            ShowError("Unable to Open Explorer", ex.Message);
        }
    }

    public void OpenFile(DownloadItem item)
    {
        if (!string.IsNullOrEmpty(item.OutputFilePath) && File.Exists(item.OutputFilePath))
        {
            try
            {
                Process.Start(new ProcessStartInfo(item.OutputFilePath)
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ShowError("Unable to Open File", ex.Message);
            }
        }
        else
        {
            RevealInExplorer(item);
        }
    }

    private void LaunchDownload(DownloadItem item, DownloadOptions options)
    {
        var currentTools = ToolsForRun;
        var hasPreview = item.ThumbnailUrl is not null && !string.IsNullOrEmpty(item.Uploader);

        if (!hasPreview)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var metadata = await YtDlpService.FetchMetadataAsync(
                        item.Url,
                        currentTools,
                        options.UseBrowserCookies,
                        options.BrowserName).ConfigureAwait(false);

                    Dispatch(() =>
                    {
                        if (!Downloads.Contains(item)) return;
                        item.Title = metadata.Title;
                        item.Uploader = metadata.Uploader;
                        item.ThumbnailUrl = metadata.ThumbnailUrl;
                        item.Platform = metadata.Platform;
                    });
                }
                catch
                {
                    // Optional background enrichment; ignore failures.
                }
            });
        }

        try
        {
            var handle = YtDlpService.StartDownload(item.Url, options, currentTools, ev =>
            {
                Dispatch(() => HandleDownloadEvent(item, ev));
            });
            _activeHandles[item.Id] = handle;
        }
        catch (Exception ex)
        {
            item.ErrorMessage = ex.Message;
            item.State = DownloadStateKind.Failed;
        }
    }

    private void HandleDownloadEvent(DownloadItem item, DownloadEvent ev)
    {
        switch (ev)
        {
            case DownloadEvent.StateChanged s:
                if (item.IsActive)
                {
                    item.State = s.State;
                }
                break;

            case DownloadEvent.Progress p:
                if (!item.IsActive) break;
                item.Progress = p.Fraction;
                if (p.Speed is not null) item.Speed = p.Speed;
                if (p.Eta is not null) item.Eta = p.Eta;
                if (p.TotalSize is not null) item.TotalSize = p.TotalSize;
                break;

            case DownloadEvent.OutputFile f:
                if (item.State == DownloadStateKind.Cancelled) break;
                item.OutputFilePath = f.FilePath;
                break;

            case DownloadEvent.Finished done:
                _activeHandles.Remove(item.Id);
                item.Speed = null;
                item.Eta = null;
                if (item.State == DownloadStateKind.Cancelled)
                {
                    return;
                }

                if (done.Success)
                {
                    item.Progress = 1.0;
                    item.ErrorMessage = null;
                    item.State = DownloadStateKind.Completed;
                }
                else
                {
                    item.ErrorMessage = done.ErrorMessage ?? "Download failed.";
                    item.State = DownloadStateKind.Failed;
                }
                break;
        }
    }

    private void OnDownloadItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DownloadItem.State))
        {
            OnPropertyChanged(nameof(HasCompletedOrFinishedDownloads));
            ClearFinishedCommand.RaiseCanExecuteChanged();
        }
    }

    // Tool Management
    public void RefreshTools()
    {
        var previousYtDlp = _tools.YtDlp;
        Tools = ToolLocator.LocateAll(_settings.CustomYtDlpPath, _settings.CustomFFmpegPath);
        if (_tools.YtDlp != previousYtDlp)
        {
            YtDlpVersion = null;
        }

        _ = LoadToolVersionsAsync();
    }

    public void ResetCustomPaths()
    {
        _settings.CustomYtDlpPath = string.Empty;
        _settings.CustomFFmpegPath = string.Empty;
        _settingsStore.Save(_settings);
        OnPropertyChanged(nameof(CustomYtDlpPath));
        OnPropertyChanged(nameof(CustomFFmpegPath));
        OnPropertyChanged(nameof(HasCustomPaths));
        RefreshTools();
    }

    public async Task LoadToolVersionsAsync()
    {
        var currentTools = _tools;
        if (!string.IsNullOrEmpty(currentTools.YtDlp))
        {
            var version = await ToolLocator.ReadVersionAsync(currentTools.YtDlp, ["--version"], currentTools);
            Dispatch(() =>
            {
                if (_tools.YtDlp == currentTools.YtDlp) YtDlpVersion = version;
            });
        }
        else
        {
            Dispatch(() => YtDlpVersion = null);
        }

        if (!string.IsNullOrEmpty(currentTools.FFmpeg))
        {
            var line = await ToolLocator.ReadVersionAsync(currentTools.FFmpeg, ["-version"], currentTools);
            var clean = line?.Split(" Copyright", StringSplitOptions.None)[0] ?? "Installed";
            Dispatch(() => FFmpegVersion = clean);
        }
        else
        {
            Dispatch(() => FFmpegVersion = null);
        }
    }

    private void InstallBannerDependency()
    {
        var packageId = !_tools.HasYtDlp ? WingetYtDlpId : WingetFFmpegId;
        var label = !_tools.HasYtDlp ? "yt-dlp" : "ffmpeg";
        InstallWithWinget(packageId, label);
    }

    private void CopyBannerCommand()
    {
        var packageId = !_tools.HasYtDlp ? WingetYtDlpId : WingetFFmpegId;
        CopyCommand($"winget install --id {packageId} -e");
    }

    private void LocateBannerBinary()
    {
        var binary = !_tools.HasYtDlp ? "yt-dlp" : "ffmpeg";
        LocateCustomBinary(binary);
    }

    public void InstallWithWinget(string packageId, string displayName)
    {
        var cmd = $"winget install --id {packageId} -e --accept-package-agreements --accept-source-agreements";
        if (string.IsNullOrEmpty(_tools.Winget))
        {
            CopyCommand($"winget install --id {packageId} -e");
            DependencyStatusMessage = "WinGet was not found. The install command was copied to your clipboard.";
            return;
        }

        if (_isInstallingDependency) return;

        IsInstallingDependency = true;
        DependencyLog = $"Running winget install {packageId}…";
        DependencyStatusMessage = $"Installing {displayName}…";

        var currentTools = _tools;
        var wingetPath = _tools.Winget;

        _ = Task.Run(async () =>
        {
            var exitCode = await YtDlpService.RunToolCommandAsync(
                wingetPath,
                ["install", "--id", packageId, "-e", "--accept-package-agreements", "--accept-source-agreements"],
                currentTools,
                line => Dispatch(() => DependencyLog = line)).ConfigureAwait(false);

            Dispatch(() =>
            {
                IsInstallingDependency = false;
                if (exitCode == 0)
                {
                    DependencyStatusMessage = $"{displayName} installed successfully.";
                    RefreshTools();
                    if (_normalizedUrl is not null && AutoFetchPreview)
                    {
                        FetchPreviewNow();
                    }
                }
                else
                {
                    DependencyStatusMessage = $"Installation failed. Try running '{cmd}' in Terminal.";
                }
            });
        });
    }

    public void UpdateYtDlp()
    {
        if (_isInstallingDependency || string.IsNullOrEmpty(_tools.YtDlp)) return;

        var ytDlpPath = _tools.YtDlp;
        var isWingetInstall = !string.IsNullOrEmpty(_tools.Winget) &&
            (ytDlpPath.Contains("WinGet", StringComparison.OrdinalIgnoreCase) ||
             ytDlpPath.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase));

        IsInstallingDependency = true;
        DependencyStatusMessage = isWingetInstall ? "Updating yt-dlp via WinGet…" : "Updating yt-dlp…";
        DependencyLog = DependencyStatusMessage;

        var currentTools = _tools;
        var executable = isWingetInstall ? _tools.Winget! : ytDlpPath;
        IReadOnlyList<string> args = isWingetInstall
            ? ["upgrade", "--id", WingetYtDlpId, "-e", "--accept-package-agreements", "--accept-source-agreements"]
            : ["-U"];

        _ = Task.Run(async () =>
        {
            var output = new ConcurrentQueue<string>();
            var exitCode = await YtDlpService.RunToolCommandAsync(
                executable,
                args,
                currentTools,
                line =>
                {
                    output.Enqueue(line);
                    Dispatch(() => DependencyLog = line);
                }).ConfigureAwait(false);

            Dispatch(() =>
            {
                IsInstallingDependency = false;
                DependencyStatusMessage = YtDlpService.DescribeUpdateResult(
                    exitCode, isWingetInstall, string.Join('\n', output));
                RefreshTools();
            });
        });
    }

    public void LocateCustomBinary(string name)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"Locate {name} Executable",
            Filter = "Executable files (*.exe)|*.exe",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
        {
            if (!ToolLocator.IsAllowedExecutable(dialog.FileName, isWindows: true))
            {
                ShowError("Unsupported File", $"Choose an .exe file for {name}. Batch files can't be used safely.");
                return;
            }

            if (name.Equals("yt-dlp", StringComparison.OrdinalIgnoreCase))
            {
                CustomYtDlpPath = dialog.FileName;
            }
            else if (name.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase))
            {
                CustomFFmpegPath = dialog.FileName;
            }
        }
    }

    public void CopyCommand(string command)
    {
        try
        {
            Clipboard.SetText(command);
            DependencyStatusMessage = $"Copied: {command}";
        }
        catch
        {
            // Ignore transient clipboard lock.
        }
    }

    private static void ShowError(string title, string message)
    {
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static void Dispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.InvokeAsync(action);
        }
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
