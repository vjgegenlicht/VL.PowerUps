using VL.PowerUps.Core;

namespace VL.PowerUps.Playtime;

/// <summary>What the user said about which documents count as work. All do, until told otherwise. Kept for the next time.</summary>
sealed class NotWork
{
    const string Setting = "Playtime.NotWork";
    // A name, or the start of names followed by *. True: counts. What is said about a single name wins.
    readonly Dictionary<string, bool> _said = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, bool> _known = new(StringComparer.OrdinalIgnoreCase);

    public NotWork()
    {
        foreach (var line in (Settings.Get(Setting) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (line.Length > 1) _said[line[1..]] = line[0] == '+';
    }

    public IEnumerable<string> Groups => _said.Keys.Where(k => k.EndsWith('*')).Order();

    public bool Counts(string name)
    {
        if (_known.TryGetValue(name, out var counts)) return counts;
        return _known[name] = _said.TryGetValue(name, out counts) ? counts : !IsInGroup(name);
    }

    bool IsInGroup(string name) => _said.Keys.Any(k => k.EndsWith('*') && name.StartsWith(k[..^1], StringComparison.OrdinalIgnoreCase));

    public void Set(string name, bool counts)
    {
        if (counts == !IsInGroup(name)) _said.Remove(name);
        else _said[name] = counts;
        Store();
    }

    /// <summary>All documents that start like this, also later ones.</summary>
    public void SetGroup(string start, bool counts)
    {
        foreach (var name in _said.Keys.Where(k => k.StartsWith(start, StringComparison.OrdinalIgnoreCase)).ToList()) _said.Remove(name);
        if (!counts) _said[start + "*"] = false;
        Store();
    }

    void Store()
    {
        _known.Clear();
        Settings.Set(Setting, string.Join('\n', _said.Select(s => (s.Value ? '+' : '-') + s.Key)));
    }

    /// <summary>The first word, if others could start with it too: "HowTo " of "HowTo Draw a Line", "Fuse." of "Fuse.Core.Math".</summary>
    public static string? StartOf(string name)
    {
        var end = name.IndexOfAny([' ', '.', '_', '-']);
        return end > 0 && end < name.Length - 1 ? name[..(end + 1)] : null;
    }
}
