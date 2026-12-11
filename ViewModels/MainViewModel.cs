using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtuaSwitcher.Models;
using VirtuaSwitcher.Services;

namespace VirtuaSwitcher.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly DisplayService _displayService;
    private readonly DisplayDatabaseService _displayDatabaseService;
    private readonly AudioService _audioService;
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly HotkeyService _hotkeyService;
    private readonly DisplayWatchService _displayWatchService;

    private Guid? _lastAppliedPresetId;

    public ObservableCollection<PresetViewModel> Presets { get; } = [];

    [ObservableProperty]
    private PresetViewModel? _selectedPreset;

    [ObservableProperty]
    private bool _launchOnStartup;

    [ObservableProperty]
    private bool _autoRestoreEnabled;

    [ObservableProperty]
    private string? _statusMessage;

    public event Action? PresetsChanged;

    public MainViewModel(
        DisplayService displayService,
        DisplayDatabaseService displayDatabaseService,
        AudioService audioService,
        SettingsService settingsService,
        StartupService startupService,
        HotkeyService hotkeyService,
        DisplayWatchService displayWatchService)
    {
        _displayService = displayService;
        _displayDatabaseService = displayDatabaseService;
        _audioService = audioService;
        _settingsService = settingsService;
        _startupService = startupService;
        _hotkeyService = hotkeyService;
        _displayWatchService = displayWatchService;

        var settings = _settingsService.Load();
        foreach (var preset in settings.Presets)
            Presets.Add(WirePreset(new PresetViewModel(preset, _displayService, _audioService)));

        LaunchOnStartup = _startupService.IsEnabled();

        // Restore auto-restore configuration and point the watcher at the remembered current preset.
        _lastAppliedPresetId = settings.LastAppliedPresetId;
        AutoRestoreEnabled = settings.AutoRestoreEnabled; // fires OnAutoRestoreEnabledChanged → sets Enabled
        _displayWatchService.TargetPreset = Presets
            .FirstOrDefault(p => p.Id == _lastAppliedPresetId)?.GetModel();
    }

    [RelayCommand]
    public void AddPreset()
    {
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

        Presets.Remove(vm);
        if (SelectedPreset == vm)
            SelectedPreset = Presets.LastOrDefault();

        // If the current (auto-restore) preset was deleted, forget it so we don't re-apply a stale config.
        if (_lastAppliedPresetId == vm.Id)
        {
            _lastAppliedPresetId = null;
            _displayWatchService.TargetPreset = null;
        }

        Save();
        RehookHotkeys();
        PresetsChanged?.Invoke();
    }

    [RelayCommand]
    public async Task ApplyPresetAsync(PresetViewModel? vm)
    {
        vm ??= SelectedPreset;
        if (vm is null) return;

        // Applies run off the UI thread, so a quick double hotkey press must queue, not overlap.
        // The gate is shared with auto-restore so the two never change displays at the same time.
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

            StatusMessage = error ?? $"Applied preset \"{vm.Name}\".";
        }
        catch (Exception ex)
        {
            Diagnostics.Event($"Apply \"{vm.Name}\" threw: {ex}");
            StatusMessage = $"Failed to apply preset \"{vm.Name}\": {ex.Message}";
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Clears Windows' saved display layouts (after backing them up).
    /// Returns true on success; StatusMessage says what happened either way.
    /// </summary>
    public async Task<bool> ResetWindowsDisplayMemoryAsync()
    {
        StatusMessage = "Resetting Windows display memory...";
        var (success, message) = await _displayDatabaseService.ResetAsync();
        StatusMessage = success
            ? $"Windows display memory cleared. Backup saved to {message}. Restart to finish."
            : message;
        return success;
    }

    public async Task ApplyPresetByIdAsync(Guid id)
    {
        var vm = Presets.FirstOrDefault(p => p.Id == id);
        if (vm is not null)
            await ApplyPresetAsync(vm);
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
        vm.CommitChanges();
        Save();
        RehookHotkeys();
        PresetsChanged?.Invoke();
    }

    partial void OnLaunchOnStartupChanged(bool value)
    {
        if (value) _startupService.Enable();
        else       _startupService.Disable();
    }

    partial void OnAutoRestoreEnabledChanged(bool value)
    {
        _displayWatchService.Enabled = value;
        Save();
    }

    /// <summary>Records the most recently applied preset and points the watcher at it.</summary>
    private void SetCurrentPreset(PresetViewModel vm)
    {
        _lastAppliedPresetId = vm.Id;
        _displayWatchService.TargetPreset = vm.GetModel();
        Save();
    }

    public void RehookHotkeys()
    {
        var warnings = _hotkeyService.RegisterPresetHotkeys(Presets.Select(p => p.GetModel()));
        if (warnings.Count > 0)
            StatusMessage = warnings[0];
    }

    private PresetViewModel WirePreset(PresetViewModel vm)
    {
        vm.RequestSave = () => SavePreset(vm);
        return vm;
    }

    partial void OnSelectedPresetChanged(PresetViewModel? value)
    {
        // Show the devices connected now, not the ones from when the app started.
        value?.RefreshAudioDevices();
    }

    private void Save()
    {
        var settings = new AppSettings
        {
            LaunchOnStartup = LaunchOnStartup,
            AutoRestoreEnabled = AutoRestoreEnabled,
            LastAppliedPresetId = _lastAppliedPresetId,
            Presets = [..Presets.Select(p => p.GetModel())]
        };

        // A failed save (file briefly locked by antivirus or sync) must not abort an apply or startup.
        try
        {
            _settingsService.Save(settings);
        }
        catch (Exception ex)
        {
            Diagnostics.Event($"Settings save failed: {ex.Message}");
            StatusMessage = $"Couldn't save settings: {ex.Message}";
        }
    }
}
