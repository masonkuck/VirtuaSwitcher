using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtuaSwitcher.Models;
using VirtuaSwitcher.Services;

namespace VirtuaSwitcher.ViewModels;

public record AudioDeviceOption(string Id, string Name, bool Connected = true)
{
    /// <summary>The first entry in the list: the preset leaves the audio device alone.</summary>
    public static readonly AudioDeviceOption NoChange = new(string.Empty, "No change");

    public bool IsNoChange => Id.Length == 0;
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
    [NotifyPropertyChangedFor(nameof(HotkeyKeys), nameof(ShortcutText), nameof(HasHotkey))]
    private HotkeyBinding? _hotkey;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayCountText), nameof(Subtitle))]
    private IReadOnlyList<MonitorInfo> _monitors;

    [ObservableProperty]
    private bool _hasTopology;

    [ObservableProperty]
    private ObservableCollection<AudioDeviceOption> _audioDevices = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AudioMissing))]
    private AudioDeviceOption? _selectedAudioDevice;

    /// <summary>The last-applied preset: auto-restore's target, ticked in the tray menu.</summary>
    [ObservableProperty]
    private bool _isActive;

    /// <summary>
    /// Called by MainViewModel so the preset can trigger a save after capture or an audio change.
    /// </summary>
    public Action? RequestSave { get; set; }

    public PresetViewModel(DisplayPreset preset, DisplayService displayService, AudioService audioService)
    {
        _preset = preset;
        _displayService = displayService;
        _audioService = audioService;
        _name = preset.Name;
        _hotkey = preset.Hotkey;
        _hasTopology = preset.HasTopology;
        _monitors = DisplayService.DescribeLayout(preset);

        RefreshAudioDevices();
    }

    // -------------------------------------------------------------------------
    // Text for the list row and detail pane
    // -------------------------------------------------------------------------

    public IReadOnlyList<string> HotkeyKeys => Hotkey?.DisplayParts ?? [];
    public bool HasHotkey => Hotkey is not null;
    public string ShortcutText => Hotkey?.ToString() ?? "No shortcut";

    public string DisplayCountText => HasTopology
        ? $"{Monitors.Count} display{(Monitors.Count == 1 ? "" : "s")}"
        : "No layout captured";

    /// <summary>e.g. "2 displays · Realtek HD Audio 2nd output".</summary>
    public string Subtitle
    {
        get
        {
            // "Speakers (Realtek(R) Audio)" → "Speakers": the endpoint name people pick in Windows.
            string audio = _preset.AudioDeviceName is { Length: > 0 } name
                ? name.Split(" (")[0]
                : "Audio unchanged";
            return $"{DisplayCountText} · {audio}";
        }
    }

    /// <summary>The saved audio device isn't connected right now.</summary>
    public bool AudioMissing => SelectedAudioDevice is { Connected: false };

    // -------------------------------------------------------------------------
    // Audio
    // -------------------------------------------------------------------------

    // True while the list is being rebuilt: the ComboBox briefly clears its selection when its
    // items are replaced, and that must not be saved as the user choosing "no device".
    private bool _refreshingAudio;

    /// <summary>
    /// Re-reads the connected playback devices. Called on construction, when the preset is selected,
    /// whenever the dropdown opens and from the refresh button, so a device plugged in after startup
    /// (e.g. a TV) shows up.
    /// </summary>
    [RelayCommand]
    public void RefreshAudioDevices()
    {
        var options = new List<AudioDeviceOption> { AudioDeviceOption.NoChange };
        options.AddRange(_audioService.GetPlaybackDevices().Select(d => new AudioDeviceOption(d.Id, d.Name)));

        // Keep the saved device even when it isn't connected right now, so the preset keeps it
        // instead of silently losing it (previously the selection became null and was saved).
        AudioDeviceOption selected = AudioDeviceOption.NoChange;
        if (_preset.AudioDeviceId is { } savedId)
        {
            selected = options.FirstOrDefault(o => o.Id == savedId)
                       ?? new AudioDeviceOption(savedId, _preset.AudioDeviceName ?? "Saved device", Connected: false);
            if (!options.Contains(selected))
                options.Add(selected);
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

        // The ComboBox pushes stray values when its items change under it (e.g. switching presets
        // in the detail pane): null, or the "No change" entry every preset's list shares. Neither
        // may erase the saved device, so both are ignored here. Choosing "No change" on purpose is
        // seen by the view, which calls ClearAudioDevice.
        if (value is null || value.IsNoChange) return;
        if (value.Id == _preset.AudioDeviceId) return;

        _preset.AudioDeviceId   = value.Id;
        _preset.AudioDeviceName = value.Name;
        OnPropertyChanged(nameof(Subtitle));
        RequestSave?.Invoke();
    }

    /// <summary>True when the preset switches the audio device.</summary>
    public bool HasAudioDevice => _preset.AudioDeviceId is not null;

    /// <summary>Removes the preset's audio device ("No change" in the dropdown).</summary>
    public void ClearAudioDevice()
    {
        _preset.AudioDeviceId   = null;
        _preset.AudioDeviceName = null;

        if (SelectedAudioDevice?.IsNoChange != true)
        {
            _refreshingAudio = true;
            try { SelectedAudioDevice = AudioDeviceOption.NoChange; }
            finally { _refreshingAudio = false; }
        }

        OnPropertyChanged(nameof(Subtitle));
        RequestSave?.Invoke();
    }

    // -------------------------------------------------------------------------
    // Display layout
    // -------------------------------------------------------------------------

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

        HasTopology = _preset.HasTopology;
        Monitors = DisplayService.DescribeLayout(_preset);

        CommitChanges();
        RequestSave?.Invoke();
    }

    partial void OnHasTopologyChanged(bool value)
    {
        OnPropertyChanged(nameof(DisplayCountText));
        OnPropertyChanged(nameof(Subtitle));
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
