#if DEMO
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace SessionPanel;

/// <summary>Example sessions and pictures of the window, for the README and to see it from a computer without a screen.</summary>
public partial class PanelWindow
{
    public async Task TakePictures(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var now = DateTimeOffset.Now;
            long Before(double minutes) => now.AddMinutes(-minutes).ToUnixTimeMilliseconds();
            Session N(string title, double minutes, double seen, string? question = null, bool busy = false)
            {
                var id = "local_" + title;
                if (busy) live[id] = new("busy", Before(minutes), null);
                return new(id, title, question, Before(minutes), Before(seen), Before(minutes), false, false, false);
            }
            const double Day = 60 * 24;
            sessions = [
                N("Release notes", 12, 3), N("Fix login timeout", 4, 1, "Retry two times or three times?"), N("Speed up the search", 35, 30, "Add an index to the Orders table? It makes reading fast and writing a little slower."),
                N("Remove old feature flags", 2.2 * Day, Day, "Can I delete these four flags?"), N("Rename the API fields", 3.2 * Day, Day, "Keep the old names too?"), N("Move the settings page", 4.2 * Day, Day, "Which menu?"),
                N("Add dark mode", 2, 2, null, true), N("Write unit tests", 6, 6, null, true), N("Explain this error", 20, 1), N("Weekly report", 65, 90)];
            state.Pins.Add("local_Release notes");
            state.Stars.Add("local_Fix login timeout");
            history.See("local_Speed up the search", now); history.See("local_Fix login timeout", now);

            async Task Picture(string name)
            {
                Draw(); UpdateLayout(); await Task.Delay(350);
                var size = Root.Bounds.Size;
                using var picture = new RenderTargetBitmap(PixelSize.FromSize(size, 2), new Vector(192, 192));
                picture.Render(Root);
#pragma warning disable CS0618
                picture.Save(Path.Combine(folder, name + ".png"));
            }
            await Picture("1-sessions");
            state.Stars.Add("local_Speed up the search"); Draw(); UpdateLayout();
            var row = Sections.GetVisualDescendants().OfType<Grid>().First(g => g.Classes.Contains("row") && RowOf(g)?.Title == "Speed up the search");
            ((IPseudoClasses)row.Classes).Set(":pointerover", true); await Picture("2-hover"); ((IPseudoClasses)row.Classes).Set(":pointerover", false); state.Stars.Remove("local_Speed up the search");
            AskCleanup(Kind.Ask); await Picture("3-cleanup"); EndCleanup();
            ShowSettings(true); await Picture("4-settings-top"); SettingsPage.ScrollToEnd(); await Picture("5-settings-end"); ShowSettings(false);
            state.Theme = Look.Light; Apply(); await Picture("6-light"); state.Theme = Look.Dark; Apply();
            SetCollapsed(true); await Picture("7-folded");
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); }
        Environment.Exit(0);
    }
}
#endif
