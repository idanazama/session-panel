using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SessionPanel;

public enum Kind { Ask, Run, Done }

/// <summary>
/// The few fields the panel needs from one of Claude's session files. Times are Unix milliseconds.
/// GoesOn: its last turn left something running. Visited: another session wrote to it at least once.
/// </summary>
public sealed record Session(
    string Id, string Title, string? Question, long Edge, long Focused, long Activity,
    bool Archived, bool Scheduled, bool Child, bool GoesOn = false, bool Visited = false);

/// <summary>What the session's running process says about itself: busy, waiting, idle, or gone when it ended without a word. PromptedAt is when the user last wrote to it.</summary>
public sealed record Live(string Status, long At, string? WaitingFor, int Pid = 0, long PromptedAt = 0);

/// <summary>At is when it last spoke. Recent is that or the time the user added it, whichever is later.</summary>
public sealed record Row(Session S, Kind Kind, string? Question, long At, long Recent, bool Pinned, bool Starred, bool Unread);

public static partial class Board
{
    static readonly TimeSpan AlertWindow = TimeSpan.FromMinutes(10);
    // A task in the background leaves its process idle. The word of the last turn that the work goes on can also stay behind, so it holds for a while only.
    static readonly TimeSpan BackgroundWindow = TimeSpan.FromHours(2);

    public static Row? Classify(Session s, Live? live, bool pinned, long? dismissedAt, DateTimeOffset now,
        int askDays = 7, int doneDays = 1, bool starred = false, long? addedAt = null)
    {
        bool chosen = pinned || addedAt is not null; // the user put it here
        if (s.Archived || (s.Scheduled && !chosen)) return null;

        bool waiting = live?.Status == "waiting";
        bool busy = live?.Status == "busy" || (s.GoesOn && live?.Status == "idle" && s.Edge >= Ms(now - BackgroundWindow));
        string? question = waiting ? WaitText(live!.WaitingFor) : live?.Status == "busy" ? null : s.Question;
        long at = waiting ? live!.At : s.Edge > 0 ? s.Edge : s.Activity; // a session in its first turn has no edge yet
        long recent = Math.Max(at, addedAt ?? 0); // adding a session counts as activity: it leaves the panel as late as a new one
        bool ask = question is not null && (waiting || pinned || recent >= Ms(now.AddDays(-askDays)));

        // A removed session comes back only for a question that is newer than the removal.
        if (dismissedAt is long d && !(ask && at > d)) return null;

        // Sessions an agent started report to the session that started them, so they show only when they need a person.
        // Where other sessions write too, activity does not mean that the user is in it: only what they added or wrote counts.
        bool fresh = Math.Max(s.Visited ? 0 : s.Activity, addedAt ?? 0) >= Ms(now.AddDays(-doneDays));
        bool mine = chosen || !s.Child;
        Kind? kind =
            ask ? Kind.Ask :
            busy && mine && (pinned || fresh || !s.Visited) ? Kind.Run :
            pinned || (mine && fresh) ? Kind.Done :
            null;

        return kind is Kind k ? new Row(s, k, ask ? question : null, at, recent, pinned, starred, s.Edge > s.Focused) : null;
    }

    static long Ms(DateTimeOffset t) => t.ToUnixTimeMilliseconds();

    static string WaitText(string? waitingFor) =>
        waitingFor?.Contains("input", StringComparison.OrdinalIgnoreCase) == true
            ? "Waiting for your answer to continue"
            : "Waiting for your approval to continue";

    /// <summary>Pinned ones are a list of their own at the top. In every list the starred are first, then what waits, then the newest.</summary>
    public static IEnumerable<Row> Sort(IEnumerable<Row> rows) =>
        rows.OrderByDescending(r => r.Pinned).ThenBy(r => r.Pinned ? 0 : r.Kind)
            .ThenByDescending(r => r.Starred).ThenBy(r => r.Kind).ThenByDescending(r => r.Recent);

    /// <summary>What a cleanup of one list takes: never what the user pinned or starred.</summary>
    public static List<Row> ToClean(IEnumerable<Row> rows, Kind kind, DateTimeOffset before) =>
        [.. rows.Where(r => r.Kind == kind && !r.Pinned && !r.Starred && r.Recent < Ms(before))];

    /// <summary>
    /// The sessions that began to wait since the last call; <paramref name="told"/> remembers what was already returned.
    /// Old ones do not count: they can come into view through a changed setting.
    /// </summary>
    public static List<Row> NewlyWaiting(IEnumerable<Row> rows, Dictionary<string, long> told, DateTimeOffset now)
    {
        var fresh = new List<Row>();
        foreach (var r in rows.Where(r => r.Kind == Kind.Ask && told.GetValueOrDefault(r.S.Id) < r.At))
        {
            told[r.S.Id] = r.At;
            if (r.At >= Ms(now - AlertWindow)) fresh.Add(r);
        }
        return fresh;
    }

