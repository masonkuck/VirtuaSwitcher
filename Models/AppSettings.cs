using System.Text.Json.Serialization;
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

    // Added in 2.0. Older settings files don't have these and load with the defaults below.

    /// <summary>System follows the Windows app theme.</summary>
    // On the property, not the enum: converters in the serializer options win over a type-level attribute.
    [JsonConverter(typeof(AppThemeJsonConverter))]
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>
    /// Show a tray notification after a preset is applied from the tray, a hotkey or auto-restore.
    /// Errors are always shown.
    /// </summary>
    public bool NotifyOnApply { get; set; } = true;
}
