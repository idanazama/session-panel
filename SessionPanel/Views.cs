#if MAC
using Avalonia.Media;
#else
using System.Windows;
#endif

namespace SessionPanel;

/// <summary>One session as the window shows it. The Windows and the Mac window draw the same views.</summary>
public sealed record RowView(
    string Id, Kind Kind, string Title, string? Question, string Time, bool Pinned, bool Starred, bool Strong, bool Here)
{
    public FlowDirection TitleFlow => Flow(Title);
    public TextAlignment TitleAlign => Align(Title);
    public FlowDirection QuestionFlow => Flow(Question);
    public TextAlignment QuestionAlign => Align(Question);
    /// <summary>With animations off in the system no dot blinks, so a word says it where no "Working" title is above the row.</summary>
    public bool Working => Pinned && Kind == Kind.Run && !Views.Motion;
    public bool IsAsk => Kind == Kind.Ask;
    public bool IsRun => Kind == Kind.Run;
    public string When => Working ? $"Working · {Time}" : Time;
    public string Tip => Question is null ? Title : $"{Title}\n{Question}";
    public string Spoken => $"{Title}, {(Question is null ? "" : Question + ", ")}{(Kind == Kind.Run ? "working, " : "")}{Time}{(Starred ? ", starred" : "")}{(Here ? ", open in Claude" : "")}";

    // Any Hebrew or Arabic letter makes the line right to left; a purely English one is cut at its end and not at its start.
    static bool Rtl(string? s) => s?.Any(c => c is >= '\u0590' and <= '\u08FF') ?? true;
    static FlowDirection Flow(string? s) => Rtl(s) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    // The left side of the row, also for Hebrew. WPF turns the sides around in text that runs from the right; the Mac version does not.
#if MAC
    static TextAlignment Align(string? s) => TextAlignment.Left;
#else
    static TextAlignment Align(string? s) => Rtl(s) ? TextAlignment.Right : TextAlignment.Left;
#endif
}

/// <summary>Kind is null for the pinned section. Open is null for a section that cannot be folded.</summary>
public sealed record SectionView(Kind? Kind, string Title, IReadOnlyList<RowView> Rows, string? More, bool? Open, bool CanClean)
{
    public bool IsPinned => Kind is null;
    public bool Folds => Open is not null;
    public bool Closed => Open == false;
}

public static class Views
{
    const int ShortList = 3;

    /// <summary>False when the user turned animations off in the system.</summary>
    public static bool Motion { get; set; } = true;

    public static List<SectionView> Sections(IEnumerable<Row> rows, IReadOnlySet<Kind> expanded, bool doneFolded, string? here, DateTimeOffset now) =>
        [.. rows.GroupBy(r => r.Pinned ? (Kind?)null : r.Kind).Select(g => Section(g.Key, [.. g], expanded, doneFolded, here, now))];

    static SectionView Section(Kind? kind, List<Row> all, IReadOnlySet<Kind> expanded, bool doneFolded, string? here, DateTimeOffset now)
    {
        var name = kind switch
        {
            null => "Pinned",
            Kind.Ask => "Waiting for you",
            Kind.Run => "Working",
            _ => "Finished",
        };
        bool? open = kind == Kind.Done ? !doneFolded : null;
        bool full = kind is not { } k || expanded.Contains(k); // what the user pinned or starred is never cut
        int few = Math.Max(ShortList, all.Count(r => r.Starred)), hidden = all.Count - few;
        return new(kind, $"{name} · {all.Count}",
            [.. all.Take(open == false ? 0 : full ? all.Count : few).Select(r => new RowView(
                r.S.Id, r.Kind, r.S.Title, r.Question, Ago(now - DateTimeOffset.FromUnixTimeMilliseconds(r.At)),
                r.Pinned, r.Starred, r.Kind == Kind.Ask || (r.Kind == Kind.Done && r.Unread), r.S.Id == here))],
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

    /// <summary>The text of the folded label, and the color of its dot.</summary>
    public static (string Text, string Color, int Asking) Label(IReadOnlyCollection<Row> rows)
    {
        int ask = rows.Count(r => r.Kind == Kind.Ask), run = rows.Count(r => r.Kind == Kind.Run);
        int starred = rows.Count(r => r.Kind == Kind.Ask && r.Starred);
        var text = ask > 0 ? $"{ask} waiting" + (starred > 0 ? $" · {starred} starred" : "") : run > 0 ? $"{run} working" : "All clear";
        return (text, ask > 0 ? "Ask" : run > 0 ? "Run" : "Quiet", ask);
    }
}
