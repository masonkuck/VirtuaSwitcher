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

        // Splash screen
        var splash = new SplashWindow();
        splash.Show();

        // Plain DI container. Host.CreateDefaultBuilder is deliberately avoided: it adds a recursive
        // file watcher on the working directory (System32 when auto-started) that this app never uses.
        var services = new ServiceCollection();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<DisplayService>();
        services.AddSingleton<DisplayDatabaseService>();
        services.AddSingleton<AudioService>();
        services.AddSingleton<StartupService>();
        services.AddSingleton<HotkeyService>();
        services.AddSingleton<DisplayWatchService>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();

        _mainViewModel = _services.GetRequiredService<MainViewModel>();
        _mainWindow    = _services.GetRequiredService<MainWindow>();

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
            {
                await _mainViewModel.ApplyPresetByIdAsync(presetId);
                ShowBalloon(_mainViewModel.StatusMessage ?? "Preset applied.");
            });
        };

        // Rebuild tray menu when presets change
        _mainViewModel.PresetsChanged += BuildContextMenu;

        // Surface auto-restore activity and start watching for display-topology changes
        var displayWatchService = _services.GetRequiredService<DisplayWatchService>();
        displayWatchService.StatusReported += message =>
        {
            _mainViewModel.StatusMessage = message;
            ShowBalloon(message);
        };
        displayWatchService.Start();

        // Build tray icon
        BuildTrayIcon();

        // Memory safety net: warn, then close cleanly before the whole system runs out.
        Diagnostics.MemoryWarning += message => Dispatcher.InvokeAsync(() => ShowBalloon(message));
        Diagnostics.MemoryLimitReached += message => Dispatcher.InvokeAsync(() =>
        {
            ShowBalloon(message);
            Shutdown();
        });

        // Keep window hidden but ensure it gets an HWND so hotkeys work
        _mainWindow.Show();
        _mainWindow.Hide();

        splash.CloseWithFade();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Diagnostics.Stop();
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
            Icon = CreatePlaceholderIcon(),
            Text = "VirtuaSwitcher",
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ShowSettingsWindow();

        BuildContextMenu();
    }

    private void BuildContextMenu()
    {
        if (_notifyIcon is null || _mainViewModel is null) return;

        var menu = new WinForms.ContextMenuStrip();

        foreach (var preset in _mainViewModel.Presets)
        {
            var presetCopy = preset; // capture for closure
            var item = new WinForms.ToolStripMenuItem(preset.Name);
            item.Click += async (_, _) =>
            {
                await _mainViewModel.ApplyPresetAsync(presetCopy);
                ShowBalloon(_mainViewModel.StatusMessage ?? "Preset applied.");
            };
            menu.Items.Add(item);
        }

        if (_mainViewModel.Presets.Count > 0)
            menu.Items.Add(new WinForms.ToolStripSeparator());

        var settingsItem = new WinForms.ToolStripMenuItem("Settings...");
        settingsItem.Click += (_, _) => ShowSettingsWindow();
        menu.Items.Add(settingsItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var exitItem = new WinForms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => Shutdown();
        menu.Items.Add(exitItem);

        // Dispose the previous menu (and its items) before swapping — ContextMenuStrip
        // and ToolStripMenuItem are IDisposable and hold native handles. This rebuilds
        // on every PresetsChanged, so failing to dispose leaks a menu per change.
        var previous = _notifyIcon.ContextMenuStrip;
        _notifyIcon.ContextMenuStrip = menu;
        previous?.Dispose();
    }

    private void ShowSettingsWindow()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    private void ShowBalloon(string message)
    {
        _notifyIcon?.ShowBalloonTip(
            timeout: 2000,
            tipTitle: "VirtuaSwitcher",
            tipText: message,
            tipIcon: WinForms.ToolTipIcon.Info);
    }

    private static Icon CreatePlaceholderIcon()
    {
        var uri = new Uri("pack://application:,,,/Resources/icon.png");
        var stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
        if (stream is not null)
        {
            using var bmp = new Bitmap(stream);
            var hicon = bmp.GetHicon();
            return Icon.FromHandle(hicon);
        }

        // Fallback if resource is missing
        using var fallback = new Bitmap(32, 32);
        using var g = Graphics.FromImage(fallback);
        g.Clear(System.Drawing.Color.FromArgb(26, 115, 232));
        return Icon.FromHandle(fallback.GetHicon());
    }
}
