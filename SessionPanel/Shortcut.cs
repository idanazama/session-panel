using System.Numerics;
using System.Windows.Input;

namespace SessionPanel;

/// <summary>A shortcut that works in every program, kept as text such as "Ctrl+Alt+1".</summary>
public static class Shortcut
{
    static readonly KeyGestureConverter Converter = new();

    /// <summary>
    /// Null when the keys cannot be used. Two of Ctrl, Alt and Shift are needed, because the shortcut is taken from
    /// every other program: with one, a slip such as Ctrl+C would stop copying everywhere. Windows keeps its own key.
    /// </summary>
    public static string? From(ModifierKeys with, Key key) =>
        BitOperations.PopCount((uint)with) < 2 || with.HasFlag(ModifierKeys.Windows) || KeyInterop.VirtualKeyFromKey(key) == 0 || IsModifier(key)
            ? null
            : Converter.ConvertToInvariantString(new KeyGesture(key, with));

    public static KeyGesture? Parse(string? text)
    {
        try { return Converter.ConvertFromInvariantString(text ?? "") is KeyGesture g && From(g.Modifiers, g.Key) is not null ? g : null; }
        catch (Exception e) when (e is NotSupportedException or ArgumentException) { return null; }
    }

    public static bool IsModifier(Key key) => key is >= Key.LeftShift and <= Key.RightAlt or Key.LWin or Key.RWin;

    /// <summary>The text for the user: the sign on the key where Windows has only a number for it.</summary>
    public static string Show(string text)
    {
        int at = text.LastIndexOf('+') + 1;
        return text[..at] + (Parse(text)?.Key switch
        {
            Key.OemTilde => "`", Key.OemMinus => "-", Key.OemPlus => "=", Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]",
            Key.OemPipe => "\\", Key.OemSemicolon => ";", Key.OemQuotes => "'", Key.OemComma => ",", Key.OemPeriod => ".", Key.OemQuestion => "/",
            Key.PageUp => "Page Up", Key.PageDown => "Page Down", Key.Enter => "Enter",
            _ => text[at..],
        });
    }
}
