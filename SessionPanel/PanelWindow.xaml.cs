using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
#if STORE
using Windows.ApplicationModel;
using Windows.UI.Notifications;
#endif

namespace SessionPanel;

public sealed record RowView(
    string Id, Kind Kind, string Title, string? Question, string Time, bool Pinned, bool Starred, bool Strong, bool Here)
{
    public FlowDirection TitleFlow => Flow(Title);
    public TextAlignment TitleAlign => Align(Title);
    public FlowDirection QuestionFlow => Flow(Question);
    public TextAlignment QuestionAlign => Align(Question);
    /// <summary>With animations off in Windows no dot blinks, so a word says it where no "Working" title is above the row.</summary>
    public bool Working => Pinned && Kind == Kind.Run && !SystemParameters.ClientAreaAnimation;
    public string When => Working ? $"Working · {Time}" : Time;
    public string Tip => Question is null ? Title : $"{Title}\n{Question}";
    public string Spoken => $"{Title}, {(Question is null ? "" : Question + ", ")}{(Kind == Kind.Run ? "working, " : "")}{Time}{(Starred ? ", starred" : "")}{(Here ? ", open in Claude" : "")}";

    // Any Hebrew or Arabic letter makes the line right to left; a purely English one is cut at its end and not at its start.
    static bool Rtl(string? s) => s?.Any(c => c is >= '\u0590' and <= '\u08FF') ?? true;
    static FlowDirection Flow(string? s) => Rtl(s) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    static TextAlignment Align(string? s) => Rtl(s) ? TextAlignment.Right : TextAlignment.Left; // the left side of the row either way
}

/// <summary>Kind is null for the pinned section. Open is null for a section that cannot be folded.</summary>
public sealed record SectionView(Kind? Kind, string Title, IReadOnlyList<RowView> Rows, string? More, bool? Open, bool CanClean);

public partial class PanelWindow : Window
{
    const int ShortList = 3;
    const double DefaultWidth = 320, MinWide = 240, MaxWide = 800, MinTall = 160;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "SessionPanel";
    static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    readonly PanelState state;
    readonly SessionStore store = new();
    readonly History history = new();
    readonly Dictionary<string, long> told = [];
    readonly HashSet<Kind> expanded = [];
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    // Two changes of one number, because a WPF animation takes 4-10% of a core, even while nothing of it is seen.
    readonly DispatcherTimer blinkTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    static readonly DependencyProperty WorkingDotProperty = DependencyProperty.Register(nameof(WorkingDot), typeof(double), typeof(PanelWindow), new(1.0));
    public double WorkingDot { get => (double)GetValue(WorkingDotProperty); set => SetValue(WorkingDotProperty, value); }
    readonly Forms.NotifyIcon tray = new();

    List<Session> sessions = [];
    Dictionary<string, Live> live = [];
    List<Row> rows = [];
    string drawn = "", pill = "";
    int asking = -1;
    Action? undo;
#if STORE
    readonly HashSet<string> alerted = []; // the sessions with a notification in the notification center
#else
    string? alerted;      // the session a click on the notification opens; null opens the panel
#endif
    bool byKeyboard;      // opened with the shortcut: folds back after a choice made with the keyboard
    bool placed;
    (Kind Kind, List<Row> Old, List<Row> All)? cleaning; // what the open cleanup question is about
    (System.Drawing.Point Mouse, double Width, double Height)? resizing;
    bool keepRight;
    int? foldedTop;      // where the folded label was before it opened, to fold back to the same spot

    public PanelWindow(PanelState state)
    {
        this.state = state;
        InitializeComponent();
        SetUpSettings();
        SystemEvents.UserPreferenceChanged += OnPreference;
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(KeepOnScreen);
        Closing += (_, e) => { e.Cancel = true; EndCleanup(); Hide(); }; // the X and Alt+F4; it stays ready for the shortcut
        toastTimer.Tick += (_, _) => EndToast();
        blinkTimer.Tick += (_, _) => WorkingDot = WorkingDot < 1 ? 1 : 0.25;
        IsVisibleChanged += (_, _) => Blink();
        SetSize(state.Width ?? DefaultWidth, state.Height ?? double.NaN);
        SetCollapsed(state.Collapsed);
        SetUpTray();
        Loaded += async (_, _) =>
        {
            await Dispatcher.Yield(DispatcherPriority.Loaded); // the size is final only after the first layout
            if (state.X is null) MoveTo(WorkArea.Right - (ActualWidth + 24) * Scale, WorkArea.Top + 96 * Scale);
            KeepOnScreen();
            await Watch();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (cleaning is not null) EndCleanup(); else if (InSettings) ShowSettings(false); else SetCollapsed(true);
        };
    }

