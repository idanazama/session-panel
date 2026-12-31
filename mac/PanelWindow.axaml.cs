using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SessionPanel;

/// <summary>The panel on a Mac. It does what the window of the Windows version does; the rules are shared.</summary>
public partial class PanelWindow : Window
{
    const double DefaultWidth = 320, MinWide = 240, MaxWide = 800, MinTall = 160;
    static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    readonly PanelState state;
    readonly SessionStore store = new();
    readonly History history = new();
    readonly Dictionary<string, long> told = [];
    readonly HashSet<Kind> expanded = [];
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    readonly DispatcherTimer blinkTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    readonly DispatcherTimer placeTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    List<Session> sessions = [];
    Dictionary<string, Live> live = [];
    List<Row> rows = [];
    string drawn = "";
    Action? undo;
    bool byKeyboard;      // opened with the shortcut: folds back after a choice made with the keyboard
    bool placed;
    readonly HashSet<string> alerted = []; // the sessions with a notification in the notification center
    (Kind Kind, List<Row> Old, List<Row> All)? cleaning; // what the open cleanup question is about
    (PixelPoint Mouse, double Width, double Height, string Edge)? resizing;
    int? foldedTop;       // where the folded label was before it opened, to fold back to the same spot
    (PointerPressedEventArgs Start, bool Moved)? pressed; // the folded label is held down: a move drags it, no move is a click

    public PanelWindow() : this(new()) { } // for the designer of the XAML

