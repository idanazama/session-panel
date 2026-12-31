#if MAC
using Avalonia.Input;
#else
using System.IO;
using System.Windows.Input;
#endif

namespace SessionPanel;

/// <summary>Run with --selftest. Exit code 0 means every rule of the board holds.</summary>
static class SelfTest
{
    static readonly DateTimeOffset Now = new(2026, 12, 30, 14, 0, 0, TimeSpan.FromHours(2));
    static long Ago(double hours) => Now.AddHours(-hours).ToUnixTimeMilliseconds();

    static Session S(double hours = 1, string? q = null, bool archived = false, bool scheduled = false, bool child = false, double focused = 99) =>
        new("local_x", "t", q, Ago(hours), Ago(focused), Ago(hours), archived, scheduled, child);

    static Kind? K(Session s, string? live = null, bool pinned = false, double? dismissed = null, DateTimeOffset? now = null) =>
        Board.Classify(s, live is null ? null : new(live, Ago(0), null), pinned, dismissed is double d ? Ago(d) : null, now ?? Now)?.Kind;

    public static int Run()
    {
        int failed = 0;
        void Is(object? got, object? want, string rule)
        {
            if (Equals(got, want)) return;
            failed++;
            Console.WriteLine($"FAIL {rule}: got {got ?? "hidden"}, want {want ?? "hidden"}");
        }

        Is(K(S(q: "?")), Kind.Ask, "an open question waits");
        Is(K(S(q: "?", focused: 0)), Kind.Ask, "a question still waits after the session was opened");
        Is(K(S(q: "?"), "busy"), Kind.Run, "once answered it is working");
        Is(K(S(), "waiting"), Kind.Ask, "an approval prompt waits");
        Is(K(S(150, "?")), Kind.Ask, "a question from this week waits");
        Is(K(S(24 * 8, "?")), null, "a question older than a week is dropped");
        Is(K(S(24 * 8, "?"), pinned: true), Kind.Ask, "unless it is pinned");

        Is(K(S(20)), Kind.Done, "finished in the last day");
        Is(K(S(25)), null, "finished before that is gone");
        Is(Board.Classify(S() with { Edge = 0 }, null, false, null, Now)?.At, Ago(1), "a session without a finished turn has an age too");
        Is(K(S(25), pinned: true), Kind.Done, "unless it is pinned");
        Is(Board.Classify(S(25), null, false, null, Now, starred: true), null, "a star does not keep it");
        Row? Added(Session s, double hours) => Board.Classify(s, null, false, null, Now, addedAt: Ago(hours));
        Is(Added(S(100), 0) is { Kind: Kind.Done, Pinned: false }, true, "an old session the user adds shows, and is not pinned");
        Is(Added(S(24 * 8, "?"), 0)?.Kind, Kind.Ask, "an old question the user adds waits again");
        Is(Added(S(100, child: true), 0)?.Kind, Kind.Done, "an agent's session shows when the user adds it");
        Is(Added(S(100), 25), null, "an added session leaves after a day like any other");
        Is(Added(S(100, archived: true), 0), null, "an archived one cannot be added");

        Is(K(S(q: "?", archived: true), pinned: true), null, "archived never shows");
        Is(K(S(q: "?", scheduled: true)), null, "automatic runs never show");
        Is(K(S(child: true)), null, "an agent's session that finished is hidden");
        Is(K(S(child: true), "busy"), null, "an agent's session that works is hidden");
        Is(K(S(q: "?", child: true)), Kind.Ask, "an agent's session that asks shows");

        Is(K(S(1) with { GoesOn = true }, "idle"), Kind.Run, "a session whose task runs in the background is working");
        Is(K(S(1, "?") with { GoesOn = true }, "idle"), Kind.Ask, "unless it asks something meanwhile");
        Is(K(S(1) with { GoesOn = true }), Kind.Done, "without its process nothing runs any more");
        Is(K(S(3) with { GoesOn = true }, "idle"), Kind.Done, "after two hours the word of a last turn no longer counts");
        Is(K(S(1), "idle"), Kind.Done, "an idle session is finished");

        Session visited = S(1) with { Visited = true };
        Is(K(visited), null, "a session that another session woke does not come up by itself");
        Is(K(visited, "busy"), null, "nor while it works");
        Is(K(S(1, "?") with { Visited = true }), Kind.Ask, "but its question does");
        Is(K(visited, pinned: true), Kind.Done, "and a pin keeps it");
        Is(Added(visited, 2)?.Kind, Kind.Done, "it shows when the user wrote to it today");
        Is(Added(visited, 25), null, "but not when that was yesterday");

        PanelState Follow(PanelState state, Session s, double? wrote)
        {
            state.Follow([s], new Dictionary<string, Live> { [s.Id] = new("idle", 0, null, PromptedAt: wrote is double w ? Ago(w) : 0) }, Now);
            return state;
        }
        bool Shows(PanelState state, Session s) => state.Rows([s], new Dictionary<string, Live>(), Now).Count == 1;
        var agents = S(0.5, child: true);
        Is(Shows(Follow(new(), agents, 0.6), agents), true, "what the user writes to is on the panel, also when an agent started it");
        Is(Shows(Follow(new(), agents, null), agents), false, "a message from another session adds nothing");
        Is(Shows(Follow(new() { Dismissed = { ["local_x"] = Ago(5) } }, agents, 0.6), agents), true, "writing to a removed session brings it back");
        Is(Shows(Follow(new() { Dismissed = { ["local_x"] = Ago(0.1) } }, agents, 0.6), agents), false, "a removal after that holds");
        Is(Follow(new(), agents, 0.6).Pins.Count, 0, "it is not pinned");
        Is(Follow(new() { Added = { ["local_x"] = Ago(20) } }, visited, null).Added["local_x"], Ago(1), "a session on the panel stays while others keep it active");
        Is(Follow(new() { Added = { ["local_x"] = Ago(30) } }, visited, null).Added["local_x"], Ago(30), "one that had left does not come back that way");
        Is(new PanelState().Follow([agents], new Dictionary<string, Live>(), Now), false, "nothing new, nothing to save");

        Is(K(S(2, "?"), dismissed: 1), null, "a removed question stays away");
        Is(K(S(1, "?"), dismissed: 2), Kind.Ask, "a new question brings it back");
        Is(K(S(1), dismissed: 2), null, "new activity alone does not bring it back");
        Is(K(S(3), "waiting", dismissed: 1), Kind.Ask, "a new approval prompt brings it back");

        Is(Board.Classify(S(30, "?"), null, false, null, Now, askDays: 1), null, "questions can be kept for one day");
        Is(Board.Classify(S(70), null, false, null, Now, doneDays: 3)?.Kind, Kind.Done, "finished ones can be kept for three days");
        Is(Board.Classify(S(74), null, false, null, Now, doneDays: 3), null, "and not longer");

        var told = new Dictionary<string, long>();
        List<Row> Ask(double hours) => [new(S(hours, "?"), Kind.Ask, "?", Ago(hours), Ago(hours), false, false, true)];
        Is(Board.NewlyWaiting(Ask(0.1), told, Now).Count, 1, "a new question alerts");
        Is(Board.NewlyWaiting(Ask(0.1), told, Now).Count, 0, "only once");
        Is(Board.NewlyWaiting(Ask(0.05), told, Now).Count, 1, "the next question of the same session alerts again");
        Is(Board.NewlyWaiting(Ask(5), [], Now).Count, 0, "an old question that comes into view does not");

        // Each title is where the row should be.
        Row R(string title, Kind kind, double hours, bool pinned = false, bool starred = false) =>
            new(S() with { Title = title }, kind, null, Ago(99), Ago(hours), pinned, starred, false);
        Is(string.Concat(Board.Sort([
                R("f", Kind.Ask, 1), R("i", Kind.Done, 0), R("b", Kind.Done, 1, pinned: true, starred: true), R("e", Kind.Ask, 9, starred: true),
                R("c", Kind.Ask, 1, pinned: true), R("g", Kind.Run, 5, starred: true), R("h", Kind.Run, 0),
                R("a", Kind.Ask, 9, pinned: true, starred: true), R("d", Kind.Run, 0, pinned: true)])
            .Select(r => r.S.Title)), "abcdefghi", "pinned are on top; in every list the starred are first, then what waits, then the newest");
        Row[] mixed = [R("new", Kind.Ask, 2), R("old", Kind.Ask, 30), R("star", Kind.Ask, 30, starred: true), R("pin", Kind.Ask, 30, pinned: true), R("done", Kind.Done, 30), R("run", Kind.Run, 30)];
        Is(string.Join(" ", Board.ToClean(mixed, Kind.Ask, Now.AddDays(-1)).Select(r => r.S.Title)), "old", "a cleanup by age leaves the new, the pinned, the starred and the other lists");
        Is(string.Join(" ", Board.ToClean(mixed, Kind.Ask, Now).Select(r => r.S.Title)), "new old", "a full cleanup leaves the pinned, the starred and the other lists");

        var way = new History();
        bool All(string session) => session != "gone";
        string Arrows() => $"{way.Peek(-1, All) ?? "-"}<{way.Here}>{way.Peek(1, All) ?? "-"}";
        foreach (var visit in new[] { "a", "b", "c" }) way.See(visit, Now);
        Is(Arrows(), "b<c>-", "back leads to the session before");
        way.Go(-1, All, Now);
        way.See("c", Now.AddSeconds(1));
        Is(Arrows(), "a<b>c", "the old session, still reported on the way, is no new visit");
        way.See("b", Now.AddSeconds(2));
        way.Go(1, All, Now.AddSeconds(3));
        Is(Arrows(), "b<c>-", "forward leads back again");
        way.See("c", Now.AddSeconds(4)); way.Go(-1, All, Now.AddSeconds(5)); way.See("b", Now.AddSeconds(6));
        way.See("d", Now.AddSeconds(7));
        Is(Arrows(), "b<d>-", "another session opened in Claude ends the way forward");
        way.See("gone", Now.AddSeconds(8)); way.See("e", Now.AddSeconds(9));
        Is(Arrows(), "d<e>-", "a session that is gone is passed over");
        way.Open("a", Now.AddSeconds(10)); way.See("e", Now.AddSeconds(30));
        Is(Arrows(), "a<e>-", "a session that never opened in Claude is not where the user is");

#if MAC
        const KeyModifiers CtrlAlt = KeyModifiers.Control | KeyModifiers.Alt;
        Is(Shortcut.Show("Ctrl+Alt+1"), "⌃⌥1", "a shortcut shows the way a Mac writes it");
        Is(Shortcut.From(CtrlAlt | KeyModifiers.Meta, Key.K), "Ctrl+Alt+Cmd+K", "Command can be one of the keys");
        Is(Shortcut.From(KeyModifiers.Meta, Key.C), null, "one key besides the letter is not enough");
        Is(Shortcut.Code(Key.D1), 0x12u, "macOS knows the 1 by its place on the keyboard");
        Is(Enum.GetValues<Key>().Distinct().Where(k => Shortcut.Code(k) is not null).GroupBy(Shortcut.Code).Count(g => g.Count() > 1), 0, "no two keys have the same place");
#else
        const ModifierKeys CtrlAlt = ModifierKeys.Control | ModifierKeys.Alt;
        Is(Shortcut.From(ModifierKeys.Control, Key.C), null, "one of Ctrl, Alt and Shift is not enough");
        Is(Shortcut.From(CtrlAlt | ModifierKeys.Windows, Key.A), null, "the Windows key is not ours");
        Is(Shortcut.Show("Ctrl+Alt+" + Key.OemTilde), "Ctrl+Alt+`", "a key shows the sign that is on it");
#endif
        Is(Shortcut.From(CtrlAlt, Key.D1), "Ctrl+Alt+1", "a shortcut reads the way people write it");
        Is(Shortcut.From(CtrlAlt, Key.LeftCtrl), null, "a shortcut needs a key besides Ctrl, Alt and Shift");
        foreach (var bad in new[] { null, "", "1", "Ctrl+C", "Ctrl+Alt", "Ctrl+Alt+Nope", "x+y" }) Is(Shortcut.Parse(bad), null, $"'{bad}' in the settings file is no shortcut");
        foreach (var key in Enum.GetValues<Key>().Where(k => Shortcut.From(CtrlAlt, k) is not null))
            Is(Shortcut.Parse(Shortcut.From(CtrlAlt, key))?.Key, key, $"{key} is read back as it was saved");

        const string id = "local_01234567-89ab-cdef-0123-456789abcdef";
        Session? P(string json, string i = id) => Board.Parse(i, System.Text.Encoding.UTF8.GetBytes(json));
        Is(P("""{"x":{"title":"no","a":[1,{"title":"no"}]},"title":"yes","lastFocusedAt":5.0,"isArchived":true,"scheduledTaskId":null,"y":[]}"""),
            new Session(id, "yes", null, 0, 5, 0, true, false, false), "only the file's own fields count");
        Is(P("""{"title":"a","postTurnSummary":{"needs_action":"**x**\n `y`"}}""")?.Question, "x y", "Markdown is stripped");
        Is(P("""{"title":"a","postTurnSummary":{"needs_action":"","goes_on":true}}""")?.GoesOn, true, "the summary says that the work goes on");
        Is(P("""{"title":"a","postTurnSummary":{"needs_action":""}}""")?.GoesOn, false, "or says nothing about it");
        Is(P("""{"title":"a","postTurnSummary":{"needs_action":""}}""")?.Question, null, "an empty question is no question");
        Is(P("""{"title":"a","peerMessaged":true}""")?.Visited, true, "the file says that another session wrote to it");
        Is(P("""{"title":"a","spawnedFrom":{},"forkedFromSessionId":"b"}""")?.Child, false, "a fork is the user's own session");
        Is(P("[]"), null, "a file of another shape is skipped");
        Is(P("{}", "local_x&calc"), null, "an unexpected id never reaches a link");

        var disk = Directory.CreateTempSubdirectory("SessionPanel");
        try
        {
            string roaming = Path.Combine(disk.FullName, "Roaming"), local = Path.Combine(disk.FullName, "Local"), package = Path.Combine(local, "Packages", "Claude_x", "LocalCache");
            string Titles() => string.Join(" ", new SessionStore(roaming, local).Read(new HashSet<string>()).Sessions.Select(s => s.Title).Order());
            void Put(string home, char session, string title, int minutesAgo)
            {
                var dir = Directory.CreateDirectory(Path.Combine(home, "claude-code-sessions", "account", "org")).FullName;
                var file = Path.Combine(dir, $"local_{session}1234567-89ab-cdef-0123-456789abcdef.json");
                File.WriteAllText(file, $$"""{"title":"{{title}}"}""");
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-minutesAgo));
            }
            Is(new SessionStore(roaming, local).Found, false, "without Claude nothing is found");
            Put(Path.Combine(package, "Roaming", "Claude"), 'a', "package", 1);
            Is(Titles(), "package", "a new install keeps its sessions inside the package");
            Put(Path.Combine(roaming, "Claude"), 'b', "plain", 1);
            Put(Path.Combine(local, "Claude-Data"), 'c', "moved", 1);
            Put(Path.Combine(local, "Claude-Data", "Claude_x"), 'd', "named", 1);
            Put(Path.Combine(package, "Local", "Claude-Data"), 'e', "inside", 1);
            Is(Titles(), "inside moved named package plain", "every folder Claude uses is read");
            Put(Path.Combine(roaming, "Claude"), 'c', "old", 9);
            Is(Titles(), "inside moved named package plain", "of two copies the one written last counts");
            var queue = Directory.CreateDirectory(Path.Combine(roaming, "Claude", "claude-code-sessions", "account", "org", "waiting-input")).FullName;
            File.WriteAllText(Path.Combine(queue, "local_b1234567-89ab-cdef-0123-456789abcdef.json"), """{"entries":[]}""");
            Is(Titles(), "inside moved named package plain", "a message that waits in a queue is not a session");
        }
        finally { disk.Delete(recursive: true); }

        foreach (var p in Palette.All)
            foreach (var light in new[] { false, true })
            {
                var c = p.Colors(light);
                void Reads(string front, string back, double least) =>
                    Is(Palette.Contrast(c[front], c[back]) >= least, true, $"{p.Name} {(light ? "light" : "dark")}: {front} on {back} is {Palette.Contrast(c[front], c[back]):n1}, needs {least}");
                Reads("Text", "Press", 4.5); Reads("Sub", "Bg", 4.5); Reads("Sub", "Hover", 4.5); Reads("Accent", "Bg", 4.5);
                Reads("Ask", "Bg", 3); Reads("Run", "Bg", 4.5); Reads("Run", "Hover", 4.5); Reads("Quiet", "Bg", 2);
            }

        Console.WriteLine(failed == 0 ? "selftest ok" : $"{failed} failed");
        return failed;
    }
}
