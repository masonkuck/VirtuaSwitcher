namespace VirtuaSwitcher.Models;

public class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public bool LaunchOnStartup { get; set; }
    public List<DisplayPreset> Presets { get; set; } = [];

    /// <summary>
    /// When true, the current preset is re-applied automatically after Windows changes the
    /// display topology (e.g. a TV dropping its HDMI handshake when a fullscreen game exits).
    /// </summary>
    public bool AutoRestoreEnabled { get; set; }

    /// <summary>
    /// Id of the most recently applied preset — the "current" config that auto-restore re-applies.
    /// Null until a preset has been applied.
    /// </summary>
    public Guid? LastAppliedPresetId { get; set; }
}
