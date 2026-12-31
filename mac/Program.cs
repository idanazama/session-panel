using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Simple;

namespace SessionPanel;

static class Program
{
    /// <summary>Where the settings are kept: ~/Library/Application Support/SessionPanel.</summary>
    public static readonly string Folder =
        Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SessionPanel")).FullName;

    [STAThread]
    static int Main(string[] args)
    {
#if !DEMO
        // A second start only leaves the running panel as it is: macOS itself brings an open app forward.
        using var single = new Mutex(true, "SessionPanel", out bool first);
        if (!first) return 0;
#endif
        return AppBuilder.Configure<PanelApp>().UsePlatformDetect()
#if DEMO
            .WithInterFont()
#endif
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public static void Log(Exception e)
    {
        try { File.WriteAllText(Path.Combine(Folder, "error.log"), $"{DateTime.Now:s} {e}"); }
        catch (IOException) { }
    }
}

sealed class PanelApp : Application
{
    public override void Initialize()
    {
        Name = "Session Panel";
        Styles.Add(new SimpleTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
        {
#if DEMO
            var window = new PanelWindow(new() { X = 100, Y = 100, Width = 372, Theme = Look.Dark });
            window.Opened += async (_, _) => await window.TakePictures(life.Args is [var folder, ..] ? folder : ".");
#else
            var window = new PanelWindow(PanelState.Load());
#endif
            window.Show();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
