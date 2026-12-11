using System.Text.Json;
using System.Text.Json.Serialization;

namespace VirtuaSwitcher.Models;

/// <summary>Window and tray colours. System follows the Windows app light/dark setting.</summary>
public enum AppTheme
{
    System,
    Light,
    Dark
}

/// <summary>
/// Reads the theme leniently: a value this version doesn't know (say, from a newer build) falls
/// back to System instead of making the whole settings file unreadable and the presets vanish.
/// </summary>
public sealed class AppThemeJsonConverter : JsonConverter<AppTheme>
{
    public override AppTheme Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.String when Enum.TryParse<AppTheme>(reader.GetString(), ignoreCase: true, out var t)
                                      && Enum.IsDefined(t) => t,
            JsonTokenType.Number when reader.TryGetInt32(out int n) && Enum.IsDefined((AppTheme)n) => (AppTheme)n,
            _ => AppTheme.System
        };

    public override void Write(Utf8JsonWriter writer, AppTheme value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
