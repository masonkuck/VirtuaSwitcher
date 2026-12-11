using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using VirtuaSwitcher.Models;

namespace VirtuaSwitcher.Services;

/// <summary>
/// Swaps the light and dark palettes at runtime and keeps window title bars in step.
/// The palette is the first merged dictionary in App.xaml; every brush is used through
/// DynamicResource, so open windows restyle in place.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private static readonly Uri LightUri = new("pack://application:,,,/Themes/Light.xaml");
    private static readonly Uri DarkUri  = new("pack://application:,,,/Themes/Dark.xaml");

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private bool _listening;
    private bool? _applied; // null until a palette has been chosen; App.xaml starts with Light

    public AppTheme Mode { get; private set; } = AppTheme.System;
    public bool IsDark { get; private set; }

    /// <summary>Raised on the UI thread after the palette changes.</summary>
    public event Action? Changed;

    public void Apply(AppTheme mode)
    {
        Mode = mode;

        // Follow Windows only while in System mode. SystemEvents holds a static reference,
        // so the handler is removed again in Dispose.
        if (mode == AppTheme.System && !_listening)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _listening = true;
        }
        else if (mode != AppTheme.System && _listening)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _listening = false;
        }

        Refresh();
    }

    /// <summary>Sets the dark or light title bar on a window, now and whenever the theme changes.</summary>
    public void Attach(Window window)
    {
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
            SetTitleBar(window, IsDark);
        else
            window.SourceInitialized += (_, _) => SetTitleBar(window, IsDark);
    }

    public void Dispose()
    {
        if (_listening)
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _listening = false;
    }

    private void Refresh()
    {
        bool dark = Mode switch
        {
            AppTheme.Dark  => true,
            AppTheme.Light => false,
            _              => !SystemAppsUseLightTheme()
        };

        var app = System.Windows.Application.Current;
        if (app is null) return;

        if (_applied == dark) return;
        _applied = dark;
        IsDark = dark;

        var dictionaries = app.Resources.MergedDictionaries;
        var palette = new ResourceDictionary { Source = dark ? DarkUri : LightUri };
        if (dictionaries.Count > 0) dictionaries[0] = palette;
        else dictionaries.Add(palette);

        foreach (Window window in app.Windows)
            SetTitleBar(window, dark);

        Diagnostics.Event($"Theme: {Mode} ({(dark ? "dark" : "light")})");
        Changed?.Invoke();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        // Light/dark changes arrive as General. The event can come from another thread.
        if (e.Category != UserPreferenceCategory.General) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (Mode == AppTheme.System) Refresh();
        });
    }

    private static bool SystemAppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch
        {
            return true;
        }
    }

    // -------------------------------------------------------------------------
    // Title bar
    // -------------------------------------------------------------------------

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static void SetTitleBar(Window window, bool dark)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int value = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));

        // Windows 10 only repaints the caption on the next activation change; toggling the
        // non-client active state makes a live theme change show straight away.
        if (window.IsVisible)
        {
            bool active = window.IsActive;
            SendMessage(hwnd, WM_NCACTIVATE, (IntPtr)(active ? 0 : 1), IntPtr.Zero);
            SendMessage(hwnd, WM_NCACTIVATE, (IntPtr)(active ? 1 : 0), IntPtr.Zero);
        }
    }

    private const int WM_NCACTIVATE = 0x0086;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}
