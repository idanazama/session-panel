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
        Key? key = Keys.Where(k => k.Value == last).Select(k => (Key?)k.Key).FirstOrDefault();
        return key is { } k && From(all, k) is not null ? new(k, all) : null;
    }

    public static bool IsModifier(Key key) => key is >= Key.LeftShift and <= Key.RightAlt or Key.LWin or Key.RWin;

    /// <summary>The way a Mac shows it: ⌃⌥1.</summary>
    public static string Show(string text) =>
        Parse(text) is { } g ? string.Concat(Modifiers.Where(m => g.KeyModifiers.HasFlag(m.Key)).Select(m => m.Sign)) + Name(g.Key) : text;

    static string? Name(Key key) => Keys.GetValueOrDefault(key);

    static readonly Dictionary<Key, string> Keys = new()
    {
        [Key.Space] = "Space", [Key.OemMinus] = "-", [Key.OemPlus] = "=", [Key.OemComma] = ",", [Key.OemPeriod] = ".", [Key.OemQuestion] = "/",
        [Key.OemSemicolon] = ";", [Key.OemQuotes] = "'", [Key.OemOpenBrackets] = "[", [Key.OemCloseBrackets] = "]", [Key.OemPipe] = "\\", [Key.OemTilde] = "`",
    };

    static Shortcut()
    {
        for (var k = Key.A; k <= Key.Z; k++) Keys[k] = k.ToString();
        for (var k = Key.D0; k <= Key.D9; k++) Keys[k] = $"{k - Key.D0}";
        for (var k = Key.F1; k <= Key.F12; k++) Keys[k] = k.ToString();
    }
}
