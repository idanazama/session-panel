namespace SessionPanel;

/// <summary>The sessions the user went through in Claude, for the back and forward arrows.</summary>
public sealed class History
{
    const int Longest = 50;
    static readonly TimeSpan Travel = TimeSpan.FromSeconds(8); // Claude takes a moment to open a session and to save that it did

    readonly List<string> ids = [];
    int at;
    DateTimeOffset arriveBy;

    /// <summary>Where the user is, or is on the way to.</summary>
    public string? Here => at < ids.Count ? ids[at] : null;

    /// <summary>Claude shows this session now. On the way to another one the old one is still reported, and that is no new visit.</summary>
    public void See(string id, DateTimeOffset now)
    {
        if (id == Here) arriveBy = default;
        else if (now >= arriveBy) Add(id);
    }

    /// <summary>The user opens this session from the panel.</summary>
    public void Open(string id, DateTimeOffset now)
    {
        if (id != Here) Add(id);
        arriveBy = now + Travel;
    }

    /// <summary>The session one step back (-1) or forward (1), passing over those that cannot be opened any more.</summary>
    public string? Peek(int step, Func<string, bool> exists) => Find(step, exists) is int i ? ids[i] : null;

    public string? Go(int step, Func<string, bool> exists, DateTimeOffset now)
    {
        if (Find(step, exists) is not int i) return null;
        at = i;
        arriveBy = now + Travel;
        return ids[i];
    }

    int? Find(int step, Func<string, bool> exists)
    {
        for (int i = at + step; i >= 0 && i < ids.Count; i += step)
            if (ids[i] != Here && exists(ids[i])) return i;
        return null;
    }

    void Add(string id)
    {
        if (ids.Count > 0) ids.RemoveRange(at + 1, ids.Count - at - 1); // a new way ends the old way forward
        ids.Add(id);
        if (ids.Count > Longest) ids.RemoveAt(0);
        at = ids.Count - 1;
    }
}
