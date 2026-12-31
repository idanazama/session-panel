using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SessionPanel;

static class Program
{
    /// <summary>Where the settings are kept: beside the program. The folder of a Store app is read-only, so there it is the app's data folder.</summary>
    public static readonly string Folder =
#if STORE
        Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SessionPanel")).FullName;
#else
        AppContext.BaseDirectory;
#endif

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest.Run();

        // A second start only brings the running panel forward.
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SessionPanel.Show");
        using var single = new Mutex(true, @"Local\SessionPanel", out bool first);
        if (!first) { show.Set(); return 0; }

        // A small, still window has no use for the graphics card, and its driver would take tens of MB.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Log(e.Exception); e.Handled = true; };

        var panel = new PanelWindow(PanelState.Load());
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => panel.Dispatcher.BeginInvoke(() => panel.Open(byKeyboard: true)), null, -1, false);
        panel.Show();
        return app.Run();
    }

    public static void Log(Exception e)
    {
        try { File.WriteAllText(Path.Combine(Folder, "error.log"), $"{DateTime.Now:s} {e}"); }
        catch (IOException) { }
    }
}