    // ---- data ----

    async Task Watch()
    {
        try { await Refresh(); }
        catch (Exception e) { Program.Log(e); }
        UpdateLayout();
        KeepOnScreen();
        placed = true; // the saved place is that of the full panel, so filling it for the first time must not move it
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive); // give back what the first, full round needed
        while (true)
        {
            // ponytail: a 2 s poll; only changed files are read, so a round is about 10 ms. A FileSystemWatcher if that ever shows up in CPU.
            await Task.Delay(Every);
            try { await Refresh(); }
            catch (Exception e) { Program.Log(e); }
        }
    }

    async Task Refresh()
    {
        var keep = state.Pins.ToHashSet();
        (sessions, live) = await Task.Run(() => store.Read(keep));
        if (state.Follow(sessions, live, DateTimeOffset.Now)) state.Save();
        // The first time everything Claude remembers is taken in, so that "back" works at once.
        if (history.Here is null)
            foreach (var s in sessions.Where(s => !s.Archived && s.Focused > 0).OrderBy(s => s.Focused)) history.See(s.Id, DateTimeOffset.Now);
        else if (Current() is { } here) history.See(here.Id, DateTimeOffset.Now);
        Draw();
        Alert();
    }

    void Draw()
    {
        var now = DateTimeOffset.Now;
        rows = state.Rows(sessions, live, now);
        var sections = rows.GroupBy(r => r.Pinned ? (Kind?)null : r.Kind).Select(g => Section(g.Key, [.. g], now)).ToList();

        // Drawing again would drop the hover and the keyboard focus, so only a real change is drawn.
        var next = string.Join('\n', sections.Select(s => $"{s.Title}|{s.More}|{s.Open}|{s.CanClean}|{string.Join('\n', s.Rows)}"));
        if (next != drawn || rows.Count == 0)
        {
            drawn = next;
            var focused = (Keyboard.FocusedElement as FrameworkElement)?.DataContext as RowView;
            Sections.ItemsSource = sections;
            if (focused is not null) FocusRow(focused.Id);
        }
        Empty.Text = store.Found ? "No open sessions." : "No Claude sessions found on this computer.";
        Empty.Visibility = rows.Count == 0 && !InSettings ? Visibility.Visible : Visibility.Collapsed;
        DrawArrows();
        DrawPill();
        Blink();
    }

    /// <summary>The dot of a working session blinks, as in Claude, but only while it can be seen.</summary>
    void Blink()
    {
        blinkTimer.IsEnabled = IsVisible && !state.Collapsed && !InSettings && SystemParameters.ClientAreaAnimation && rows.Any(r => r.Kind == Kind.Run);
        if (!blinkTimer.IsEnabled) WorkingDot = 1;
    }

    SectionView Section(Kind? kind, List<Row> all, DateTimeOffset now)
    {
        var name = kind switch
        {
            null => "Pinned",
            Kind.Ask => "Waiting for you",
            Kind.Run => "Working",
            _ => "Finished",
        };
        bool? open = kind == Kind.Done ? !state.DoneFolded : null;
        bool full = kind is not { } k || expanded.Contains(k); // what the user pinned or starred is never cut
        int few = Math.Max(ShortList, all.Count(r => r.Starred)), hidden = all.Count - few;
        return new(kind, $"{name} · {all.Count}",
            [.. all.Take(open == false ? 0 : full ? all.Count : few).Select(r => new RowView(
                r.S.Id, r.Kind, r.S.Title, r.Question, Ago(now - DateTimeOffset.FromUnixTimeMilliseconds(r.At)),
                r.Pinned, r.Starred, r.Kind == Kind.Ask || (r.Kind == Kind.Done && r.Unread), r.S.Id == history.Here))],
            kind is null || open == false || hidden <= 0 ? null : full ? "Show less" : $"Show {hidden} more", open,
            kind is Kind.Ask or Kind.Done && all.Any(r => !r.Starred));
    }

    static string Ago(TimeSpan t) => t.TotalMinutes switch
    {
        < 1 => "now",
        < 60 => $"{(int)t.TotalMinutes}m",
        < 60 * 24 => $"{(int)t.TotalHours}h",
        _ => $"{(int)t.TotalDays}d",
    };

    void DrawPill()
    {
        int ask = rows.Count(r => r.Kind == Kind.Ask), run = rows.Count(r => r.Kind == Kind.Run);
        int starred = rows.Count(r => r.Kind == Kind.Ask && r.Starred);
        var text = ask > 0 ? $"{ask} waiting" + (starred > 0 ? $" · {starred} starred" : "") : run > 0 ? $"{run} working" : "All clear";
        if (!toastTimer.IsEnabled) PillText.Text = text;
        if (text == pill) return;
        pill = text;
        tray.Text = "My sessions: " + text;
        System.Windows.Automation.AutomationProperties.SetName(Pill, text);
        PillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ask > 0 ? "Ask" : run > 0 ? "Run" : "Quiet");

        if (asking >= 0 && ask > asking && SystemParameters.ClientAreaAnimation)
            PillDot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.15, TimeSpan.FromMilliseconds(450))
                { AutoReverse = true, RepeatBehavior = new(4), FillBehavior = FillBehavior.Stop });
        asking = ask;
    }

    // ---- actions ----

    static RowView? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as RowView;

    void OnOpen(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        history.Open(row.Id, DateTimeOffset.Now);
        OpenInClaude($"claude.ai/epitaxy/{row.Id}");
        Draw();
        if (byKeyboard && InputManager.Current.MostRecentInputDevice is KeyboardDevice) SetCollapsed(true);
    }

    bool Exists(string id) => sessions.Any(s => s.Id == id && !s.Archived);

    async void OnGo(object sender, RoutedEventArgs e)
    {
        await Refresh(); // the user may have moved in Claude since the last round
        if (history.Go(sender == PreviousButton ? -1 : 1, Exists, DateTimeOffset.Now) is not { } id) return;
        OpenInClaude($"claude.ai/epitaxy/{id}");
        Draw();
    }

    void DrawArrows()
    {
        Show(PreviousButton, "Back", history.Peek(-1, Exists));
        Show(NextButton, "Forward", history.Peek(1, Exists));

        void Show(Button arrow, string name, string? id)
        {
            arrow.IsEnabled = id is not null;
            arrow.ToolTip = id is null ? null : $"{name} to: {sessions.First(s => s.Id == id).Title}";
            System.Windows.Automation.AutomationProperties.SetName(arrow, (string?)arrow.ToolTip ?? name);
        }
    }

    void OnNew(object sender, RoutedEventArgs e) => OpenInClaude("code/new");

    void OpenInClaude(string page)
    {
        try { Process.Start(new ProcessStartInfo($"claude://{page}") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { ShowToast("Could not open Claude"); }
    }

    // ---- alerts ----

    void Alert()
    {
        var fresh = Board.NewlyWaiting(rows, told, DateTimeOffset.Now);
        fresh.RemoveAll(r => state.Notify == Notify.Off || (state.Notify == Notify.Starred && !r.Starred) || IsWatching(r.S.Id));
        if (placed) ShowAlerts(fresh); // the first round only learns what was already waiting
    }

#if STORE
    // Every session has a notification of its own. It stays in the notification center for as long as the session waits.
    void ShowAlerts(List<Row> fresh)
    {
        bool sound = state.Sound; // once, also when several sessions begin to wait together
        foreach (var row in fresh)
        {
            var toast = new Windows.Data.Xml.Dom.XmlDocument();
            toast.LoadXml($"""<toast activationType="protocol" launch="claude://claude.ai/epitaxy/{row.S.Id}"><visual><binding template="ToastGeneric"><text/><text/></binding></visual><audio {(sound ? "src=\"ms-appx:///Sounds/Waiting.wav\"" : "silent=\"true\"")}/></toast>""");
            sound = false;
            var texts = toast.GetElementsByTagName("text");
            texts[0].InnerText = row.S.Title;
            texts[1].InnerText = row.Question!;
            ToastNotificationManager.CreateToastNotifier().Show(new(toast) { Tag = row.S.Id });
            alerted.Add(row.S.Id);
        }
        foreach (var id in alerted.Except(rows.Where(r => r.Kind == Kind.Ask).Select(r => r.S.Id)).ToList())
        {
            ToastNotificationManager.History.Remove(id);
            alerted.Remove(id);
        }
    }
#else
    void ShowAlerts(List<Row> fresh)
    {
        if (fresh.Count == 0) return;
        alerted = fresh.Count == 1 ? fresh[0].S.Id : null;
        if (fresh.Count == 1) ShowAlert(fresh[0].S.Title, fresh[0].Question!);
        else ShowAlert($"{fresh.Count} sessions are waiting", string.Join('\n', fresh.Select(r => r.S.Title)));
    }

    // Windows takes up to 63 letters for the title and 255 for the text.
    void ShowAlert(string title, string text) =>
        tray.ShowBalloonTip(0, title.Length > 60 ? title[..60] + "…" : title, text.Length > 250 ? text[..250] + "…" : text, Forms.ToolTipIcon.None);
#endif

    /// <summary>Claude is in front and shows this session, so the question is already before the user's eyes.</summary>
    bool IsWatching(string id)
    {
        if (Current()?.Id != id) return false;
        GetWindowThreadProcessId(GetForegroundWindow(), out int pid);
        return SessionStore.IsClaude(pid);
    }

    void OnRowKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || RowOf(sender) is not { } row) return;
        e.Handled = true;
        int i = rows.FindIndex(r => r.S.Id == row.Id);
        Dismiss(row.Id, row.Title);
        if (rows.Count > 0) FocusRow(rows[Math.Clamp(i, 0, rows.Count - 1)].S.Id);
    }

    void OnStar(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        state.ToggleStar(row.Id);
        Draw();
    }

    void OnPin(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var undoIt = state.Remember(row.Id);
        if (row.Pinned) state.Unpin(row.Id); else state.Pin(row.Id);
        Draw();
        if (rows.All(r => r.S.Id != row.Id)) // only the pin kept it here
            ShowToast($"Unpinned: {row.Title}", () => { undoIt(); Draw(); });
    }

    void OnDismiss(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) Dismiss(row.Id, row.Title);
    }

    void Dismiss(string id, string title)
    {
        var undoIt = state.Remember(id);
        state.Dismiss(id);
        Draw();
        ShowToast($"Removed: {title}", () => { undoIt(); Draw(); });
    }

    // ---- cleanup ----

    void OnClean(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SectionView { Kind: { } kind }) return;
        var now = DateTimeOffset.Now;
        cleaning = (kind, Board.ToClean(rows, kind, now.AddDays(-1)), Board.ToClean(rows, kind, DateTimeOffset.MaxValue));
        var (_, old, all) = cleaning.Value;
        var name = kind == Kind.Ask ? "waiting" : "finished";
        bool choice = old.Count > 0 && old.Count < all.Count;
        CleanupTitle.Text = choice ? $"Clean up {name} sessions?" : $"Remove {Count(all.Count, name + " ")}?";
        CleanupOptions.Visibility = choice ? Visibility.Visible : Visibility.Collapsed;
        CleanupOld.Content = kind == Kind.Ask ? "Waiting for more than a day" : "Finished more than a day ago";
        CleanupOld.Tag = $"{old.Count}";
        CleanupAll.Tag = $"{all.Count}";
        (choice ? CleanupOld : CleanupAll).IsChecked = true;
        OnCleanupOption(sender, e);
        Cleanup.Visibility = Visibility.Visible;
        Cleanup.UpdateLayout();
        CleanupGo.Focus();
    }

    static string Count(int n, string name = "") => $"{n} {name}session{(n == 1 ? "" : "s")}";

    void OnCleanupOption(object sender, RoutedEventArgs e)
    {
        if (cleaning is { } c) CleanupGo.Content = $"Remove {(CleanupOld.IsChecked == true ? c.Old : c.All).Count}";
    }

    void OnCleanupGo(object sender, RoutedEventArgs e)
    {
        if (cleaning is not { } c) return;
        var chosen = CleanupOld.IsChecked == true ? c.Old : c.All;
        // Only what was counted: one that asked again or went back to work while the question was open stays.
        var ids = Board.ToClean(rows, c.Kind, DateTimeOffset.MaxValue).Where(r => chosen.Any(x => x.S.Id == r.S.Id && x.At == r.At)).Select(r => r.S.Id).ToList();
        EndCleanup();
        if (ids.Count == 0) return;
        var undoIt = state.Remember(ids);
        state.Dismiss(ids);
        Draw();
        ShowToast($"Removed {Count(ids.Count)}", () => { undoIt(); Draw(); });
    }

    void OnCleanupCancel(object sender, RoutedEventArgs e) => EndCleanup();
    void OnCleanupAway(object sender, MouseButtonEventArgs e) => EndCleanup();

    void EndCleanup()
    {
        if (cleaning is not { } c) return;
        cleaning = null;
        Cleanup.Visibility = Visibility.Collapsed;
        FocusButton("Clean", b => (b.DataContext as SectionView)?.Kind == c.Kind);
    }

    void OnMore(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SectionView { Kind: { } kind }) return;
        if (!expanded.Remove(kind)) expanded.Add(kind);
        Draw();
        FocusButton("More", b => (b.DataContext as SectionView)?.Kind == kind);
    }

    /// <summary>Only "Finished" folds: folding what waits for the user would hide what the panel is for.</summary>
    void OnFold(object sender, RoutedEventArgs e)
    {
        state.DoneFolded = !state.DoneFolded;
        state.Save();
        Draw();
        FocusButton("Head", b => b.IsEnabled);
    }

    /// <summary>The session the user looked at last in Claude.</summary>
    Session? Current() => sessions.Where(s => !s.Archived && s.Focused > 0).MaxBy(s => s.Focused);

    /// <summary>Only adds: a key that also removes takes away sessions by mistake. One that is already here comes to the top of its list.</summary>
    async void AddCurrent()
    {
        await Refresh();
        if (Current() is not { } s) return;
        if (!IsVisible) { SetCollapsed(true); Show(); }
        bool here = rows.Any(r => r.S.Id == s.Id);
        var undoIt = state.Remember(s.Id);
        if (!state.Pins.Contains(s.Id)) state.Add(s.Id);
        Draw();
        if (here) ShowToast($"Already here: {s.Title}"); else ShowToast($"Added: {s.Title}", () => { undoIt(); Draw(); });
    }

    void ShowToast(string text, Action? undoIt = null)
    {
        undo = undoIt;
        ToastText.Text = PillText.Text = text;
        UndoButton.Visibility = undoIt is null ? Visibility.Collapsed : Visibility.Visible;
        Toast.Visibility = Visibility.Visible;
        toastTimer.Stop();
        toastTimer.Start();
    }

    void EndToast()
    {
        toastTimer.Stop();
        undo = null;
        Toast.Visibility = Visibility.Collapsed;
        DrawPill();
    }

    void OnUndo(object sender, RoutedEventArgs e) { undo?.Invoke(); EndToast(); }

    // ---- window ----

    public void Open(bool byKeyboard)
    {
        this.byKeyboard = byKeyboard;
        SetCollapsed(false);
        Show();
        if (!byKeyboard) return;
        Activate();
        Dispatcher.BeginInvoke(() => FocusRow(rows.FirstOrDefault()?.S.Id), DispatcherPriority.Input);
    }

    void SetCollapsed(bool collapsed)
    {
        Panel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        Pill.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
        if (collapsed) { byKeyboard = false; ShowSettings(false); EndCleanup(); }
        if (state.Collapsed == collapsed) return;
        if (!collapsed && placed) foldedTop = Place().Top;
        state.Collapsed = collapsed;
        Blink();
        state.Save();
    }

    void OnCollapse(object sender, RoutedEventArgs e) => SetCollapsed(true);
    void OnClose(object sender, RoutedEventArgs e) => Close();
    void OnSettings(object sender, RoutedEventArgs e) => ShowSettings(!InSettings);

    void OnDragHeader(object sender, MouseButtonEventArgs e) => Drag();

    bool Drag()
    {
        var from = Place();
        DragMove();
        var to = Place();
        if (Math.Abs(to.Left - from.Left) < 5 && Math.Abs(to.Top - from.Top) < 5) { MoveTo(from.Left, from.Top); return false; } // a shaky click
        foldedTop = null;
        KeepOnScreen();
        SavePlace();
        return true;
    }

    // DragMove returns when the button is released: a move was a drag, no move was a click.
    void OnPillDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!Drag()) Open(byKeyboard: false);
    }

    void OnPillClick(object sender, RoutedEventArgs e) => Open(byKeyboard: true);

    void FocusRow(string? id)
    {
        if (id is not null) FocusButton("Main", b => RowOf(b)?.Id == id);
    }

    void FocusButton(string name, Func<Button, bool> match)
    {
        Sections.UpdateLayout();
        Descendants(Sections).OfType<Button>().FirstOrDefault(b => b.Name == name && match(b))?.Focus();
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    // ---- size ----

    void SetSize(double width, double height)
    {
        Panel.Width = Math.Clamp(width, MinWide, MaxWide);
        Panel.Height = double.IsNaN(height) ? height : Math.Max(MinTall, height);
        LimitHeight();
    }

    void LimitHeight()
    {
        double screen = WorkArea.Height / Scale;
        Panel.MaxHeight = screen;
        Pages.MaxHeight = double.IsNaN(Panel.Height) ? Math.Max(200, screen * 0.7 / state.TextScale) : double.PositiveInfinity;
    }

    void OnResizeStart(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) =>
        resizing = (Forms.Cursor.Position, Panel.ActualWidth, Panel.ActualHeight);

    // Measured from where the drag began, so that the edge follows the mouse even though the edge itself moves.
    void OnResize(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (resizing is not { } from) return;
        var edge = (string)((FrameworkElement)sender).Tag;
        var mouse = Forms.Cursor.Position;
        double wider = (mouse.X - from.Mouse.X) / Scale, taller = (mouse.Y - from.Mouse.Y) / Scale;
        keepRight = edge.StartsWith("Left");
        SetSize(from.Width + (keepRight ? -wider : edge.StartsWith("Right") ? wider : 0),
                edge.EndsWith("Bottom") ? Math.Min(from.Height + taller, (WorkArea.Bottom - Place().Top) / Scale) : Panel.Height);
    }

    void OnResizeEnd(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        resizing = null;
        state.Width = Panel.Width;
        state.Height = double.IsNaN(Panel.Height) ? null : Panel.Height;
        foldedTop = null;
        KeepOnScreen();
        SavePlace();
        state.Save();
    }

    /// <summary>A double click on an edge goes back to the usual width and to a height that follows the content.</summary>
    void OnResetSize(object sender, MouseButtonEventArgs e)
    {
        SetSize(DefaultWidth, double.NaN);
        (state.Width, state.Height) = (null, null);
        state.Save();
    }

    // Places are in screen pixels. WPF's Left and Top change their meaning between monitors with different scales.

    nint Handle => new WindowInteropHelper(this).Handle;
    double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;
    System.Drawing.Rectangle WorkArea => Forms.Screen.FromHandle(Handle).WorkingArea;

    Edges Place() { GetWindowRect(Handle, out var place); return place; }
    void MoveTo(double x, double y) => SetWindowPos(Handle, 0, (int)Math.Round(x), (int)Math.Round(y), 0, 0, 0x15); // keep size, order and focus

    void KeepOnScreen()
    {
        var area = WorkArea;
        var at = Place();
        LimitHeight();
        MoveTo(Math.Clamp(at.Left, area.Left, Math.Max(area.Left, area.Right - ActualWidth * Scale)),
               Math.Clamp(at.Top, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight * Scale)));
    }

    void SavePlace()
    {
        var at = Place();
        if (state.X == at.Left && state.Y == at.Top) return;
        (state.X, state.Y) = (at.Left, at.Top);
        state.Save();
    }

    /// <summary>Folding and growing keep the top in place, and the side that is nearest to the edge of the screen.</summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (!placed) return;
        var area = WorkArea;
        var at = Place();
        double x = at.Left, y = state.Collapsed && foldedTop is int top ? top : at.Top;
        bool right = resizing is null ? x + info.PreviousSize.Width * Scale / 2 > area.Left + area.Width / 2 : keepRight;
        if (right) x -= (info.NewSize.Width - info.PreviousSize.Width) * Scale;
        MoveTo(x, y);
        if (resizing is not null) return; // the mouse decides until the button is released
        KeepOnScreen();
        if (state.X is not null) Dispatcher.BeginInvoke(SavePlace, DispatcherPriority.Background);
    }

    // ---- settings and tray ----

    bool InSettings => SettingsPage.Visibility == Visibility.Visible;

    void ShowSettings(bool show)
    {
        if (show == InSettings) return;
        Pick(null);
        SettingsPage.Visibility = BackButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Arrows.Visibility = Scroll.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        HeaderText.Text = show ? "Settings" : "My sessions";
        if (show) ShowStart();
        Draw();
    }

    void SetUpSettings()
    {
        Choose(NotifyChoice, "Notify me when a session waits", state.Notify, v => state.Notify = v, (Notify.Off, "Off"), (Notify.Starred, "Starred"), (Notify.All, "All"));
        Choose(AskChoice, "Keep unanswered questions for", state.AskDays, v => state.AskDays = v, (1, "1 day"), (3, "3 days"), (7, "7 days"));
        Choose(DoneChoice, "Keep finished sessions for", state.DoneDays, v => state.DoneDays = v, (1, "1 day"), (3, "3 days"), (7, "7 days"));
        Choose(ThemeChoice, "Theme", state.Theme, v => state.Theme = v, (Look.Auto, "Auto"), (Look.Light, "Light"), (Look.Dark, "Dark"));
        Choose(TextChoice, "Text size", state.TextScale, v => state.TextScale = v, (0.9, "Small"), (1, "Medium"), (1.2, "Large"));
        foreach (var palette in Palette.All)
        {
            var button = new RadioButton { Style = (Style)FindResource("Swatch"), Tag = palette, ToolTip = palette.Name, GroupName = "Color", IsChecked = palette == Palette.Named(state.Color) };
            System.Windows.Automation.AutomationProperties.SetName(button, $"Color: {palette.Name}");
            button.Checked += (_, _) => { state.Color = palette.Name; state.Save(); Apply(); };
            ColorChoice.Children.Add(button);
        }
#if STORE
        SoundSwitch.IsChecked = state.Sound;
        SoundSwitch.Click += (_, _) => { state.Sound = SoundSwitch.IsChecked == true; state.Save(); };
#else
        SoundSwitch.Visibility = Visibility.Collapsed; // Windows adds its own sound to a tray balloon, and a program cannot leave it out
#endif
        TopSwitch.IsChecked = state.OnTop;
        TopSwitch.Click += (_, _) => { state.OnTop = TopSwitch.IsChecked == true; state.Save(); Apply(); };
        StartSwitch.Click += (_, _) => StartWithWindows(StartSwitch.IsChecked == true);
        VersionText.Text = GetType().Assembly.GetName().Version!.ToString(3);
        Logo.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/panel.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth);
        Apply();
    }

    /// <summary>A row of choices; a click takes effect and is saved at once.</summary>
    void Choose<T>(System.Windows.Controls.Primitives.UniformGrid host, string name, T current, Action<T> set, params (T Value, string Text)[] options)
    {
        foreach (var (value, text) in options)
        {
            var button = new RadioButton { Style = (Style)FindResource("Segment"), Content = text, GroupName = host.Name, IsChecked = Equals(value, current) };
            System.Windows.Automation.AutomationProperties.SetName(button, $"{name}: {text}");
            button.Checked += (_, _) => { set(value); state.Save(); Apply(); Draw(); };
            host.Children.Add(button);
        }
    }

    void Apply()
    {
        ApplyTheme();
        Topmost = state.OnTop;
        Body.LayoutTransform = Cleanup.LayoutTransform = PillBody.LayoutTransform = new ScaleTransform(state.TextScale, state.TextScale);
        LimitHeight();
    }

    void SetUpTray()
    {
        using (var icon = Application.GetResourceStream(new Uri("pack://application:,,,/panel.ico")).Stream)
            tray.Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize);
        tray.Visible = true;
        tray.MouseClick += (_, _) => Open(byKeyboard: true);
