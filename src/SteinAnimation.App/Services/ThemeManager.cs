using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SteinAnimation.Core.Settings;
using Microsoft.Win32;

namespace SteinAnimation.App.Services;

/// <summary>Light/dark theme switching, following Windows or the user's choice, plus Mica on Windows 11.</summary>
public sealed class ThemeManager : IDisposable
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmsbtMainWindow = 2; // Mica

    private ThemePreference _preference = ThemePreference.System;

    public ThemeManager() => SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

    public event EventHandler? ThemeChanged;

    public bool IsDark { get; private set; }

    /// <summary>Mica needs Windows 11 22H2 (build 22621) or later.</summary>
    public static bool SupportsMica => Environment.OSVersion.Version.Build >= 22621;

    public void Apply(ThemePreference preference)
    {
        _preference = preference;
        var dark = preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => IsSystemDark(),
        };

        IsDark = dark;
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var uri = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative);
        var existing = dictionaries.FirstOrDefault(d => d.Source is { } s && s.OriginalString.StartsWith("Themes/", StringComparison.Ordinal) && !s.OriginalString.EndsWith("Controls.xaml", StringComparison.Ordinal));
        var replacement = new ResourceDictionary { Source = uri };
        if (existing is null)
        {
            dictionaries.Insert(0, replacement);
        }
        else
        {
            dictionaries[dictionaries.IndexOf(existing)] = replacement;
        }

        foreach (Window window in Application.Current.Windows)
        {
            ApplyToWindow(window);
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyToWindow(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var dark = IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        if (SupportsMica)
        {
            var backdrop = DwmsbtMainWindow;
            DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
        }
    }

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_preference == ThemePreference.System && e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)
        {
            Application.Current?.Dispatcher.BeginInvoke(() => Apply(_preference));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
