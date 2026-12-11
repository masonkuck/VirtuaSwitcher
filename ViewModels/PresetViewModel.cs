using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtuaSwitcher.Models;
using VirtuaSwitcher.Services;

namespace VirtuaSwitcher.ViewModels;

public record AudioDeviceOption(string Id, string Name, bool Connected = true)
{
    public string DisplayName => Connected ? Name : $"{Name} (not connected)";
    public override string ToString() => DisplayName;
}

public partial class PresetViewModel : ObservableObject
{
    private readonly DisplayPreset _preset;
    private readonly DisplayService _displayService;
    private readonly AudioService _audioService;

    public Guid Id => _preset.Id;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private HotkeyBinding? _hotkey;

    [ObservableProperty]
    private List<string> _displaySummaries;

    [ObservableProperty]
    private bool _hasTopology;

    [ObservableProperty]
    private ObservableCollection<AudioDeviceOption> _audioDevices = [];

    [ObservableProperty]
    private AudioDeviceOption? _selectedAudioDevice;

    /// <summary>
    /// Called by MainViewModel so the preset can trigger a save after capture or hotkey change.
    /// </summary>
    public Action? RequestSave { get; set; }

    public PresetViewModel(DisplayPreset preset, DisplayService displayService, AudioService audioService)
    {
        _preset = preset;
        _displayService = displayService;
        _audioService = audioService;
        _name = preset.Name;
        _hotkey = preset.Hotkey;
        _displaySummaries = [..preset.DisplaySummaries];
        _hasTopology = preset.HasTopology;

        RefreshAudioDevices();
    }

    // True while the list is being rebuilt: the ComboBox briefly clears its selection when its
    // items are replaced, and that must not be saved as the user choosing "no device".
    private bool _refreshingAudio;

    /// <summary>
    /// Re-reads the connected playback devices. Called on construction and whenever the dropdown
    /// opens, so a device plugged in after startup (e.g. a TV) shows up.
    /// </summary>
    public void RefreshAudioDevices()
    {
        var options = _audioService.GetPlaybackDevices()
            .Select(d => new AudioDeviceOption(d.Id, d.Name))
            .ToList();

        // Keep the saved device even when it isn't connected right now, so the preset keeps it
        // instead of silently losing it (previously the selection became null and was saved).
        AudioDeviceOption? selected = null;
        if (_preset.AudioDeviceId is { } savedId)
        {
            selected = options.FirstOrDefault(o => o.Id == savedId);
            if (selected is null)
            {
                selected = new AudioDeviceOption(savedId, _preset.AudioDeviceName ?? "Saved device", Connected: false);
                options.Add(selected);
            }
        }

        _refreshingAudio = true;
        try
        {
            AudioDevices = new ObservableCollection<AudioDeviceOption>(options);
            SelectedAudioDevice = selected;
        }
        finally
        {
            _refreshingAudio = false;
        }
    }

    partial void OnSelectedAudioDeviceChanged(AudioDeviceOption? value)
    {
        if (_refreshingAudio) return;

        // The ComboBox pushes null when its items change under it (e.g. switching presets in the
        // detail pane), which must not erase the saved device. Clearing goes through ClearAudioDevice.
        if (value is null) return;
        if (value.Id == _preset.AudioDeviceId) return;

        _preset.AudioDeviceId   = value.Id;
        _preset.AudioDeviceName = value?.Name;
        RequestSave?.Invoke();
    }

    /// <summary>Removes the preset's audio device (the Clear button).</summary>
    public void ClearAudioDevice()
    {
        _preset.AudioDeviceId   = null;
        _preset.AudioDeviceName = null;
        RefreshAudioDevices();
        RequestSave?.Invoke();
    }

    /// <summary>
    /// Captures the current display configuration into this preset and auto-saves.
    /// </summary>
    [RelayCommand]
    public void CaptureConfig()
    {
        var (blob, pathCount, modeCount) = _displayService.CaptureCurrentConfig();
        _preset.TopologyBlob = blob;
        _preset.PathCount = pathCount;
        _preset.ModeCount = modeCount;
        _preset.DisplaySummaries = _displayService.GetDisplaySummaries();

        DisplaySummaries = [.._preset.DisplaySummaries];
        HasTopology = _preset.HasTopology;

        CommitChanges();
        RequestSave?.Invoke();
    }

    /// <summary>
    /// Syncs editable fields back to the underlying model.
    /// </summary>
    public void CommitChanges()
    {
        _preset.Name = Name;
        _preset.Hotkey = Hotkey;
    }

    public DisplayPreset GetModel() => _preset;
}
