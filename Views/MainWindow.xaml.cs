using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using VirtuaSwitcher.Models;
using VirtuaSwitcher.ViewModels;

namespace VirtuaSwitcher.Views;

public partial class MainWindow : Window
{
    private bool _recordingHotkey;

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
        // Save current preset before hiding, in case the user edited the name without blurring
        SaveCurrent();
        e.Cancel = true;
        Hide();
    }

    // -------------------------------------------------------------------------
    // Auto-save helpers
    // -------------------------------------------------------------------------

    private void SaveCurrent()
    {
        if (DataContext is MainViewModel vm && vm.SelectedPreset is { } preset)
            vm.SavePreset(preset);
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e) => SaveCurrent();

    private void Save_Click(object sender, RoutedEventArgs e) => SaveCurrent();

    // -------------------------------------------------------------------------
    // Hotkey recorder
    // -------------------------------------------------------------------------

    private void HotkeyBox_GotFocus(object sender, RoutedEventArgs e)
    {
        _recordingHotkey = true;
        // Highlight the box to show it's in recording mode — do NOT set .Text
        // (setting Text breaks the OneWay binding permanently)
        if (sender is System.Windows.Controls.TextBox tb)
            tb.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(232, 240, 254));
    }

    private void HotkeyBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _recordingHotkey = false;
        if (sender is System.Windows.Controls.TextBox tb)
            tb.Background = System.Windows.Media.Brushes.White;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_recordingHotkey) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl
                or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin
                or Key.Tab or Key.Escape)
            return;

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None) return;

        var binding = new HotkeyBinding { Modifiers = modifiers, Key = key };

        if (DataContext is MainViewModel mainVm && mainVm.SelectedPreset is { } preset)
        {
            preset.Hotkey = binding; // PropertyChanged fires → OneWay binding updates TextBox
            mainVm.SavePreset(preset);
        }

        _recordingHotkey = false;
        if (sender is System.Windows.Controls.TextBox box)
            box.Background = System.Windows.Media.Brushes.White;
    }

    private void ClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel mainVm && mainVm.SelectedPreset is { } preset)
        {
            preset.Hotkey = null;
            mainVm.SavePreset(preset);
        }
    }

    // -------------------------------------------------------------------------
    // Reset Windows display memory
    // -------------------------------------------------------------------------

    private async void ResetDisplayMemory_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel mainVm) return;

        var confirm = System.Windows.MessageBox.Show(
            this,
            "This clears the display layouts Windows remembers for each combination of " +
            "monitors, so it stops reverting to old ones.\n\n" +
            "A backup of the registry key is saved first, then Windows will ask for admin " +
            "permission. Your VirtuaSwitcher presets are not affected.\n\n" +
            "After restarting, apply your preset once so Windows saves it again.\n\n" +
            "Continue?",
            "Reset Windows Display Memory",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        bool success = await mainVm.ResetWindowsDisplayMemoryAsync();
        if (!success) return;

        var restart = System.Windows.MessageBox.Show(
            this,
            "Windows display memory was cleared. A restart is needed to finish.\n\n" +
            "Restart now? Save any open work first.",
            "Reset Windows Display Memory",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (restart == MessageBoxResult.Yes)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/r /t 0",
                UseShellExecute = false,
                CreateNoWindow = true
            });
    }

    private void AudioCombo_DropDownOpened(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel mainVm && mainVm.SelectedPreset is { } preset)
            preset.RefreshAudioDevices();
    }

    private void ClearAudio_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel mainVm && mainVm.SelectedPreset is { } preset)
        {
            preset.SelectedAudioDevice = null;
            mainVm.SavePreset(preset);
        }
    }
}
