using System.Windows;
using Yoink.App.Theme;
using Yoink.App.ViewModels;

namespace Yoink.App.Views;

public partial class SettingsWindow : Window
{
    private readonly MainViewModel _viewModel;

    public SettingsWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        ThemeManager.ApplyWindowTitleBarTheme(this);
    }

    private void OnInstallYtDlpClick(object sender, RoutedEventArgs e) =>
        _viewModel.InstallWithWinget(MainViewModel.WingetYtDlpId, "yt-dlp");

    private void OnInstallFFmpegClick(object sender, RoutedEventArgs e) =>
        _viewModel.InstallWithWinget(MainViewModel.WingetFFmpegId, "ffmpeg");

    private void OnLocateYtDlpClick(object sender, RoutedEventArgs e) =>
        _viewModel.LocateCustomBinary("yt-dlp");

    private void OnLocateFFmpegClick(object sender, RoutedEventArgs e) =>
        _viewModel.LocateCustomBinary("ffmpeg");
}