    /// <summary>Takes a few fields out of a file of 150-200 KB and skips the rest without building it in memory.</summary>
    public static Session? Parse(string id, ReadOnlySpan<byte> json)
    {
        var r = new Utf8JsonReader(json);
        if (!IdPattern().IsMatch(id) || !r.Read() || r.TokenType != JsonTokenType.StartObject) return null;

        string? title = null, question = null;
        long edge = 0, focused = 0, activity = 0;
        bool archived = false, scheduled = false, spawned = false, fork = false, goesOn = false, visited = false;
        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
        {
            if (r.ValueTextEquals("title"u8)) title = Text(ref r);
            else if (r.ValueTextEquals("lastTurnEdgeAt"u8)) edge = Number(ref r);
            else if (r.ValueTextEquals("lastFocusedAt"u8)) focused = Number(ref r);
            else if (r.ValueTextEquals("lastActivityAt"u8)) activity = Number(ref r);
            else if (r.ValueTextEquals("isArchived"u8)) archived = Yes(ref r);
            else if (r.ValueTextEquals("peerMessaged"u8)) visited = Yes(ref r);
            else if (r.ValueTextEquals("scheduledTaskId"u8)) scheduled = Text(ref r) is not null;
            else if (r.ValueTextEquals("forkedFromSessionId"u8)) fork = Text(ref r) is not null;
            else if (r.ValueTextEquals("spawnedFrom"u8)) { r.Read(); spawned = r.TokenType == JsonTokenType.StartObject; r.Skip(); }
            else if (r.ValueTextEquals("postTurnSummary"u8))
            {
                r.Read();
                if (r.TokenType != JsonTokenType.StartObject) { r.Skip(); continue; }
                while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
                    if (r.ValueTextEquals("needs_action"u8)) question = Text(ref r);
                    else if (r.ValueTextEquals("goes_on"u8)) goesOn = Yes(ref r);
                    else r.Skip();
            }
            else r.Skip();
        }
        return new Session(id, Clean(title) ?? "Untitled session", Clean(question), edge, focused, activity, archived, scheduled, spawned && !fork, goesOn, visited);
    }

    static string? Text(ref Utf8JsonReader r)
    {
        r.Read();
        if (r.TokenType == JsonTokenType.String) return r.GetString();
        r.Skip();
        return null;
    }

    static bool Yes(ref Utf8JsonReader r)
    {
        r.Read();
        bool yes = r.TokenType == JsonTokenType.True;
        r.Skip();
        return yes;
    }

    static long Number(ref Utf8JsonReader r)
    {
        r.Read();
        if (r.TokenType == JsonTokenType.Number) return (long)r.GetDouble();
        r.Skip();
        return 0;
    }

    /// <summary>One line without Markdown marks; null when nothing is left.</summary>
    static string? Clean(string? text)
    {
        if (text is null) return null;
        text = Spaces().Replace(text.Replace("**", "").Replace("`", ""), " ").Trim();
        return text.Length == 0 ? null : text;
    }

