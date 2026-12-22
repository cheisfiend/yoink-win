using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Yoink.App.Theme;
using Yoink.App.ViewModels;
using Yoink.App.Views;

namespace Yoink.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        ThemeManager.ApplyWindowTitleBarTheme(this);
        UrlTextBox.Focus();
    }

    private void OnUrlBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (TryFindResource("AccentBrush") is Brush accent)
        {
            UrlInputBorder.BorderBrush = accent;
            UrlInputBorder.BorderThickness = new Thickness(1.5);
        }
    }

    private void OnUrlBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (TryFindResource("BorderSubtleBrush") is Brush border)
        {
            UrlInputBorder.BorderBrush = border;
            UrlInputBorder.BorderThickness = new Thickness(1);
        }
    }

    private void OnUrlBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && _viewModel.CanDownload)
        {
            _viewModel.StartDownload();
            e.Handled = true;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;

        // Ctrl+Enter -> Start Download
        if (e.Key == Key.Enter && mods == ModifierKeys.Control)
        {
            if (_viewModel.CanDownload)
            {
                _viewModel.StartDownload();
            }
            e.Handled = true;
            return;
        }

        // Ctrl+Shift+V -> Paste Video Link
        if (e.Key == Key.V && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            _viewModel.PasteFromClipboard();
            e.Handled = true;
            return;
        }

        // Ctrl+O -> Choose Download Folder
        if (e.Key == Key.O && mods == ModifierKeys.Control)
        {
            _viewModel.ChooseOutputDirectory();
            e.Handled = true;
            return;
        }

        // Ctrl+, -> Open Settings
        if (e.Key == Key.OemComma && mods == ModifierKeys.Control)
        {
            OpenSettings();
            e.Handled = true;
        }
    }

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

    private void OpenSettings()
    {
        var settingsWindow = new SettingsWindow(_viewModel)
        {
            Owner = this
        };
        settingsWindow.ShowDialog();
    }

    // Drag & Drop support for URLs and plain text links
    private void OnWindowDragEnter(object sender, DragEventArgs e)
    {
        if (CanAcceptDrop(e.Data))
        {
            DropOverlay.Visibility = Visibility.Visible;
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        e.Effects = CanAcceptDrop(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnWindowDragLeave(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;

        var dropped = ExtractDroppedText(e.Data);
        if (!string.IsNullOrWhiteSpace(dropped))
        {
            _viewModel.HandleDroppedString(dropped);
        }

        e.Handled = true;
    }

    private static bool CanAcceptDrop(IDataObject data) =>
        data.GetDataPresent(DataFormats.UnicodeText) ||
        data.GetDataPresent(DataFormats.Text) ||
        data.GetDataPresent("UniformResourceLocatorW") ||
        data.GetDataPresent("UniformResourceLocator");

    private static string? ExtractDroppedText(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string uText)
        {
            return uText;
        }

        if (data.GetDataPresent(DataFormats.Text) && data.GetData(DataFormats.Text) is string text)
        {
            return text;
        }

        if (data.GetDataPresent("UniformResourceLocatorW") && data.GetData("UniformResourceLocatorW") is System.IO.MemoryStream wStream)
        {
            var raw = System.Text.Encoding.Unicode.GetString(wStream.ToArray()).TrimEnd('\0');
            return raw;
        }

        if (data.GetDataPresent("UniformResourceLocator") && data.GetData("UniformResourceLocator") is System.IO.MemoryStream aStream)
        {
            var raw = System.Text.Encoding.ASCII.GetString(aStream.ToArray()).TrimEnd('\0');
            return raw;
        }

        return null;
    }
}
