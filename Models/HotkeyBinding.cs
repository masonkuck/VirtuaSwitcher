using System.Windows.Input;

namespace VirtuaSwitcher.Models;

public class HotkeyBinding
{
    public ModifierKeys Modifiers { get; set; }
    public Key Key { get; set; }

    public int VirtualKey => KeyInterop.VirtualKeyFromKey(Key);

    public uint NativeModifiers
    {
        get
        {
            uint mods = Native.HotkeyNative.MOD_NOREPEAT;
            if (Modifiers.HasFlag(ModifierKeys.Alt))     mods |= Native.HotkeyNative.MOD_ALT;
            if (Modifiers.HasFlag(ModifierKeys.Control)) mods |= Native.HotkeyNative.MOD_CONTROL;
            if (Modifiers.HasFlag(ModifierKeys.Shift))   mods |= Native.HotkeyNative.MOD_SHIFT;
            if (Modifiers.HasFlag(ModifierKeys.Windows)) mods |= Native.HotkeyNative.MOD_WIN;
            return mods;
        }
    }

    /// <summary>The keys as shown to the user, e.g. ["Ctrl", "Alt", "1"].</summary>
    public IReadOnlyList<string> DisplayParts
    {
        get
        {
            var parts = new List<string>();
            if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(ModifierKeys.Alt))     parts.Add("Alt");
            if (Modifiers.HasFlag(ModifierKeys.Shift))   parts.Add("Shift");
            if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(KeyName(Key));
            return parts;
        }
    }

    public override string ToString() => string.Join("+", DisplayParts);

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9           => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => $"Num {key - Key.NumPad0}",
        Key.OemPlus         => "=",
        Key.OemMinus        => "-",
        Key.OemComma        => ",",
        Key.OemPeriod       => ".",
        Key.OemQuestion     => "/",
        Key.OemSemicolon    => ";",
        Key.OemQuotes       => "'",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets=> "]",
        Key.OemPipe         => "\\",
        Key.OemTilde        => "`",
        Key.Multiply        => "Num *",
        Key.Add             => "Num +",
        Key.Subtract        => "Num -",
        Key.Divide          => "Num /",
        Key.Decimal         => "Num .",
        Key.Return          => "Enter",
        Key.Back            => "Backspace",
        Key.Prior           => "Page Up",
        Key.Next            => "Page Down",
        Key.Capital         => "Caps Lock",
        _                   => key.ToString()
    };
}
