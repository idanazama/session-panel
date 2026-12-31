using System.Numerics;
using Avalonia.Input;

namespace SessionPanel;

/// <summary>A shortcut that works in every program, kept as text such as "Ctrl+Alt+1", the same text as on Windows.</summary>
public static class Shortcut
{
    static readonly (KeyModifiers Key, string Name, string Sign)[] Modifiers =
        [(KeyModifiers.Control, "Ctrl", "⌃"), (KeyModifiers.Alt, "Alt", "⌥"), (KeyModifiers.Shift, "Shift", "⇧"), (KeyModifiers.Meta, "Cmd", "⌘")];

    /// <summary>Null when the keys cannot be used. Two of Control, Option, Shift and Command are needed, because the shortcut is taken from every other program.</summary>
    public static string? From(KeyModifiers with, Key key) =>
        BitOperations.PopCount((uint)with) < 2 || Name(key) is not { } name ? null
            : string.Concat(Modifiers.Where(m => with.HasFlag(m.Key)).Select(m => m.Name + "+")) + name;

    public static KeyGesture? Parse(string? text)
    {
        if (text?.Split('+') is not [.. var with, var last]) return null;
        KeyModifiers all = 0;
        foreach (var name in with)
        {
            var found = Modifiers.FirstOrDefault(m => m.Name == name);
            if (found.Name is null) return null;
            all |= found.Key;
        }
        Key? key = Keys.Where(k => k.Value.Name == last).Select(k => (Key?)k.Key).FirstOrDefault();
        return key is { } k && From(all, k) is not null ? new(k, all) : null;
    }

    public static bool IsModifier(Key key) => key is >= Key.LeftShift and <= Key.RightAlt or Key.LWin or Key.RWin;

    /// <summary>The way a Mac shows it: ⌃⌥1.</summary>
    public static string Show(string text) =>
        Parse(text) is { } g ? string.Concat(Modifiers.Where(m => g.KeyModifiers.HasFlag(m.Key)).Select(m => m.Sign)) + Name(g.Key) : text;

    static string? Name(Key key) => Keys.TryGetValue(key, out var k) ? k.Name : null;

    /// <summary>The number macOS has for this key: its place on the keyboard.</summary>
    public static uint? Code(Key key) => Keys.TryGetValue(key, out var k) ? k.Code : null;

    static readonly Dictionary<Key, (string Name, uint Code)> Keys = new()
    {
        [Key.Space] = ("Space", 0x31), [Key.OemMinus] = ("-", 0x1B), [Key.OemPlus] = ("=", 0x18), [Key.OemComma] = (",", 0x2B), [Key.OemPeriod] = (".", 0x2F), [Key.OemQuestion] = ("/", 0x2C),
        [Key.OemSemicolon] = (";", 0x29), [Key.OemQuotes] = ("'", 0x27), [Key.OemOpenBrackets] = ("[", 0x21), [Key.OemCloseBrackets] = ("]", 0x1E), [Key.OemPipe] = ("\\", 0x2A), [Key.OemTilde] = ("`", 0x32),
    };

    static Shortcut()
    {
        byte[] letters = [0x00, 0x0B, 0x08, 0x02, 0x0E, 0x03, 0x05, 0x04, 0x22, 0x26, 0x28, 0x25, 0x2E, 0x2D, 0x1F, 0x23, 0x0C, 0x0F, 0x01, 0x11, 0x20, 0x09, 0x0D, 0x07, 0x10, 0x06];
        byte[] digits = [0x1D, 0x12, 0x13, 0x14, 0x15, 0x17, 0x16, 0x1A, 0x1C, 0x19];
        byte[] functions = [0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D, 0x67, 0x6F];
        for (int i = 0; i < letters.Length; i++) Keys[Key.A + i] = ((Key.A + i).ToString(), letters[i]);
        for (int i = 0; i < digits.Length; i++) Keys[Key.D0 + i] = ($"{i}", digits[i]);
        for (int i = 0; i < functions.Length; i++) Keys[Key.F1 + i] = ((Key.F1 + i).ToString(), functions[i]);
    }
}
