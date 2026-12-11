using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace VirtuaSwitcher.Services;

/// <summary>
/// Clears the layouts Windows remembers for each combination of connected displays
/// (the CCD "display database"). Stale entries there are what Windows falls back to
/// when a display reconnects or a game leaves exclusive fullscreen, so clearing them
/// fixes layouts that keep reverting. Windows rebuilds the keys on the next restart.
/// </summary>
public class DisplayDatabaseService
{
    private const string GraphicsDriversKey =
        @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers";

    private const int ERROR_CANCELLED = 1223; // user declined the UAC prompt

    public static string BackupFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VirtuaSwitcher", "DisplayDatabaseBackups");

    /// <summary>
    /// Backs up the GraphicsDrivers key to a .reg file, then deletes its Configuration
    /// and Connectivity subkeys. Runs reg.exe elevated, so the user sees a UAC prompt.
    /// Returns the backup file path on success, or an error message.
    /// </summary>
    public async Task<(bool success, string message)> ResetAsync()
    {
        Directory.CreateDirectory(BackupFolder);
        string backupPath = Path.Combine(
            BackupFolder, $"GraphicsDrivers-{DateTime.Now:yyyyMMdd-HHmmss}.reg");

        // Export must succeed before anything is deleted. Either subkey may already be
        // missing, so delete failures are ignored and the script exits 0 once the
        // backup exists.
        string script =
            $"reg export \"{GraphicsDriversKey}\" \"{backupPath}\" /y >nul" +
            $" && (reg delete \"{GraphicsDriversKey}\\Configuration\" /f >nul 2>&1" +
            $" & reg delete \"{GraphicsDriversKey}\\Connectivity\" /f >nul 2>&1" +
            " & exit 0)";

        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            // /s strips only the outer quotes, so the quoted paths inside survive.
            Arguments = $"/s /c \"{script}\"",
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return (false, "Could not start the reset.");

            await process.WaitForExitAsync();

            if (process.ExitCode != 0 || !File.Exists(backupPath))
                return (false, $"Backup failed (exit code {process.ExitCode}); nothing was deleted.");

            return (true, backupPath);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            return (false, "Reset cancelled; nothing was changed.");
        }
        catch (Exception ex)
        {
            return (false, $"Reset failed: {ex.Message}");
        }
    }
}
