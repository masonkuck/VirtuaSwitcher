using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtuaSwitcher.Models;
using VirtuaSwitcher.Services;

namespace VirtuaSwitcher.ViewModels;

public enum SaveStatus
{
    Saved,
    Saving,
    Failed
}

/// <summary>What an apply did, for the tray balloon.</summary>
public record ApplyResult(string Message, bool IsError);

public partial class MainViewModel : ObservableObject
{
    private const string ReleaseNotesUrl = "https://github.com/masonkuck/VirtuaSwitcher/releases";

    private static readonly string LogsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VirtuaSwitcher", "logs");

    private readonly DisplayService _displayService;
    private readonly DisplayDatabaseService _displayDatabaseService;
    private readonly AudioService _audioService;
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly HotkeyService _hotkeyService;
    private readonly DisplayWatchService _displayWatchService;
    private readonly ThemeService _themeService;

    // "Saving…" stays up briefly so the chip doesn't flicker, then turns into "All changes saved".
    private readonly DispatcherTimer _savedTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    // The preset name saves shortly after typing stops rather than on every keystroke.
    private readonly DispatcherTimer _nameTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    // Success messages fade on their own; errors stay until dismissed.
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(6) };

    private PresetViewModel? _pendingNameSave;
    private Guid? _lastAppliedPresetId;
    private bool _loading;

    public ObservableCollection<PresetViewModel> Presets { get; } = [];

    [ObservableProperty]
    private PresetViewModel? _selectedPreset;

    // ---- Settings (persisted) ----

    [ObservableProperty]
    private bool _launchOnStartup;

    [ObservableProperty]
    private bool _autoRestoreEnabled;

    [ObservableProperty]
    private AppTheme _theme;

    [ObservableProperty]
    private bool _notifyOnApply = true;

    // ---- Navigation ----

    [ObservableProperty]
    private bool _isSettingsOpen;

    /// <summary>General, Displays, Diagnostics or About.</summary>
    [ObservableProperty]
    private string _settingsSection = "General";

    // ---- Save chip ----

    [ObservableProperty]
    private SaveStatus _saveStatus = SaveStatus.Saved;

    [ObservableProperty]
    private string? _saveError;

    // ---- Status line in the detail pane ----

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isStatusError;

    public string? ActivePresetName => Presets.FirstOrDefault(p => p.IsActive)?.Name;

    public string Version { get; } = ReadVersion();

    /// <summary>Raised when the tray menu needs rebuilding: order, names, hotkeys or active preset.</summary>
    public event Action? PresetsChanged;

    public MainViewModel(
        DisplayService displayService,
        DisplayDatabaseService displayDatabaseService,
        AudioService audioService,
        SettingsService settingsService,
        StartupService startupService,
        HotkeyService hotkeyService,
        DisplayWatchService displayWatchService,
        ThemeService themeService)
    {
        _displayService = displayService;
        _displayDatabaseService = displayDatabaseService;
        _audioService = audioService;
        _settingsService = settingsService;
        _startupService = startupService;
        _hotkeyService = hotkeyService;
        _displayWatchService = displayWatchService;
        _themeService = themeService;

        _savedTimer.Tick += (_, _) =>
        {
            _savedTimer.Stop();
            if (SaveStatus == SaveStatus.Saving) SaveStatus = SaveStatus.Saved;
        };
        _nameTimer.Tick += (_, _) => FlushPendingSave();
        _statusTimer.Tick += (_, _) => DismissStatus();

        // Applying loaded values must not write the file back or flash the save chip.
        _loading = true;
        try
        {
            var settings = _settingsService.Load();
            foreach (var preset in settings.Presets)
                Presets.Add(WirePreset(new PresetViewModel(preset, _displayService, _audioService)));

            LaunchOnStartup = _startupService.IsEnabled();
            NotifyOnApply = settings.NotifyOnApply;
            Theme = settings.Theme;
            _themeService.Apply(Theme); // also covers the default, where OnThemeChanged doesn't fire

            // Restore auto-restore configuration and point the watcher at the remembered current preset.
            _lastAppliedPresetId = settings.LastAppliedPresetId;
            AutoRestoreEnabled = settings.AutoRestoreEnabled;
            _displayWatchService.Enabled = AutoRestoreEnabled;
            _displayWatchService.TargetPreset = Presets
                .FirstOrDefault(p => p.Id == _lastAppliedPresetId)?.GetModel();
            UpdateActiveFlags();

            SelectedPreset = Presets.FirstOrDefault(p => p.IsActive) ?? Presets.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }
    }

    // -------------------------------------------------------------------------
    // Navigation
    // -------------------------------------------------------------------------

    [RelayCommand]
    private void OpenSettings()
    {
        FlushPendingSave();
        IsSettingsOpen = true;
    }

    [RelayCommand]
    private void ShowPresets() => IsSettingsOpen = false;

    // -------------------------------------------------------------------------
    // Presets
    // -------------------------------------------------------------------------

    [RelayCommand]
    public void AddPreset()
    {
        FlushPendingSave();
        var preset = new DisplayPreset { Name = "New Preset" };
        var vm = WirePreset(new PresetViewModel(preset, _displayService, _audioService));
        Presets.Add(vm);
        SelectedPreset = vm;
        Save();
        PresetsChanged?.Invoke();
    }

    [RelayCommand]
    public void DeletePreset(PresetViewModel? vm)
    {
        vm ??= SelectedPreset;
        if (vm is null) return;

        if (ReferenceEquals(_pendingNameSave, vm))
        {
            _nameTimer.Stop();
            _pendingNameSave = null;
        }

        int index = Presets.IndexOf(vm);
        Presets.Remove(vm);
        if (SelectedPreset == vm || SelectedPreset is null)
            SelectedPreset = Presets.Count == 0 ? null : Presets[Math.Clamp(index, 0, Presets.Count - 1)];

        // If the current (auto-restore) preset was deleted, forget it so we don't re-apply a stale config.
        if (_lastAppliedPresetId == vm.Id)
        {
            _lastAppliedPresetId = null;
            _displayWatchService.TargetPreset = null;
            UpdateActiveFlags();
        }

        Save();
        RehookHotkeys();
        PresetsChanged?.Invoke();
    }

    /// <summary>The "Apply preset" button. Its result shows in the status line.</summary>
    [RelayCommand]
    private Task ApplyPreset(PresetViewModel? vm) => ApplyAsync(vm);

    /// <summary>Applies a preset; returns what happened, or null if there was nothing to apply.</summary>
    public async Task<ApplyResult?> ApplyAsync(PresetViewModel? vm)
    {
        vm ??= SelectedPreset;
        if (vm is null) return null;
        FlushPendingSave();

        // Applies run off the UI thread, so a quick double hotkey press must queue, not overlap.
        // The gate is shared with auto-restore so the two never change displays at the same time.
        ApplyResult result;
        var gate = _displayService.ApplyGate;
        await gate.WaitAsync();
        try
        {
            var model = vm.GetModel();
            var timer = Stopwatch.StartNew();
            var displayError = await Task.Run(() => _displayService.ApplyPreset(model));
            var error = displayError;
            Diagnostics.Event($"Apply \"{vm.Name}\": display {displayError ?? "ok"} in {timer.ElapsedMilliseconds} ms");

            if (displayError is null)
            {
                // This is now the "current" preset — remember it so auto-restore re-applies it.
                SetCurrentPreset(vm);

                if (model.AudioDeviceId is not null)
                {
                    // Wait for Windows to bring the display online and register its audio endpoint
                    await Task.Delay(1500);
                    timer.Restart();
                    error = await Task.Run(() => _audioService.SetDefaultPlaybackDevice(model.AudioDeviceId));
                    Diagnostics.Event($"Apply \"{vm.Name}\": audio {error ?? "ok"} in {timer.ElapsedMilliseconds} ms");
                }
            }

            result = new ApplyResult(error ?? $"Applied preset \"{vm.Name}\".", error is not null);
        }
        catch (Exception ex)
        {
            Diagnostics.Event($"Apply \"{vm.Name}\" threw: {ex}");
            result = new ApplyResult($"Failed to apply preset \"{vm.Name}\": {ex.Message}", true);
        }
        finally
        {
            gate.Release();
        }

        SetStatus(result.Message, result.IsError);
        return result;
    }

    public async Task<ApplyResult?> ApplyPresetByIdAsync(Guid id)
    {
        var vm = Presets.FirstOrDefault(p => p.Id == id);
        return vm is null ? null : await ApplyAsync(vm);
    }

    /// <summary>Moves a preset to a new position while it is being dragged (not saved yet).</summary>
    public void MovePreset(PresetViewModel vm, int newIndex)
    {
        int oldIndex = Presets.IndexOf(vm);
        if (oldIndex < 0 || newIndex < 0 || newIndex >= Presets.Count || oldIndex == newIndex) return;
        Presets.Move(oldIndex, newIndex);
    }

    /// <summary>Saves the preset order after a drag and rebuilds the tray menu to match.</summary>
    public void CommitPresetOrder()
    {
        Save();
        PresetsChanged?.Invoke();
    }

    public void SavePreset(PresetViewModel vm)
    {
        if (ReferenceEquals(_pendingNameSave, vm))
        {
            _nameTimer.Stop();
            _pendingNameSave = null;
        }

        vm.CommitChanges();
        Save();
        RehookHotkeys();
        PresetsChanged?.Invoke();
    }

    /// <summary>Saves a name edit that is still waiting for typing to stop.</summary>
    public void FlushPendingSave()
    {
        _nameTimer.Stop();
        if (_pendingNameSave is { } vm)
        {
            _pendingNameSave = null;
            SavePreset(vm);
        }
    }

    // -------------------------------------------------------------------------
    // Hotkeys
    // -------------------------------------------------------------------------

    public void SetHotkey(HotkeyBinding? binding)
    {
        if (SelectedPreset is not { } preset) return;
        preset.Hotkey = binding;
        SavePreset(preset);
    }

    [RelayCommand]
    private void ClearHotkey() => SetHotkey(null);

    public void RehookHotkeys()
    {
        var warnings = _hotkeyService.RegisterPresetHotkeys(Presets.Select(p => p.GetModel()));
        if (warnings.Count > 0)
            SetStatus(warnings[0], isError: true);
    }

    // -------------------------------------------------------------------------
    // Settings page
    // -------------------------------------------------------------------------

    partial void OnLaunchOnStartupChanged(bool value)
    {
        if (_loading) return;
        try
        {
            if (value) _startupService.Enable();
            else       _startupService.Disable();
        }
        catch (Exception ex)
        {
            Diagnostics.Event($"Launch at startup change failed: {ex.Message}");
            SetStatus($"Couldn't change Launch at Windows startup: {ex.Message}", isError: true);
        }
        Save();
    }

    partial void OnAutoRestoreEnabledChanged(bool value)
    {
        _displayWatchService.Enabled = value;
        Save();
    }

    partial void OnThemeChanged(AppTheme value)
    {
        _themeService.Apply(value);
        Save();
    }

    partial void OnNotifyOnApplyChanged(bool value) => Save();

    /// <summary>
    /// Clears Windows' saved display layouts (after backing them up).
    /// Returns true on success; the status line says what happened either way.
    /// </summary>
    public async Task<bool> ResetWindowsDisplayMemoryAsync()
    {
        SetStatus("Resetting Windows display memory...", isError: false);
        var (success, message) = await _displayDatabaseService.ResetAsync();
        SetStatus(success
            ? $"Windows display memory cleared. Backup saved to {message}. Restart to finish."
            : message, isError: !success);
        return success;
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(LogsFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LogsFolder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't open the logs folder: {ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    private void OpenReleaseNotes()
    {
        try
        {
            Process.Start(new ProcessStartInfo(ReleaseNotesUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't open the release notes: {ex.Message}", isError: true);
        }
    }

    // -------------------------------------------------------------------------
    // Status line
    // -------------------------------------------------------------------------

    public void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsStatusError = isError;
        _statusTimer.Stop();
        if (!isError) _statusTimer.Start();
    }

    [RelayCommand]
    private void DismissStatus()
    {
        _statusTimer.Stop();
        StatusMessage = null;
        IsStatusError = false;
    }

    // -------------------------------------------------------------------------
    // Internals
    // -------------------------------------------------------------------------

    /// <summary>Records the most recently applied preset and points the watcher at it.</summary>
    private void SetCurrentPreset(PresetViewModel vm)
    {
        _lastAppliedPresetId = vm.Id;
        _displayWatchService.TargetPreset = vm.GetModel();
        UpdateActiveFlags();
        Save();
        PresetsChanged?.Invoke();
    }

    private void UpdateActiveFlags()
    {
        foreach (var p in Presets)
            p.IsActive = p.Id == _lastAppliedPresetId;
        OnPropertyChanged(nameof(ActivePresetName));
    }

    private PresetViewModel WirePreset(PresetViewModel vm)
    {
        vm.RequestSave = () => SavePreset(vm);
        vm.PropertyChanged += OnPresetPropertyChanged;
        return vm;
    }

    private void OnPresetPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName != nameof(PresetViewModel.Name) || sender is not PresetViewModel vm) return;

        // Show "Saving…" straight away; the write happens once typing pauses.
        if (_pendingNameSave is { } other && !ReferenceEquals(other, vm))
            FlushPendingSave();
        _pendingNameSave = vm;
        _savedTimer.Stop();
        SaveStatus = SaveStatus.Saving;
        _nameTimer.Stop();
        _nameTimer.Start();

        if (vm.IsActive) OnPropertyChanged(nameof(ActivePresetName));
    }

    partial void OnSelectedPresetChanged(PresetViewModel? oldValue, PresetViewModel? newValue)
    {
        if (oldValue is not null && ReferenceEquals(_pendingNameSave, oldValue))
            FlushPendingSave();

        // Show the devices connected now, not the ones from when the app started.
        newValue?.RefreshAudioDevices();
    }

    private void Save()
    {
        if (_loading) return;

        var settings = new AppSettings
        {
            LaunchOnStartup = LaunchOnStartup,
            AutoRestoreEnabled = AutoRestoreEnabled,
            LastAppliedPresetId = _lastAppliedPresetId,
            Theme = Theme,
            NotifyOnApply = NotifyOnApply,
            Presets = [..Presets.Select(p => p.GetModel())]
        };

        _savedTimer.Stop();
        SaveStatus = SaveStatus.Saving;

        // A failed save (file briefly locked by antivirus or sync) must not abort an apply or startup.
        try
        {
            _settingsService.Save(settings);
            SaveError = null;
            _savedTimer.Start();
        }
        catch (Exception ex)
        {
            Diagnostics.Event($"Settings save failed: {ex.Message}");
            SaveError = $"Couldn't save: {ex.Message}";
            SaveStatus = SaveStatus.Failed;
        }
    }

    private static string ReadVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? assembly.GetName().Version?.ToString(3)
                      ?? "";
        int plus = version.IndexOf('+'); // drop the source-revision suffix
        return plus >= 0 ? version[..plus] : version;
    }
}
