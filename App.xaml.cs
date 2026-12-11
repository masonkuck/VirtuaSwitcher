using System.Drawing;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using VirtuaSwitcher.Services;
using VirtuaSwitcher.ViewModels;
using VirtuaSwitcher.Views;
using WinForms = System.Windows.Forms;

namespace VirtuaSwitcher;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private WinForms.NotifyIcon? _notifyIcon;
    private System.Threading.Mutex? _mutex;
    private bool _ownsMutex;
    private MainWindow? _mainWindow;
    private MainViewModel? _mainViewModel;
    private ThemeService? _themeService;

    // Shared by every rebuild of the tray menu; a menu doesn't dispose the fonts it is given.
    private static readonly Font MenuFont = new("Segoe UI", 10.5f);
    private static readonly Font ActiveMenuFont = new("Segoe UI Semibold", 10.5f);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single-instance guard
        _mutex = new System.Threading.Mutex(true, "Global\\VirtuaSwitcher", out _ownsMutex);
        if (!_ownsMutex)
        {
            System.Windows.MessageBox.Show(
                "VirtuaSwitcher is already running. Check the system tray.",
                "VirtuaSwitcher",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        Diagnostics.Start(Dispatcher);

        // Plain DI container. Host.CreateDefaultBuilder is deliberately avoided: it adds a recursive
        // file watcher on the working directory (System32 when auto-started) that this app never uses.
        var services = new ServiceCollection();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<DisplayService>();
        services.AddSingleton<DisplayDatabaseService>();
        services.AddSingleton<AudioService>();
        services.AddSingleton<StartupService>();
        services.AddSingleton<HotkeyService>();
        services.AddSingleton<DisplayWatchService>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();

        // Pick the theme before anything is drawn, so the splash doesn't flash the wrong colours.
        _themeService = _services.GetRequiredService<ThemeService>();
        _themeService.Apply(_services.GetRequiredService<SettingsService>().Load().Theme);
        _themeService.Changed += BuildContextMenu;

        // Splash screen
        var splash = new SplashWindow();
        splash.Show();

        _mainViewModel = _services.GetRequiredService<MainViewModel>();
        _mainWindow    = _services.GetRequiredService<MainWindow>();
        _themeService.Attach(_mainWindow);

        // Hook hotkey HWND initialization
        _mainWindow.HotkeyHandleReady += (_, hwnd) =>
        {
            _services.GetRequiredService<HotkeyService>().Initialize(hwnd);
            _mainViewModel.RehookHotkeys();
        };

        // Wire hotkey trigger → apply preset
        var hotkeyService = _services.GetRequiredService<HotkeyService>();
        hotkeyService.HotkeyTriggered += async (_, presetId) =>
        {
            await Dispatcher.InvokeAsync(async () =>
                ReportApply(await _mainViewModel.ApplyPresetByIdAsync(presetId)));
        };

        // Rebuild tray menu when presets, their order or the active one change
        _mainViewModel.PresetsChanged += BuildContextMenu;

        // Surface auto-restore activity and start watching for display-topology changes
        var displayWatchService = _services.GetRequiredService<DisplayWatchService>();
        displayWatchService.StatusReported += (message, isError) =>
        {
            _mainViewModel.SetStatus(message, isError);
            if (isError || _mainViewModel.NotifyOnApply)
                ShowBalloon(message, isError);
        };
        displayWatchService.Start();

        // Build tray icon
        BuildTrayIcon();

        // Memory safety net: warn, then close cleanly before the whole system runs out.
        Diagnostics.MemoryWarning += message => Dispatcher.InvokeAsync(() => ShowBalloon(message, isError: true));
        Diagnostics.MemoryLimitReached += message => Dispatcher.InvokeAsync(() =>
        {
            ShowBalloon(message, isError: true);
            Shutdown();
        });

        // Keep window hidden but ensure it gets an HWND so hotkeys work
        _mainWindow.Show();
        _mainWindow.Hide();

        splash.CloseWithFade();

#if DEBUG
        // Debug builds only: open the window (--show) or the tray menu (--tray-menu) at startup,
        // so the UI can be checked without clicking the tray icon.
        if (e.Args.Contains("--show")) ShowMainWindow();
        if (e.Args.Contains("--tray-menu"))
            Dispatcher.BeginInvoke(() =>
            {
                // Open it the way a right-click on the icon does, then log where it is.
                typeof(WinForms.NotifyIcon)
                    .GetMethod("ShowContextMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.Invoke(_notifyIcon, null);
                if (_notifyIcon?.ContextMenuStrip is { } m)
                    Diagnostics.Event($"Debug tray menu at {m.Bounds} dpi {m.DeviceDpi}");
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
#endif
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Diagnostics.Stop();
        if (_themeService is not null) _themeService.Changed -= BuildContextMenu;
        _notifyIcon?.ContextMenuStrip?.Dispose();
        _notifyIcon?.Dispose();

        // A second instance never owned the mutex, and releasing it from there would throw.
        if (_ownsMutex)
            _mutex?.ReleaseMutex();
        _mutex?.Dispose();

        _services?.Dispose();

        base.OnExit(e);
    }

    // -------------------------------------------------------------------------
    // Tray icon
    // -------------------------------------------------------------------------

    private void BuildTrayIcon()
    {
        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "VirtuaSwitcher",
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ShowMainWindow();

        BuildContextMenu();
    }

    private void BuildContextMenu()
    {
        if (_notifyIcon is null || _mainViewModel is null) return;

        var palette = TrayPalette.FromResources();
        var menu = new WinForms.ContextMenuStrip
        {
            Renderer = new ThemedToolStripRenderer(palette),
            Font = MenuFont,
            ShowCheckMargin = false,
            ShowImageMargin = false,
            BackColor = palette.Menu,
            ForeColor = palette.Text
        };
        menu.HandleCreated += (_, _) => TrayMenuWindow.RoundCorners(menu.Handle);

        menu.Items.Add(new TrayHeaderItem(_mainViewModel.ActivePresetName ?? "None", palette));

        // Presets in the app's order, the active one ticked, shortcuts right-aligned.
        foreach (var preset in _mainViewModel.Presets)
        {
            var presetCopy = preset; // capture for closure
            var item = new TrayMenuItem(preset.Name, preset.Hotkey?.ToString()) { Checked = preset.IsActive };
            if (preset.IsActive)
                item.Font = ActiveMenuFont;
            item.Click += async (_, _) => ReportApply(await _mainViewModel.ApplyAsync(presetCopy));
            menu.Items.Add(item);
        }

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var openItem = new TrayMenuItem("Open VirtuaSwitcher");
        openItem.Click += (_, _) => ShowMainWindow();
        menu.Items.Add(openItem);

        var exitItem = new TrayMenuItem("Exit");
        exitItem.Click += (_, _) => Shutdown();
        menu.Items.Add(exitItem);

        // The dropdown sizes itself from the stock text metrics, which don't know about the
        // custom row layout, so widen it to the widest row. Done on each open, at the DPI of
        // the screen it opens on (the tray can be on a monitor scaled differently).
        menu.Opening += (_, _) =>
        {
            int widest = menu.Items.Cast<WinForms.ToolStripItem>().Max(i => i.GetPreferredSize(System.Drawing.Size.Empty).Width);
            menu.MinimumSize = new System.Drawing.Size(widest + menu.Padding.Horizontal + 4, 0);
        };

        // Dispose the previous menu (and its items) before swapping — ContextMenuStrip
        // and ToolStripMenuItem are IDisposable and hold native handles. This rebuilds
        // on every PresetsChanged, so failing to dispose leaks a menu per change.
        var previous = _notifyIcon.ContextMenuStrip;
        _notifyIcon.ContextMenuStrip = menu;
        previous?.Dispose();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    /// <summary>Balloon after a tray or hotkey apply: errors always, successes only if the user wants them.</summary>
    private void ReportApply(ApplyResult? result)
    {
        if (result is null || _mainViewModel is null) return;
        if (result.IsError || _mainViewModel.NotifyOnApply)
            ShowBalloon(result.Message, result.IsError);
    }

    private void ShowBalloon(string message, bool isError)
    {
        _notifyIcon?.ShowBalloonTip(
            timeout: 2000,
            tipTitle: "VirtuaSwitcher",
            tipText: message,
            tipIcon: isError ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);
    }

    private static Icon LoadTrayIcon()
    {
        // Load the .ico at the tray's own size, so Windows uses the hand-tuned 16 px (or larger
        // at higher DPI) image rather than shrinking a big one.
        var uri = new Uri("pack://application:,,,/Resources/icon_active.ico");
        if (System.Windows.Application.GetResourceStream(uri)?.Stream is { } stream)
        {
            using (stream)
                return new Icon(stream, WinForms.SystemInformation.SmallIconSize);
        }

        // Fallback if resource is missing
        using var fallback = new Bitmap(32, 32);
        using var g = Graphics.FromImage(fallback);
        g.Clear(System.Drawing.Color.FromArgb(0x2F, 0x5B, 0xEA));
        return Icon.FromHandle(fallback.GetHicon());
    }
}
