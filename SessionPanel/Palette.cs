#if MAC
using Avalonia.Media;
#else
using System.Windows.Media;
#endif

namespace SessionPanel;

/// <summary>A color of the panel: a hue that tints the surfaces and one for the accent. Every shade follows from them.</summary>
public sealed record Palette(string Name, double Hue, double Tint, double AccentHue, double AccentTint)
{
    public static readonly Palette[] All =
    [
        new("Clay", 48, 3, 17, 66),
        new("Ocean", 212, 30, 205, 75),
        new("Forest", 155, 20, 150, 48),
        new("Plum", 278, 20, 280, 60),
        new("Rose", 345, 17, 345, 65),
        new("Graphite", 0, 0, 0, 0),
    ];

    public static Palette Named(string? name) => All.FirstOrDefault(p => p.Name == name) ?? All[0];

    public Dictionary<string, Color> Colors(bool light) => light
        ? new()
        {
            ["Bg"] = Hsl(Hue, Tint * 1.6, 97), ["Hover"] = Hsl(Hue, Tint * 1.3, 92), ["Press"] = Hsl(Hue, Tint * 1.2, 86), ["Line"] = Hsl(Hue, Tint * 1.2, 86),
            ["Text"] = Hsl(Hue, Tint, 12), ["Sub"] = Hsl(Hue, Tint * 0.8, 36), ["Quiet"] = Hsl(Hue, Tint * 0.6, 60),
            ["Accent"] = Hsl(AccentHue, AccentTint, 32),
            // What a dot means does not change with the color of the panel.
            ["Ask"] = Color.FromRgb(0xC6, 0x61, 0x3F), ["Run"] = Color.FromRgb(0x24, 0x66, 0xAE),
        }
        : new()
        {
            ["Bg"] = Hsl(Hue, Tint, 14.5), ["Hover"] = Hsl(Hue, Tint, 19), ["Press"] = Hsl(Hue, Tint, 26), ["Line"] = Hsl(Hue, Tint, 24),
            ["Text"] = Hsl(Hue, Math.Min(Tint, 20), 97), ["Sub"] = Hsl(Hue, Tint * 0.6, 69), ["Quiet"] = Hsl(Hue, Tint * 0.6, 44),
            ["Accent"] = Hsl(AccentHue, AccentTint, 68),
            ["Ask"] = Color.FromRgb(0xE0, 0x86, 0x63), ["Run"] = Color.FromRgb(0x6A, 0xA8, 0xEA),
        };

    static Color Hsl(double hue, double saturation, double lightness)
    {
        double l = lightness / 100, a = saturation / 100 * Math.Min(l, 1 - l);
        byte Channel(double n)
        {
            double k = (n + hue / 30) % 12;
            return (byte)Math.Round(255 * (l - a * Math.Clamp(Math.Min(k - 3, 9 - k), -1, 1)));
        }
        return Color.FromRgb(Channel(0), Channel(8), Channel(4));
    }

    /// <summary>The WCAG contrast of two colors, from 1 to 21. Text needs 4.5.</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Part(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B) + 0.05;
        }
        double x = Light(a), y = Light(b);
        return Math.Max(x, y) / Math.Min(x, y);
    }
}