    // The id becomes part of a claude:// link, so nothing but this exact shape is let through.
    [GeneratedRegex("^local_[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>Reads Claude's session files. Only reads: it never writes to them.</summary>
public sealed class SessionStore(string roaming, string local)
{
    // Each file is 150-200 KB, so files untouched for longer than this are skipped unless pinned.
    static readonly TimeSpan FileWindow = TimeSpan.FromDays(8);

    static readonly string LiveDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "sessions");

    // The files are in account\organization. Deeper folders hold other records with the same names.
    static readonly EnumerationOptions TwoDeep = new() { RecurseSubdirectories = true, MaxRecursionDepth = 2 };

    readonly Dictionary<string, (DateTime Written, Session? Session)> cache = [];
    byte[] buffer = [];

    public SessionStore() : this(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) { }

    public bool Found => SessionsDirs().Any();

    /// <summary>
    /// Where Claude keeps its data depends on how it was installed: in the plain folder after an update from an old
    /// version, inside its package after a new install, and in Claude-Data after it moved out of the package.
    /// </summary>
    IEnumerable<string> SessionsDirs() =>
        Under(Path.Combine(local, "Packages"), "*Claude*")
            .Select(p => (Roaming: Path.Combine(p, "LocalCache", "Roaming"), Local: Path.Combine(p, "LocalCache", "Local")))
            .Prepend((Roaming: roaming, Local: local))
            .SelectMany(f => Under(Path.Combine(f.Local, "Claude-Data"), "*").Append(Path.Combine(f.Local, "Claude-Data")).Append(Path.Combine(f.Roaming, "Claude")))
            .Select(home => Path.Combine(home, "claude-code-sessions"))
            .Where(Directory.Exists);

    static string[] Under(string folder, string name) => Directory.Exists(folder) ? Directory.GetDirectories(folder, name) : [];

    /// <summary>One read at a time: the shortcut can ask for one while the regular round is still reading.</summary>
    public (List<Session> Sessions, Dictionary<string, Live> Live) Read(IReadOnlySet<string> keep)
    {
        lock (cache) return ReadAll(keep);
    }

    (List<Session>, Dictionary<string, Live>) ReadAll(IReadOnlySet<string> keep)
    {
        var seen = new Dictionary<string, (DateTime Written, Session Session)>();
        var oldest = DateTime.UtcNow - FileWindow;
        foreach (var dir in SessionsDirs())
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("local_*.json", TwoDeep))
            {
                var id = Path.GetFileNameWithoutExtension(f.Name);
                if (f.LastWriteTimeUtc < oldest && !keep.Contains(id)) continue;
                if (!cache.TryGetValue(f.FullName, out var c) || c.Written != f.LastWriteTimeUtc)
                {
                    // A file caught half-written keeps its previous value and is read again on the next round.
                    if (TryRead(f.FullName, id, out var s)) c = cache[f.FullName] = (f.LastWriteTimeUtc, s);
                }
                // After a move the old folder can still hold a copy. The one written last is the true one.
                if (c.Session is { } session && (!seen.TryGetValue(id, out var other) || other.Written < c.Written))
                    seen[id] = (c.Written, session);
            }
        }
        var live = ReadLive();
        foreach (var (id, l) in live.ToList()) // for an idle one the process matters only when something should still run in it
            if (l.Status == "idle" && seen.TryGetValue(id, out var s) && s.Session.GoesOn && !IsClaude(l.Pid)) live[id] = l with { Status = "gone" };
        return ([.. seen.Values.Select(s => s.Session)], live);
    }

