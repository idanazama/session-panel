using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Platform;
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
        if (args.Contains("--selftest")) return SelfTest.Run();
        if (args.Contains("--check")) return Check();
        if (args is ["--login", var on]) { Mac.OpensAtLogin = on == "on"; return Mac.OpensAtLogin == (on == "on") ? 0 : 1; }
#if !DEMO
        // macOS opens an app once. This is for a start in another way, such as from a terminal.
        using var single = new Mutex(true, "SessionPanel", out bool first);
        if (!first) { Console.WriteLine("Session Panel is already open."); return 0; }
#endif
        var app = AppBuilder.Configure<PanelApp>().UsePlatformDetect().With(new MacOSPlatformOptions { ShowInDock = false });
        // The font of macOS itself. Without its name the text is in Helvetica, or missing: github.com/AvaloniaUI/Avalonia/issues/23023
        if (OperatingSystem.IsMacOS()) app.With(new FontManagerOptions { DefaultFamilyName = ".AppleSystemUIFont" });
#if DEMO
        else app.WithInterFont(); // the one that looks most like it
#endif
        return app.StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>What works on this computer, in numbers only: no names and no questions of sessions, so that it can be sent to someone else.</summary>
    static int Check()
    {
        var store = new SessionStore();
        var (sessions, live) = store.Read(new HashSet<string>());
        var state = PanelState.Load();
        state.Follow(sessions, live, DateTimeOffset.Now);
        var rows = state.Rows(sessions, live, DateTimeOffset.Now);
        Console.WriteLine($"""
            Session Panel {typeof(Program).Assembly.GetName().Version!.ToString(3)}
            System: {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}
            Claude's session folder: {(store.Found ? "found" : "NOT FOUND")}
            Sessions read: {sessions.Count}, without a title: {sessions.Count(s => s.Title == "Untitled session")}, ever looked at: {sessions.Count(s => s.Focused > 0)}
            Live status: {live.Count} ({string.Join(", ", live.Values.GroupBy(l => l.Status).Select(g => $"{g.Key} {g.Count()}"))}), with a message of the user: {live.Values.Count(l => l.PromptedAt > 0)}, process known as Claude: {live.Values.Count(l => SessionStore.IsClaude(l.Pid))}
            On the panel: waiting {rows.Count(r => r.Kind == Kind.Ask)}, working {rows.Count(r => r.Kind == Kind.Run)}, finished {rows.Count(r => r.Kind == Kind.Done)}
            Shortcut {Shortcut.Show(state.OpenKeys)}: {Free(1, state.OpenKeys)}
            Shortcut {Shortcut.Show(state.AddKeys)}: {Free(2, state.AddKeys)}
            Notifications: {Mac.NotificationState()}
            Opens at login: {(Mac.OpensAtLogin ? "yes" : "no")}
            Less motion: {(Mac.Motion ? "no" : "yes")}
            Errors saved: {(File.Exists(Path.Combine(Folder, "error.log")) ? File.ReadLines(Path.Combine(Folder, "error.log")).First() : "none")}
            """);
        return store.Found && sessions.Count > 0 ? 0 : 1;

        // The open panel holds its own shortcuts, and macOS lets a second program ask for the same ones.
        static string Free(int id, string keys)
        {
            bool free = Mac.SetHotKey(id, Shortcut.Parse(keys));
            Mac.SetHotKey(id, null);
            return free ? "can be used" : "TAKEN by another app";
        }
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
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) => { Program.Log(e.Exception); e.Handled = true; };
            var window = new PanelWindow(PanelState.Load());
            SetUpMenuBar(window);
            // A click on the app while it runs, in Finder or in Launchpad.
            if (this.TryGetFeature<IActivatableLifetime>() is { } app) app.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) window.Open(byKeyboard: true); };
#endif
            window.Show();
        }
        base.OnFrameworkInitializationCompleted();
    }

    void SetUpMenuBar(PanelWindow window)
    {
        var open = new NativeMenuItem("Open the panel");
        open.Click += (_, _) => window.Open(byKeyboard: true);
        var quit = new NativeMenuItem("Quit Session Panel");
        quit.Click += (_, _) => Environment.Exit(0);
        using var picture = AssetLoader.Open(new Uri("avares://SessionPanel/menubar.png"));
        var icon = new TrayIcon { Icon = new WindowIcon(picture), ToolTipText = "Session Panel", Menu = new NativeMenu { open, new NativeMenuItemSeparator(), quit } };
        MacOSProperties.SetIsTemplateIcon(icon, true); // black or white, as the menu bar needs it
        TrayIcon.SetIcons(this, [icon]);
    }
}
