using System.Windows;
using System.Windows.Interop;
using VirtuaSwitcher.ViewModels;

namespace VirtuaSwitcher.Views;

/// <summary>
/// The app window: a header with the save chip, and the Presets or Settings page below it.
/// Closing hides it to the tray; its handle also receives the global hotkeys.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HotkeyHandleReady?.Invoke(this, new WindowInteropHelper(this).Handle);
    }

    public event EventHandler<IntPtr>? HotkeyHandleReady;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Save a name edit that is still waiting for typing to stop, then hide to the tray.
        if (DataContext is MainViewModel vm)
        {
            vm.FlushPendingSave();
            vm.ShowPresetsCommand.Execute(null);
        }
        e.Cancel = true;
        Hide();
    }
}
