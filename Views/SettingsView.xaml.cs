using System.Windows;
using VirtuaSwitcher.ViewModels;

namespace VirtuaSwitcher.Views;

/// <summary>The Settings page: General, Displays, Diagnostics and About, one at a time.</summary>
public partial class SettingsView : System.Windows.Controls.UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    // -------------------------------------------------------------------------
    // Reset Windows display memory
    // -------------------------------------------------------------------------

    private async void ResetDisplayMemory_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel mainVm) return;
        var owner = Window.GetWindow(this);

        var confirm = System.Windows.MessageBox.Show(
            owner,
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
            owner,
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
}