#if STORE
        alerted.UnionWith(ToastNotificationManager.History.GetHistory().Select(t => t.Tag)); // left from the last run
#else
        tray.BalloonTipClicked += (_, _) => { if (alerted is { } id) OpenInClaude($"claude.ai/epitaxy/{id}"); else Open(byKeyboard: true); };
#endif
    }

#if STORE
    // Windows starts a Store app through the task in its manifest.
    async void ShowStart() => StartSwitch.IsChecked = Starts((await StartupTask.GetAsync(RunName)).State);

    async void StartWithWindows(bool on)
    {
        var task = await StartupTask.GetAsync(RunName);
        if (!on) task.Disable();
        else if (!Starts(await task.RequestEnableAsync()))
        {
            // Turned off in Windows itself, it can only be turned on there.
            StartSwitch.IsChecked = false;
            Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })?.Dispose();
        }
    }

    static bool Starts(StartupTaskState state) => state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
#else
    void ShowStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        StartSwitch.IsChecked = key?.GetValue(RunName) is not null;
    }

    static void StartWithWindows(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(RunName, throwOnMissingValue: false);
    }
#endif

    void OnMaker(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/idanazama") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { ShowToast("Could not open the browser"); }
    }

    void OnQuit(object sender, RoutedEventArgs e)
    {
        tray.Dispose();
        Application.Current.Shutdown();
    }

    // ---- look ----

    void OnPreference(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke(ApplyTheme);
    }

    void ApplyTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool light = state.Theme == Look.Auto ? key?.GetValue("AppsUseLightTheme") is not 0 : state.Theme == Look.Light;
        var chosen = Palette.Named(state.Color);
        foreach (var (name, color) in chosen.Colors(light)) Application.Current.Resources[name] = new SolidColorBrush(color);

        ColorName.Text = chosen.Name;
        foreach (RadioButton swatch in ColorChoice.Children)
        {
            var c = ((Palette)swatch.Tag).Colors(light);
            swatch.Background = new LinearGradientBrush([new(c["Press"], 0.5), new(c["Accent"], 0.5)], 45);
        }
    }

    // ---- Windows ----

    const int OpenId = 1, AddId = 2;
    Button? picking; // the settings button whose shortcut the user is choosing
    bool picked;     // chosen, and the keys are still down

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = Handle;
        HwndSource.FromHwnd(hwnd).AddHook(OnMessage);
        if (state is { X: int x, Y: int y }) MoveTo(x, y); // before it is shown
        int round = 2;
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)); // Windows 11 rounded corners, with its own shadow
        SetWindowLongPtr(hwnd, -20, GetWindowLongPtr(hwnd, -20) | 0x80); // tool window: not in Alt+Tab
        Pick(null);
    }

    nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x0312) return 0;
        handled = true;
        if (wParam == OpenId) Toggle(); else AddCurrent();
        return 0;
    }

    /// <summary>Starts listening for new keys, or with null goes back to the ones that are saved.</summary>
    void Pick(Button? button)
    {
        picking = button;
        picked = false;
        // While the user chooses, the current shortcuts have to arrive here as ordinary keys.
        UnregisterHotKey(Handle, OpenId);
        UnregisterHotKey(Handle, AddId);
        List<string> taken = [];
        if (button is null)
        {
            if (!Register(OpenId, state.OpenKeys)) taken.Add(Shortcut.Show(state.OpenKeys));
            if (!Register(AddId, state.AddKeys)) taken.Add(Shortcut.Show(state.AddKeys));
        }
        KeysHint.Text = button is not null ? "Hold two of Ctrl, Alt and Shift, and press a key. Esc keeps the old one."
            : taken.Count > 0 ? $"Taken by another program: {string.Join(", ", taken)}"
            : "Click a shortcut to change it.";
        ShowKeys();
    }

    void ShowKeys()
    {
        string open = Shortcut.Show(state.OpenKeys), add = Shortcut.Show(state.AddKeys);
        OpenKeys.Content = picking == OpenKeys && !picked ? "Press keys…" : open;
        AddKeys.Content = picking == AddKeys && !picked ? "Press keys…" : add;
        System.Windows.Automation.AutomationProperties.SetName(OpenKeys, $"Open or fold: {OpenKeys.Content}");
        System.Windows.Automation.AutomationProperties.SetName(AddKeys, $"Add the current session: {AddKeys.Content}");
        FoldButton.ToolTip = $"Fold to a small label ({open})";
        CloseButton.ToolTip = $"Close ({open} brings it back)";
    }

    void OnPick(object sender, RoutedEventArgs e)
    {
        if (sender == picking) { Pick(null); return; }
        var button = (Button)sender;
        Activate(); // a screen reader presses a button without bringing the keyboard to it
        button.Focus();
        Pick(button);
    }

    void OnPickDown(object sender, KeyEventArgs e)
    {
        if (sender != picking) return;
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, var k => k };
        var with = e.KeyboardDevice.Modifiers;
        if (key == Key.Tab && with is ModifierKeys.None or ModifierKeys.Shift) return; // moves on, and that ends the choice
        e.Handled = true;
        if (picked || Shortcut.IsModifier(key)) return;
        if (key == Key.Escape && with == ModifierKeys.None) { Pick(null); return; }

        bool open = picking == OpenKeys;
        if (Shortcut.From(with, key) is not { } keys) KeysHint.Text = "Not enough: hold two of Ctrl, Alt and Shift, and press a key.";
        else if (keys == (open ? state.AddKeys : state.OpenKeys)) KeysHint.Text = $"{Shortcut.Show(keys)} is already the other shortcut. Press other keys.";
        else if (!Register(open ? OpenId : AddId, keys)) KeysHint.Text = $"{Shortcut.Show(keys)} is used by another program. Press other keys.";
        else
        {
            UnregisterHotKey(Handle, open ? OpenId : AddId); // it starts to work once the keys are up, so that this press does not set it off
            if (open) state.OpenKeys = keys; else state.AddKeys = keys;
            state.Save();
            picked = true;
            KeysHint.Text = "Saved.";
            ShowKeys();
        }
    }

    void OnPickUp(object sender, KeyEventArgs e) { if (picked) Pick(null); }
    void OnPickLeft(object sender, KeyboardFocusChangedEventArgs e) { if (sender == picking) Pick(null); }

    bool Register(int id, string text) =>
        Shortcut.Parse(text) is { } g && RegisterHotKey(Handle, id, (uint)g.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(g.Key)); // no repeat

    void Toggle()
    {
        if (IsVisible && !state.Collapsed) SetCollapsed(true); else Open(byKeyboard: true);
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd, int id);
    [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out Edges edges);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll")] static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