    bool TryRead(string path, string id, out Session? session)
    {
        session = null;
        try
        {
            using var file = File.OpenHandle(path, share: FileShare.ReadWrite | FileShare.Delete);
            int length = checked((int)RandomAccess.GetLength(file));
            if (buffer.Length < length) buffer = new byte[length + length / 4];
            int read = 0, n;
            while (read < length && (n = RandomAccess.Read(file, buffer.AsSpan(read, length - read), read)) > 0) read += n;
            session = Board.Parse(id, buffer.AsSpan(0, read));
            return true;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    static Dictionary<string, Live> ReadLive()
    {
        var live = new Dictionary<string, Live>();
        if (!Directory.Exists(LiveDir)) return live;
        foreach (var f in Directory.EnumerateFiles(LiveDir, "*.json"))
        {
            LiveFile? v;
            try
            {
                using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                v = JsonSerializer.Deserialize<LiveFile>(stream, JsonSerializerOptions.Web);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { continue; }
            if (v is not { HostSessionId: { } id, Status: "busy" or "waiting" or "idle" } || (v.Status != "idle" && !IsClaude(v.Pid))) continue;
            if (!live.TryGetValue(id, out var other) || other.At < v.StatusUpdatedAt)
                live[id] = new(v.Status, v.StatusUpdatedAt, v.WaitingFor, v.Pid, v.PromptedAt);
        }
        return live;
    }

    /// <summary>A crashed process leaves its file behind, and Windows reuses process ids.</summary>
    public static bool IsClaude(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName.Equals("claude", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    sealed record LiveFile(int Pid, string? HostSessionId, string? Status, long StatusUpdatedAt, string? WaitingFor, long PromptedAt);
}

public enum Notify { Off, Starred, All }
public enum Look { Auto, Light, Dark }

/// <summary>What the user chose: pins, stars, additions, removals, settings and where the panel sits.</summary>
public sealed class PanelState
{
    /// <summary>On the panel until unpinned, whatever they are doing.</summary>
    public HashSet<string> Pins { get; set; } = [];
    /// <summary>First in their list. A star keeps nothing on the panel, and outlives a removal.</summary>
    public HashSet<string> Stars { get; set; } = [];
    /// <summary>When the user added a session with the shortcut, or last wrote to it.</summary>
    public Dictionary<string, long> Added { get; set; } = [];
    public Dictionary<string, long> Dismissed { get; set; } = [];
    /// <summary>Screen pixels, because WPF units mean a different place on a monitor with another scale.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool Collapsed { get; set; }
    public bool DoneFolded { get; set; }
    /// <summary>The size the user dragged the open panel to. No height means as tall as its content.</summary>
    public double? Width { get; set; }
    public double? Height { get; set; }

    public Notify Notify { get; set; } = Notify.Starred;
    public bool Sound { get; set; } = true;
    public int AskDays { get; set; } = 7;
    public int DoneDays { get; set; } = 1;
    public Look Theme { get; set; }
    public string Color { get; set; } = "Clay";
    public double TextScale { get; set; } = 1;
    public bool OnTop { get; set; } = true;
    public string OpenKeys { get; set; } = DefaultOpenKeys;
    public string AddKeys { get; set; } = DefaultAddKeys;

    const string DefaultOpenKeys = "Ctrl+Alt+1", DefaultAddKeys = "Ctrl+Alt+2";

    static readonly string FilePath = Path.Combine(Program.Folder, "state.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static PanelState Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<PanelState>(File.ReadAllText(FilePath)) ?? new();
            var old = DateTimeOffset.UtcNow.AddDays(-30).ToUnixTimeMilliseconds();
            foreach (var times in new[] { s.Dismissed, s.Added })
                foreach (var id in times.Where(d => d.Value < old).Select(d => d.Key).ToList()) times.Remove(id);
            if (Shortcut.Parse(s.OpenKeys) is null) s.OpenKeys = DefaultOpenKeys;
            if (Shortcut.Parse(s.AddKeys) is null) s.AddKeys = DefaultAddKeys;
            return s;
        }
        catch (FileNotFoundException) { return new(); }
        catch (JsonException)
        {
            File.Copy(FilePath, FilePath + ".bad", overwrite: true);
            return new();
        }
    }

    public void Save()
    {
        var temp = FilePath + ".tmp";
        using (var file = File.Create(temp))
        {
            JsonSerializer.Serialize(file, this, Options);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, FilePath, overwrite: true);
    }

    /// <summary>
    /// What the user writes to belongs on the panel, whoever started it, and also after a removal. A message from another
    /// session adds nothing, but a session that is on the panel stays while it is active. True when there is something to save.
    /// </summary>
    public bool Follow(IEnumerable<Session> sessions, IReadOnlyDictionary<string, Live> live, DateTimeOffset now)
    {
        const long Hour = 3_600_000;
        bool changed = false;
        foreach (var (id, l) in live)
            if (l.PromptedAt > Math.Max(Added.GetValueOrDefault(id), Dismissed.GetValueOrDefault(id)))
            {
                Added[id] = l.PromptedAt;
                Dismissed.Remove(id);
                changed = true;
            }
        var shown = now.AddDays(-DoneDays).ToUnixTimeMilliseconds();
        foreach (var s in sessions)
            if (s.Visited && Added.TryGetValue(s.Id, out var added) && added >= shown && s.Activity > added + Hour) // by the hour, to save rarely
            {
                Added[s.Id] = s.Activity;
                changed = true;
            }
        return changed;
    }

    public void Add(string id) { Added[id] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); Dismissed.Remove(id); Save(); }
    public void Pin(string id) { Pins.Add(id); Dismissed.Remove(id); Save(); }
    public void Unpin(string id) { Pins.Remove(id); Save(); }
    public void ToggleStar(string id) { if (!Stars.Remove(id)) Stars.Add(id); Save(); }
    public void Dismiss(params IEnumerable<string> ids)
    {
        foreach (var id in ids)
        {
            Pins.Remove(id);
            Added.Remove(id);
            Dismissed[id] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
        Save();
    }
    /// <summary>What puts these sessions back exactly as they are now, for Undo.</summary>
    public Action Remember(params IEnumerable<string> ids)
    {
        var were = ids.Select(id => (id, Pins.Contains(id), Added.GetValueOrDefault(id), Dismissed.GetValueOrDefault(id))).ToList();
        return () =>
        {
            foreach (var (id, pinned, added, dismissed) in were)
            {
                if (pinned) Pins.Add(id); else Pins.Remove(id);
                if (added > 0) Added[id] = added; else Added.Remove(id);
                if (dismissed > 0) Dismissed[id] = dismissed; else Dismissed.Remove(id);
            }
            Save();
        };
    }

    public List<Row> Rows(IEnumerable<Session> sessions, IReadOnlyDictionary<string, Live> live, DateTimeOffset now) =>
        [.. Board.Sort(sessions
            .Select(s => Board.Classify(s, live.GetValueOrDefault(s.Id), Pins.Contains(s.Id),
                Dismissed.TryGetValue(s.Id, out var d) ? d : null, now, AskDays, DoneDays, Stars.Contains(s.Id), Added.TryGetValue(s.Id, out var a) ? a : null))
            .OfType<Row>())];
}
