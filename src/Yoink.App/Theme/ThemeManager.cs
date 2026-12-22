using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Yoink.App.Theme;

public static class ThemeManager
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeFallback = 19;

    private static ResourceDictionary? _currentThemeDictionary;

    public static bool IsDarkMode { get; private set; }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static bool DetectSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            if (value is int intValue)
            {
                return intValue == 0;
            }
        }
        catch
        {
            // Default to light theme if registry key is unavailable.
        }

        return false;
    }

    public static void ApplySystemTheme()
    {
        ApplyTheme(DetectSystemDarkMode());
    }

    public static void ApplyTheme(bool darkMode)
    {
        IsDarkMode = darkMode;
        var app = Application.Current;
        if (app is null) return;

        var uri = new Uri(
            darkMode
                ? "pack://application:,,,/Yoink;component/Theme/DarkTheme.xaml"
                : "pack://application:,,,/Yoink;component/Theme/LightTheme.xaml",
            UriKind.Absolute);

        var nextDict = new ResourceDictionary { Source = uri };
        var dictionaries = app.Resources.MergedDictionaries;

        var existingThemes = dictionaries
            .Where(d => d.Source is not null &&
                        (d.Source.OriginalString.Contains("Theme/LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                         d.Source.OriginalString.Contains("Theme/DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var existing in existingThemes)
        {
            dictionaries.Remove(existing);
        }

        if (_currentThemeDictionary is not null)
        {
            dictionaries.Remove(_currentThemeDictionary);
        }

        dictionaries.Insert(0, nextDict);
        _currentThemeDictionary = nextDict;

        foreach (Window window in app.Windows)
        {
            ApplyWindowTitleBarTheme(window, darkMode);
        }
    }

    public static void ApplyWindowTitleBarTheme(Window window, bool? darkMode = null)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var value = (darkMode ?? IsDarkMode) ? 1 : 0;
            var hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
            if (hr != 0)
            {
                _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeFallback, ref value, sizeof(int));
            }
        }
        catch
        {
            // Ignore on older Windows versions that lack DWM dark title bar support.
        }
    }
}
