using VL.PowerUps.Combo;

namespace VL.PowerUps.Summon;

/// <summary>
/// Orders the nodes for a text. First how well the text matches, then what is usual: how often a node is used in the dictionary, how often the user took it here,
/// and what usually comes after the node at hand. Everything it needs is prepared, so one search takes about a millisecond.
/// </summary>
sealed class Search(NodeIndex index, Habits? habits, Usage usage, IReadOnlyDictionary<NodeName, int> after, IReadOnlyList<Filter> filters)
{
    const float AsideMalus = 60;
    internal static float PopularityWeight = 4.5f; // tried out with one half of the public patches as dictionary and the other half as test

    public NodeKind Kind { get; set; }

    /// <summary>The best one first.</summary>
    public List<(NodeEntry Entry, float Score)> Find(string text)
    {
        text = text.Trim().ToLowerInvariant();
        if (text.Length == 0) return Browse();
        var words = text.Split([' ', '.'], StringSplitOptions.RemoveEmptyEntries);
        var found = Run(e => Match(e, text, words, false));
        // Only if hardly anything matches: maybe it is misspelled
        if (text.Length >= 4 && found.Count(f => f.Match > 25) < 5)
        {
            var known = found.Select(f => f.Entry).ToHashSet();
            found.AddRange(Run(e => known.Contains(e) ? 0 : Match(e, text, words, true)));
        }
        // A name that is typed completely is meant. Then a few letters somewhere else are only in the way.
        // And a single letter is in half of all names, so there only the start of a word counts.
        if (text.Length == 1 || found.Exists(f => f.Match >= 130)) found.RemoveAll(f => f.Match < 34 || text.Length == 1 && f.Match < 40);
        found.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score)
            : a.Entry.Name.Length != b.Entry.Name.Length ? a.Entry.Name.Length.CompareTo(b.Entry.Name.Length)
            : string.CompareOrdinal(a.Entry.Name, b.Entry.Name) is not 0 and var order ? order : string.CompareOrdinal(a.Entry.Category, b.Entry.Category));
        return found.ConvertAll(f => (f.Entry, f.Score));
    }

    /// <summary>Without a text: everything the filters leave, by category and name.</summary>
    List<(NodeEntry, float)> Browse() => filters.Count == 0 ? [] : index.Entries.Where(e => e.Aside == null && IsIn(e))
        .OrderBy(e => e.Category, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Select(e => (e, 0f)).ToList();

    /// <summary>One step into a category: the ones below it, and the nodes that are right there. Steps with only one way on are left out.</summary>
    public static (List<Filter> Folders, List<NodeEntry> Own, string Category) Level(List<NodeEntry> entries, string category)
    {
        while (true)
        {
            var from = category.Length == 0 ? 0 : category.Length + 1;
            var folders = entries.Where(e => e.Category.Length > category.Length).GroupBy(e => e.Category.IndexOf('.', from) is > 0 and var end ? e.Category[..end] : e.Category)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => new Filter(false, g.Key) { Count = g.Count() }).ToList();
            var own = entries.Where(e => e.Category.Length == category.Length).ToList();
            if (own.Count > 0 || folders.Count != 1) return (folders, own, category);
            category = folders[0].Name;
        }
    }

    /// <summary>What could take the place of a node: its versions, nodes with the same name elsewhere, then its category.</summary>
    public IEnumerable<NodeEntry> Relatives(NodeName node)
    {
        var name = BaseOf(node.Name);
        return index.Entries.Where(e => e.Id != node && (Kind == NodeKind.All ? e.Aside == null : e.Kind == Kind) && (e.Category == node.Category || BaseOf(e.Name) == name))
            .OrderByDescending(e => (BaseOf(e.Name) == name ? 2 : 0) + (e.Category == node.Category ? 1 : 0)).ThenByDescending(Bonus);

        static string BaseOf(string name) => name.IndexOf(" (", StringComparison.Ordinal) is > 0 and var end ? name[..end] : name;
    }

    bool IsIn(NodeEntry entry)
    {
        if (Kind != NodeKind.All && entry.Kind != Kind) return false;
        foreach (var filter in filters)
            if (!filter.Has(entry)) return false;
        return true;
    }

    /// <summary>The libraries and categories the text could mean, at most two.</summary>
    public IEnumerable<Filter> FiltersFor(string text)
    {
        text = text.Trim();
        if (text.Length < 2) return [];
        var found = index.Filters.Where(f => !filters.Contains(f)).Select(f => (Filter: f, Match: Rate(f))).Where(f => f.Match > 0)
            .OrderByDescending(f => f.Match).ThenByDescending(f => f.Filter.IsLibrary).ThenByDescending(f => f.Filter.Count).Select(f => f.Filter).ToList();
        // The category Fuse is about the same as the library VL.Fuse
        found.RemoveAll(f => !f.IsLibrary && found.Exists(l => l.IsLibrary && l.Name.EndsWith("." + f.Name, StringComparison.OrdinalIgnoreCase)));
        return found.Take(2);

        int Rate(Filter filter)
        {
            if (filter.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) return 4;
            var last = filter.Name[(filter.Name.LastIndexOf('.') + 1)..];
            if (last.Equals(text, StringComparison.OrdinalIgnoreCase)) return filter.IsLibrary ? 4 : 3;
            if (last.StartsWith(text, StringComparison.OrdinalIgnoreCase)) return 2;
            return text.Contains('.') && filter.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }
    }

    List<(NodeEntry Entry, float Match, float Score)> Run(Func<NodeEntry, float> match)
    {
        var found = new List<(NodeEntry, float, float)>();
        foreach (var entry in index.Entries)
            if (IsIn(entry) && match(entry) is > 0 and var score) found.Add((entry, score, score + Bonus(entry)));
        return found;
    }

    public float Bonus(NodeEntry entry)
    {
        var bonus = PopularityWeight * MathF.Log2(1 + (habits?.Popularity(entry.Id) ?? 0)) + MathF.Min(24, 6 * MathF.Log2(1 + usage.Count(entry.Id)));
        if (after.TryGetValue(entry.Id, out var rank)) bonus += 24f / (1 + rank * 0.25f);
        if (entry.IsFavorite) bonus += 20; // vvvv's basics, like ForEach and If. They are in few patches of the dictionary.
        if (entry.Definition.IsAdaptiveLeave) bonus += 3;
        if (entry.Aside != null) bonus -= AsideMalus;
        return bonus;
    }

    static float Match(NodeEntry entry, string text, string[] words, bool isLenient)
    {
        var whole = Name(entry, text, isLenient);
        if (words.Length < 2 || whole > 40) return whole > 0 ? MathF.Max(whole, isLenient ? 0 : Around(entry, text)) : isLenient ? 0 : Around(entry, text);
        // Each word has to be somewhere: in the name, the category or a tag
        var sum = 0f;
        foreach (var word in words)
        {
            var match = MathF.Max(Name(entry, word, false), Around(entry, word));
            if (match <= 0 && isLenient) match = Name(entry, word, true);
            if (match <= 0) return 0;
            sum += match;
        }
        return sum / words.Length;
    }

    static float Name(NodeEntry entry, string text, bool isLenient)
    {
        var name = entry.Lower;
        if (isLenient) return (text.Length < 4 ? -1 : Misspelled(name, text)) switch { 1 => 24, 2 => 14, _ => 0 };
        var at = name.IndexOf(text, StringComparison.Ordinal);
        if (at == 0) return text.Length == name.Length ? 140 : text.Length == entry.BaseLength ? 130 : // typed completely: nothing goes first
             70 + 15f * text.Length / name.Length;
        for (var next = at; next > 0; next = name.IndexOf(text, next + 1, StringComparison.Ordinal))
            if (next < 64 && (entry.Starts >> next & 1) != 0) return 52 + 10f * text.Length / name.Length;
        if (text.Length > 1 && entry.Initials.StartsWith(text, StringComparison.Ordinal)) return entry.Initials.Length == text.Length ? 60 : 44;
        if (at > 0) return 34;
        return text.Length > 2 ? Scattered(entry, text) : 0;
    }

    /// <summary>The letters are all there, in this order, starting with the first one: kbstate for KeyboardState. The fewer parts they are in, the better.</summary>
    static float Scattered(NodeEntry entry, string text)
    {
        var name = entry.Lower;
        if (name[0] != text[0]) return 0;
        var (at, parts) = (0, 1);
        for (var i = 1; i < text.Length; i++)
        {
            var next = name.IndexOf(text[i], at + 1);
            if (next < 0) return 0;
            if (next != at + 1) parts += next < 64 && (entry.Starts >> next & 1) != 0 ? 1 : 2;
            at = next;
        }
        return MathF.Max(0, 36 - 5 * parts);
    }

    static float Around(NodeEntry entry, string text)
    {
        var best = 0f;
        foreach (var tag in entry.Tags)
        {
            var at = tag.IndexOf(text, StringComparison.Ordinal);
            if (at >= 0) best = MathF.Max(best, at > 0 ? 12 : tag.Length == text.Length ? 46 : 32);
        }
        foreach (var segment in entry.Segments)
        {
            var at = segment.IndexOf(text, StringComparison.Ordinal);
            if (at >= 0) best = MathF.Max(best, at > 0 ? 8 : segment.Length == text.Length ? 38 : 26);
        }
        return best;
    }

    /// <summary>How many letters are wrong, missing, too many or swapped, compared with the start of the name. -1 for too many.</summary>
    static int Misspelled(ReadOnlySpan<char> name, string text)
    {
        var allowed = text.Length >= 7 ? 2 : 1;
        if (name.Length < text.Length - allowed) return -1;
        name = name[..Math.Min(name.Length, text.Length + allowed)];
        Span<int> before = stackalloc int[name.Length + 1], last = stackalloc int[name.Length + 1], row = stackalloc int[name.Length + 1];
        for (var i = 0; i <= name.Length; i++) last[i] = i;
        for (var y = 1; y <= text.Length; y++)
        {
            row[0] = y;
            var least = y;
            for (var x = 1; x <= name.Length; x++)
            {
                var isSame = text[y - 1] == name[x - 1];
                row[x] = Math.Min(Math.Min(last[x], row[x - 1]) + 1, last[x - 1] + (isSame ? 0 : 1));
                if (x > 1 && y > 1 && text[y - 1] == name[x - 2] && text[y - 2] == name[x - 1]) row[x] = Math.Min(row[x], before[x - 2] + 1);
                least = Math.Min(least, row[x]);
            }
            if (least > allowed) return -1;
            var free = before;
            before = last;
            last = row;
            row = free;
        }
        var best = int.MaxValue;
        foreach (var distance in last) best = Math.Min(best, distance); // the rest of the name isn't typed yet
        return best <= allowed ? best : -1;
    }
}