    public PanelWindow(PanelState state)
    {
        this.state = state;
        InitializeComponent();
        SetUpSettings();
        Closing += (_, e) => { if (e.CloseReason == WindowCloseReason.WindowClosing) { e.Cancel = true; EndCleanup(); Hide(); } }; // it stays ready for the shortcut
        toastTimer.Tick += (_, _) => EndToast();
        blinkTimer.Tick += (_, _) => Main.Classes.Set("dim", !Main.Classes.Contains("dim"));
        placeTimer.Tick += (_, _) => { placeTimer.Stop(); KeepOnScreen(); SavePlace(); };
        PositionChanged += (_, _) => { if (placed && resizing is null) { placeTimer.Stop(); placeTimer.Start(); } };
        ActualThemeVariantChanged += (_, _) => ApplyTheme();
        foreach (var edge in Main.Children.OfType<Border>().Where(b => b.Classes.Contains("edge")))
        {
            edge.PointerPressed += OnResizeStart;
            edge.PointerMoved += OnResize;
            edge.PointerReleased += OnResizeEnd;
            edge.DoubleTapped += OnResetSize;
        }
        Pill.AddHandler(PointerPressedEvent, OnPillDown, RoutingStrategies.Tunnel);
        Pill.AddHandler(PointerMovedEvent, OnPillMove, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnPickDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnPickUp, RoutingStrategies.Tunnel);
        SetSize(state.Width ?? DefaultWidth, state.Height ?? double.NaN);
        SetCollapsed(state.Collapsed);
        if (state is { X: int x, Y: int y }) Position = new(x, y);
        if (OperatingSystem.IsMacOS()) LetterSpacing = 0.3; // macOS adds this to small text by itself, and Avalonia does not
        Opened += OnFirstOpen;
        Mac.ListenToHotKeys(id => Dispatcher.UIThread.Post(() => { if (id == OpenId) Toggle(); else AddCurrent(); }));
        Mac.NotificationClicked = id => Dispatcher.UIThread.Post(() => OpenInClaude($"claude.ai/epitaxy/{id}"));
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            e.Handled = true;
            if (cleaning is not null) EndCleanup(); else if (InSettings) ShowSettings(false); else SetCollapsed(true);
        };
    }

    async void OnFirstOpen(object? sender, EventArgs e)
    {
        Opened -= OnFirstOpen;
        if (state.X is null) Position = new((int)(WorkArea.Right - (Bounds.Width + 24) * DesktopScaling), (int)(WorkArea.Y + 48 * DesktopScaling));
        KeepOnScreen();
        Mac.ShowOnAllDesktops(TryGetPlatformHandle()?.Handle ?? 0);
#if !DEMO
        Mac.SetUpNotifications();
        await Watch();
#else
        await Task.CompletedTask;
#endif
    }

    // ---- data ----

    async Task Watch()
    {
        try { await Refresh(); }
        catch (Exception e) { Program.Log(e); }
        placed = true;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive); // give back what the first, full round needed
        while (true)
        {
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

    /// <summary>Every session has a notification of its own. It stays in the notification center for as long as the session waits.</summary>
    void Alert()
    {
        var fresh = Board.NewlyWaiting(rows, told, DateTimeOffset.Now);
        if (!placed) return; // the first round only learns what was already waiting
        bool sound = state.Sound; // once, also when several sessions begin to wait together
        foreach (var row in fresh.Where(r => state.Notify == Notify.All || (state.Notify == Notify.Starred && r.Starred)))
        {
            if (Current()?.Id == row.S.Id && SessionStore.IsClaude(Mac.FrontProcess)) continue; // the question is already before the user's eyes
            Mac.Notify(row.S.Id, row.S.Title, row.Question!, sound);
            alerted.Add(row.S.Id);
            sound = false;
        }
        foreach (var id in alerted.Except(rows.Where(r => r.Kind == Kind.Ask).Select(r => r.S.Id)).ToList())
        {
            Mac.TakeBack(id);
            alerted.Remove(id);
        }
    }

    void Draw()
    {
        var now = DateTimeOffset.Now;
        rows = state.Rows(sessions, live, now);
        Views.Motion = Mac.Motion;
        var sections = Views.Sections(rows, expanded, state.DoneFolded, history.Here, now);

        // Drawing again would drop the hover and the keyboard focus, so only a real change is drawn.
        var next = string.Join('\n', sections.Select(s => $"{s.Title}|{s.More}|{s.Open}|{s.CanClean}|{string.Join('\n', s.Rows)}"));
        if (next != drawn || rows.Count == 0)
        {
            drawn = next;
            var focused = (FocusManager?.GetFocusedElement() as Control)?.DataContext as RowView;
            Sections.ItemsSource = sections;
            if (focused is not null) FocusRow(focused.Id);
        }
        Empty.Text = store.Found ? "No open sessions." : "No Claude sessions found on this computer.";
        Empty.IsVisible = rows.Count == 0 && !InSettings;
        DrawArrows();
        DrawPill();
        Blink();
    }

    /// <summary>The dot of a working session blinks, as in Claude, but only while it can be seen.</summary>
    void Blink()
    {
        blinkTimer.IsEnabled = IsVisible && !state.Collapsed && !InSettings && Views.Motion && rows.Any(r => r.Kind == Kind.Run);
        if (!blinkTimer.IsEnabled) Main.Classes.Set("dim", false);
    }

    void DrawPill()
    {
        var (text, color, _) = Views.Label(rows);
        if (!toastTimer.IsEnabled) PillText.Text = text;
        AutomationProperties.SetName(Pill, text);
        PillDot[!Shape.FillProperty] = PillDot.GetResourceObservable(color).ToBinding();
    }

    // ---- actions ----

    static RowView? RowOf(object? sender) => (sender as Control)?.DataContext as RowView;

    void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        history.Open(row.Id, DateTimeOffset.Now);
        OpenInClaude($"claude.ai/epitaxy/{row.Id}");
        Draw();
        if (byKeyboard) SetCollapsed(true);
    }

    bool Exists(string id) => sessions.Any(s => s.Id == id && !s.Archived);

    async void OnGo(object? sender, RoutedEventArgs e)
    {
        await Refresh(); // the user may have moved in Claude since the last round
        if (history.Go(sender == PreviousButton ? -1 : 1, Exists, DateTimeOffset.Now) is not { } id) return;
        OpenInClaude($"claude.ai/epitaxy/{id}");
        Draw();
    }

    void DrawArrows()
    {
        Set(PreviousButton, "Back", history.Peek(-1, Exists));
        Set(NextButton, "Forward", history.Peek(1, Exists));

        void Set(Button arrow, string name, string? id)
        {
            var tip = id is null ? null : $"{name} to: {sessions.First(s => s.Id == id).Title}";
            arrow.IsEnabled = id is not null;
            ToolTip.SetTip(arrow, tip);
            AutomationProperties.SetName(arrow, tip ?? name);
        }
    }

    void OnNew(object? sender, RoutedEventArgs e) => OpenInClaude("code/new");

    void OpenInClaude(string page)
    {
        if (!Mac.OpenUrl($"claude://{page}")) ShowToast("Could not open Claude");
    }

    void OnRowKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Delete or Key.Back) || RowOf(sender) is not { } row) return;
        e.Handled = true;
        int i = rows.FindIndex(r => r.S.Id == row.Id);
        Dismiss(row.Id, row.Title);
        if (rows.Count > 0) FocusRow(rows[Math.Clamp(i, 0, rows.Count - 1)].S.Id);
    }

    void OnStar(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        state.ToggleStar(row.Id);
        Draw();
    }

    void OnPin(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var undoIt = state.Remember(row.Id);
        if (row.Pinned) state.Unpin(row.Id); else state.Pin(row.Id);
        Draw();
        if (rows.All(r => r.S.Id != row.Id)) // only the pin kept it here
            ShowToast($"Unpinned: {row.Title}", () => { undoIt(); Draw(); });
    }

    void OnDismiss(object? sender, RoutedEventArgs e)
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

    void OnClean(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is SectionView { Kind: { } kind }) AskCleanup(kind);
    }

    void AskCleanup(Kind kind)
    {
        var now = DateTimeOffset.Now;
        cleaning = (kind, Board.ToClean(rows, kind, now.AddDays(-1)), Board.ToClean(rows, kind, DateTimeOffset.MaxValue));
        var (_, old, all) = cleaning.Value;
        var name = kind == Kind.Ask ? "waiting" : "finished";
        bool choice = old.Count > 0 && old.Count < all.Count;
        CleanupTitle.Text = choice ? $"Clean up {name} sessions?" : $"Remove {Count(all.Count, name + " ")}?";
        CleanupOptions.IsVisible = choice;
        CleanupOld.Content = kind == Kind.Ask ? "Waiting for more than a day" : "Finished more than a day ago";
        CleanupOld.Tag = $"{old.Count}";
        CleanupAll.Tag = $"{all.Count}";
        (choice ? CleanupOld : CleanupAll).IsChecked = true;
        OnCleanupOption(null, new());
        Cleanup.IsVisible = true;
        Cleanup.UpdateLayout();
        CleanupGo.Focus();
    }

    static string Count(int n, string name = "") => $"{n} {name}session{(n == 1 ? "" : "s")}";

    void OnCleanupOption(object? sender, RoutedEventArgs e)
    {
        if (cleaning is { } c) CleanupGo.Content = $"Remove {(CleanupOld.IsChecked == true ? c.Old : c.All).Count}";
    }

    void OnCleanupGo(object? sender, RoutedEventArgs e)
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

    void OnCleanupCancel(object? sender, RoutedEventArgs e) => EndCleanup();
    void OnCleanupAway(object? sender, PointerPressedEventArgs e) => EndCleanup();

    void EndCleanup()
    {
        if (cleaning is not { } c) return;
        cleaning = null;
        Cleanup.IsVisible = false;
        FocusButton("clean", b => (b.DataContext as SectionView)?.Kind == c.Kind);
    }

    void OnMore(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not SectionView { Kind: { } kind }) return;
        if (!expanded.Remove(kind)) expanded.Add(kind);
        Draw();
        FocusButton("more", b => (b.DataContext as SectionView)?.Kind == kind);
    }

    /// <summary>Only "Finished" folds: folding what waits for the user would hide what the panel is for.</summary>
    void OnFold(object? sender, RoutedEventArgs e)
    {
        state.DoneFolded = !state.DoneFolded;
        state.Save();
        Draw();
        FocusButton("head", b => b.IsEnabled);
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

    void Toggle()
    {
        if (IsVisible && !state.Collapsed) SetCollapsed(true); else Open(byKeyboard: true);
    }

    void ShowToast(string text, Action? undoIt = null)
    {
        undo = undoIt;
        ToastText.Text = PillText.Text = text;
        UndoButton.IsVisible = undoIt is not null;
        Toast.IsVisible = true;
        toastTimer.Stop();
        toastTimer.Start();
    }

    void EndToast()
    {
        toastTimer.Stop();
        undo = null;
        Toast.IsVisible = false;
        DrawPill();
    }

    void OnUndo(object? sender, RoutedEventArgs e) { undo?.Invoke(); EndToast(); }

    // ---- window ----

    public void Open(bool byKeyboard)
    {
        this.byKeyboard = byKeyboard;
        SetCollapsed(false);
        Show();
        if (!byKeyboard) return;
        Mac.BringForward();
        Activate();
        Dispatcher.UIThread.Post(() => FocusRow(rows.FirstOrDefault()?.S.Id), DispatcherPriority.Input);
    }

    void SetCollapsed(bool collapsed)
    {
        Main.IsVisible = !collapsed;
        PillFrame.IsVisible = collapsed;
        if (collapsed) { byKeyboard = false; ShowSettings(false); EndCleanup(); }
        if (state.Collapsed == collapsed) return;
        if (!collapsed && placed) foldedTop = Position.Y;
        state.Collapsed = collapsed;
        Blink();
        state.Save();
    }

    void OnCollapse(object? sender, RoutedEventArgs e) => SetCollapsed(true);
    void OnClose(object? sender, RoutedEventArgs e) => Close();
    void OnSettings(object? sender, RoutedEventArgs e) => ShowSettings(!InSettings);

    void OnDragHeader(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        foldedTop = null;
        BeginMoveDrag(e);
    }

    void OnPillDown(object? sender, PointerPressedEventArgs e) => pressed = (e, false);

    void OnPillMove(object? sender, PointerEventArgs e)
    {
        if (pressed is not { Moved: false } p || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var by = e.GetPosition(this) - p.Start.GetPosition(this);
        if (Math.Abs(by.X) < 4 && Math.Abs(by.Y) < 4) return; // a shaky click
        pressed = (p.Start, true);
        foldedTop = null;
        BeginMoveDrag(p.Start);
    }

    void OnPillClick(object? sender, RoutedEventArgs e)
    {
        bool dragged = pressed is { Moved: true };
        pressed = null;
        if (!dragged) Open(byKeyboard: false);
    }

    void FocusRow(string? id)
    {
        if (id is not null) FocusButton("main", b => RowOf(b)?.Id == id);
    }

    void FocusButton(string name, Func<Button, bool> match)
    {
        Sections.UpdateLayout();
        Sections.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains(name) && match(b))?.Focus();
    }

    // ---- size ----

    void SetSize(double width, double height)
    {
        Main.Width = Math.Clamp(width, MinWide, MaxWide);
        Main.Height = double.IsNaN(height) ? height : Math.Max(MinTall, height);
        LimitHeight();
    }

    void LimitHeight()
    {
        double screen = WorkArea.Height / DesktopScaling;
        Main.MaxHeight = screen;
        Pages.MaxHeight = double.IsNaN(Main.Height) ? Math.Max(200, screen * 0.7 / state.TextScale) : double.PositiveInfinity;
    }

    void OnResizeStart(object? sender, PointerPressedEventArgs e)
    {
        var edge = (Border)sender!;
        resizing = (this.PointToScreen(e.GetPosition(this)), Main.Bounds.Width, Main.Bounds.Height, (string)edge.Tag!);
        e.Pointer.Capture(edge);
        e.Handled = true;
    }

    // Measured from where the drag began, so that the edge follows the mouse even though the edge itself moves.
    void OnResize(object? sender, PointerEventArgs e)
    {
        if (resizing is not { } from) return;
        var mouse = this.PointToScreen(e.GetPosition(this));
        double wider = (mouse.X - from.Mouse.X) / DesktopScaling, taller = (mouse.Y - from.Mouse.Y) / DesktopScaling;
        SetSize(from.Width + (from.Edge.StartsWith("Left") ? -wider : from.Edge.StartsWith("Right") ? wider : 0),
                from.Edge.EndsWith("Bottom") ? Math.Min(from.Height + taller, (WorkArea.Bottom - Position.Y) / DesktopScaling) : Main.Height);
    }

    void OnResizeEnd(object? sender, PointerReleasedEventArgs e)
    {
        if (resizing is null) return;
        resizing = null;
        e.Pointer.Capture(null);
        state.Width = Main.Width;
        state.Height = double.IsNaN(Main.Height) ? null : Main.Height;
        foldedTop = null;
        KeepOnScreen();
        SavePlace();
        state.Save();
    }

    /// <summary>A double click on an edge goes back to the usual width and to a height that follows the content.</summary>
    void OnResetSize(object? sender, TappedEventArgs e)
    {
        resizing = null;
        SetSize(DefaultWidth, double.NaN);
        (state.Width, state.Height) = (null, null);
        state.Save();
    }

    PixelRect WorkArea => (Screens.ScreenFromWindow(this) ?? Screens.Primary)?.WorkingArea ?? new(0, 0, 1440, 900);

    void KeepOnScreen()
    {
        LimitHeight();
        var area = WorkArea;
        var size = PixelSize.FromSize(Bounds.Size, DesktopScaling);
        PixelPoint to = new(Math.Clamp(Position.X, area.X, Math.Max(area.X, area.Right - size.Width)), Math.Clamp(Position.Y, area.Y, Math.Max(area.Y, area.Bottom - size.Height)));
        if (to != Position) Position = to;
    }

    void SavePlace()
    {
        if (state.X == Position.X && state.Y == Position.Y) return;
        (state.X, state.Y) = (Position.X, Position.Y);
        state.Save();
    }

    /// <summary>Folding and growing keep the top in place, and the side that is nearest to the edge of the screen.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!placed) return;
        var area = WorkArea;
        double x = Position.X, y = state.Collapsed && foldedTop is int top ? top : Position.Y;
        bool right = resizing is { } r ? r.Edge.StartsWith("Left") : x + e.PreviousSize.Width * DesktopScaling / 2 > area.X + area.Width / 2;
        if (right) x -= (e.NewSize.Width - e.PreviousSize.Width) * DesktopScaling;
        Position = new((int)Math.Round(x), (int)Math.Round(y));
        if (resizing is null) KeepOnScreen(); // else the mouse decides until the button is released
    }

    // ---- settings ----

    bool InSettings => SettingsPage.IsVisible;

    void ShowSettings(bool show)
    {
        if (show == InSettings) return;
        Pick(null);
        SettingsPage.IsVisible = BackButton.IsVisible = show;
        Arrows.IsVisible = Scroll.IsVisible = !show;
        HeaderText.Text = show ? "Settings" : "My sessions";
        if (show) StartSwitch.IsChecked = Mac.OpensAtLogin;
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
            var button = new RadioButton { Theme = Themed("Swatch"), Tag = palette, GroupName = "Color", IsChecked = palette == Palette.Named(state.Color) };
            ToolTip.SetTip(button, palette.Name);
            AutomationProperties.SetName(button, $"Color: {palette.Name}");
            button.IsCheckedChanged += (_, _) => { if (button.IsChecked != true) return; state.Color = palette.Name; state.Save(); Apply(); };
            ColorChoice.Children.Add(button);
        }
        SoundSwitch.IsChecked = state.Sound;
        SoundSwitch.Click += (_, _) => { state.Sound = SoundSwitch.IsChecked == true; state.Save(); };
        TopSwitch.IsChecked = state.OnTop;
        TopSwitch.Click += (_, _) => { state.OnTop = TopSwitch.IsChecked == true; state.Save(); Apply(); };
        StartSwitch.Click += (_, _) => Mac.OpensAtLogin = StartSwitch.IsChecked == true;
        VersionText.Text = GetType().Assembly.GetName().Version!.ToString(3);
        Apply();
        Pick(null);
    }

    ControlTheme Themed(string name) => (ControlTheme)this.FindResource(name)!;

    /// <summary>A row of choices; a click takes effect and is saved at once.</summary>
    void Choose<T>(UniformGrid host, string name, T current, Action<T> set, params (T Value, string Text)[] options)
    {
        foreach (var (value, text) in options)
        {
            var button = new RadioButton { Theme = Themed("Segment"), Content = text, GroupName = host.Name, IsChecked = Equals(value, current) };
            AutomationProperties.SetName(button, $"{name}: {text}");
            button.IsCheckedChanged += (_, _) => { if (button.IsChecked != true) return; set(value); state.Save(); Apply(); Draw(); };
            host.Children.Add(button);
        }
    }

    void Apply()
    {
        ApplyTheme();
        Topmost = state.OnTop;
        Body.LayoutTransform = new ScaleTransform(state.TextScale, state.TextScale);
        PillBody.LayoutTransform = new ScaleTransform(state.TextScale, state.TextScale);
        LimitHeight();
    }

    void ApplyTheme()
    {
        bool light = state.Theme == Look.Auto ? ActualThemeVariant == ThemeVariant.Light : state.Theme == Look.Light;
        var chosen = Palette.Named(state.Color);
        foreach (var (name, color) in chosen.Colors(light)) Application.Current!.Resources[name] = new SolidColorBrush(color);
        ColorName.Text = chosen.Name;
        foreach (var swatch in ColorChoice.Children.OfType<RadioButton>())
        {
            var c = ((Palette)swatch.Tag!).Colors(light);
            swatch.Background = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
                GradientStops = [new(c["Press"], 0), new(c["Press"], 0.5), new(c["Accent"], 0.5), new(c["Accent"], 1)],
            };
        }
    }

    void OnMaker(object? sender, RoutedEventArgs e)
    {
        if (!Mac.OpenUrl("https://github.com/idanazama")) ShowToast("Could not open the browser");
    }

    void OnQuit(object? sender, RoutedEventArgs e) => Environment.Exit(0);

    // ---- shortcuts ----

    const int OpenId = 1, AddId = 2;
    Button? picking; // the settings button whose shortcut the user is choosing
    bool picked;     // chosen, and the keys are still down

    /// <summary>Starts listening for new keys, or with null goes back to the ones that are saved.</summary>
    void Pick(Button? button)
    {
        picking = button;
        picked = false;
        // While the user chooses, the current shortcuts have to arrive here as ordinary keys.
        List<string> taken = [];
        if (!Mac.SetHotKey(OpenId, button is null ? Shortcut.Parse(state.OpenKeys) : null) && button is null) taken.Add(Shortcut.Show(state.OpenKeys));
        if (!Mac.SetHotKey(AddId, button is null ? Shortcut.Parse(state.AddKeys) : null) && button is null) taken.Add(Shortcut.Show(state.AddKeys));
        KeysHint.Text = button is not null ? "Hold two of ⌃, ⌥, ⇧ and ⌘, and press a key. Esc keeps the old one."
            : taken.Count > 0 ? $"Taken by another app: {string.Join(", ", taken)}"
            : "Click a shortcut to change it.";
        ShowKeys();
    }

    void ShowKeys()
    {
        string open = Shortcut.Show(state.OpenKeys), add = Shortcut.Show(state.AddKeys);
        OpenKeys.Content = picking == OpenKeys && !picked ? "Press keys…" : open;
        AddKeys.Content = picking == AddKeys && !picked ? "Press keys…" : add;
        AutomationProperties.SetName(OpenKeys, $"Open or fold: {OpenKeys.Content}");
        AutomationProperties.SetName(AddKeys, $"Add the current session: {AddKeys.Content}");
        ToolTip.SetTip(FoldButton, $"Fold to a small label ({open})");
        ToolTip.SetTip(CloseButton, $"Close ({open} brings it back)");
    }

    void OnPick(object? sender, RoutedEventArgs e)
    {
        if (sender == picking) { Pick(null); return; }
        var button = (Button)sender!;
        Activate();
        button.Focus();
        Pick(button);
    }

    void OnPickDown(object? sender, KeyEventArgs e)
    {
        if (picking is null) return;
        if (e.Key == Key.Tab && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift) { Pick(null); return; }
        e.Handled = true;
        if (picked || Shortcut.IsModifier(e.Key)) return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) { Pick(null); return; }

        bool open = picking == OpenKeys;
        if (Shortcut.From(e.KeyModifiers, e.Key) is not { } keys) KeysHint.Text = "Not enough: hold two of ⌃, ⌥, ⇧ and ⌘, and press a key.";
        else if (keys == (open ? state.AddKeys : state.OpenKeys)) KeysHint.Text = $"{Shortcut.Show(keys)} is already the other shortcut. Press other keys.";
        else if (!Mac.SetHotKey(open ? OpenId : AddId, Shortcut.Parse(keys))) KeysHint.Text = $"{Shortcut.Show(keys)} is used by another app. Press other keys.";
        else
        {
            Mac.SetHotKey(open ? OpenId : AddId, null); // it starts to work once the keys are up, so that this press does not set it off
            if (open) state.OpenKeys = keys; else state.AddKeys = keys;
            state.Save();
            picked = true;
            KeysHint.Text = "Saved.";
            ShowKeys();
        }
    }

    void OnPickUp(object? sender, KeyEventArgs e) { if (picked) Pick(null); }
}
