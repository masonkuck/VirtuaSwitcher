using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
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
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        AnnounceSaveStatus(viewModel, announce: false);
    }

    /// <summary>Lets screen readers hear the save chip and the status line as they change.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel vm) return;
        if (e.PropertyName is nameof(MainViewModel.SaveStatus) or nameof(MainViewModel.SaveError))
            AnnounceSaveStatus(vm, announce: true);
        else if (e.PropertyName == nameof(MainViewModel.StatusMessage) && vm.StatusMessage is not null)
            RaiseLiveRegionChanged(StatusStrip);
    }

    private void AnnounceSaveStatus(MainViewModel vm, bool announce)
    {
        AutomationProperties.SetName(SaveChip, vm.SaveStatus switch
        {
            SaveStatus.Saving => "Saving",
            SaveStatus.Failed => vm.SaveError ?? "Couldn't save",
            _ => "All changes saved"
        });
        if (announce) RaiseLiveRegionChanged(SaveChip);
    }

    private static void RaiseLiveRegionChanged(UIElement element) =>
        UIElementAutomationPeer.FromElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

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
