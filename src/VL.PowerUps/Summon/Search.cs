
namespace VL.PowerUps.Summon;

/// <summary>
/// Orders the nodes for a text. First how well the text matches, then what is usual: how often a node is used in the dictionary, how often the user took it here,
/// and what usually comes after the node at hand. Everything it needs is prepared, so one search takes about a millisecond.
/// </summary>
sealed class Search(NodeIndex index, Habits? habits, Usage usage, IReadOnlyDictionary<NodeName, int> after, IReadOnlyList<Filter> filters, Shelf shelf)
{
    const float AsideMalus = 60;
    internal static float PopularityWeight = 4.5f; // tried out with one half of the public patches as dictionary and the other half as test

    public NodeKind Kind { get; set; }

    /// <summary>What the last search found as well, but isn't listed: advanced, experimental and obsolete ones. The best one first.</summary>
    public List<(NodeEntry Entry, float Score)> Aside { get; private set; } = [];

    /// <summary>The words without the types, for example "blur" for "blur &gt;texture".</summary>
    public string Words { get; private set; } = "";

    readonly List<(bool IsInput, string Type)> _types = new();
    bool _isElsewhere;

    /// <summary>The best one first.</summary>
    /// <param name="isElsewhere">Only what the filters leave out.</param>
    public List<(NodeEntry Entry, float Score)> Find(string text, bool isElsewhere = false)
    {
        _isElsewhere = isElsewhere;
        text = Parse(text);
        if (text.Length == 0)
        {
            Aside = [];
            if (_types.Count == 0) return Browse();
            var all = Run(_ => 1).ConvertAll(f => (f.Entry, f.Match, f.Score + (IsExactly(f.Entry) ? 40 : 0))); // Texture before TextureInput
            all.Sort(Compare);
            return Split(all);
        }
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
        found.Sort(Compare);
        return Split(found);

        static int Compare((NodeEntry Entry, float Match, float Score) a, (NodeEntry Entry, float Match, float Score) b) => b.Score != a.Score ? b.Score.CompareTo(a.Score)
            : a.Entry.Name.Length != b.Entry.Name.Length ? a.Entry.Name.Length.CompareTo(b.Entry.Name.Length)
            : string.CompareOrdinal(a.Entry.Name, b.Entry.Name) is not 0 and var order ? order : string.CompareOrdinal(a.Entry.Category, b.Entry.Category);
    }

    /// <summary>Puts those aside that aren't listed. But a name that is typed completely is meant, if there is no other one like it.</summary>
    List<(NodeEntry Entry, float Score)> Split(List<(NodeEntry Entry, float Match, float Score)> found)
    {
        var isMeant = !found.Exists(f => f.Match >= 130 && IsListed(f.Entry));
        List<(NodeEntry, float)> listed = [], aside = [];
        foreach (var (entry, match, score) in found) (IsListed(entry) || isMeant && match >= 130 ? listed : aside).Add((entry, score));
        Aside = aside;
        return listed;
    }

    /// <summary>Also one that is marked as advanced, if the user took it before or gave it a star.</summary>
    bool IsListed(NodeEntry entry) => shelf.Shown[(int)entry.Aspect] || usage.Count(entry.Id) > 0 || shelf.HasStar(entry.Id);

    /// <summary>Takes out the types a node has to take or give: &lt;float and &gt;texture.</summary>
    string Parse(string text)
    {
        _types.Clear();
        text = text.Trim().ToLowerInvariant();
        if (text.AsSpan().IndexOfAny('<', '>') >= 0)
        {
            var rest = new List<string>();
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (word[0] is '<' or '>') _types.Add((word[0] == '<', "|" + word[1..]));
                else rest.Add(word);
            text = string.Join(' ', rest);
        }
        return Words = text;
    }

    /// <summary>Without a text: everything the filters leave, by category and name.</summary>
    List<(NodeEntry, float)> Browse()
    {
        if (filters.Count == 0 && Kind != NodeKind.Starred) return [];
        var all = index.Entries.Where(IsIn).OrderBy(e => e.Category, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToLookup(IsListed);
        Aside = all[false].Select(e => (e, 0f)).ToList();
        return all[true].Select(e => (e, 0f)).ToList();
    }

    /// <summary>One step into a category: the ones below it, and the nodes that are right there. Steps with only one way on are left out.</summary>
    /// <param name="library">The folders stay in it, if there is one.</param>
    public static (List<Filter> Folders, List<NodeEntry> Own, string Category) Level(IReadOnlyCollection<NodeEntry> entries, string library, string category)
    {
        while (true)
        {
            var from = category.Length == 0 ? 0 : category.Length + 1;
            var folders = entries.Where(e => e.Category.Length > category.Length).GroupBy(e => e.Category.IndexOf('.', from) is > 0 and var end ? e.Category[..end] : e.Category)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => new Filter(library, g.Key) { Count = g.Count() }).ToList();
            var own = entries.Where(e => e.Category.Length == category.Length).ToList();
            if (own.Count > 0 || folders.Count != 1) return (folders, own, category);
            category = folders[0].Category;
        }
    }

    /// <summary>One step out of a category. Empty if that was the last one, and null if there was nothing to step out of.</summary>
    public Filter? Up(Filter filter)
    {
        if (filter.IsLibrary) return null;
        var entries = index.Entries.Where(e => IsListed(e) && new Filter(filter.Library, "").Has(e)).ToList();
        var root = filter.Library.Length > 0 ? 0 : 1; // without a library, no category at all is all nodes
        var parts = filter.Category.Split('.');
        for (var count = parts.Length - 1; count >= root; count--)
        {
            var category = string.Join('.', parts[..count]);
            var shown = Shown(category);
            if (shown.StartsWith(filter.Category, StringComparison.Ordinal)) continue; // it would lead right back
            // If the ones above look the same, straight to the highest
            while (count > root && Shown(string.Join('.', parts[..(count - 1)])) == shown) category = string.Join('.', parts[..--count]);
            return new Filter(filter.Library, category);
        }
        return null;

        string Shown(string category) => Level(entries.FindAll(new Filter(filter.Library, category).Has), filter.Library, category).Category;
    }

    /// <summary>What could take the place of a node: its versions, nodes with the same name elsewhere, then its category.</summary>
    public IEnumerable<NodeEntry> Relatives(NodeName node)
    {
        var name = BaseOf(node.Name);
        return index.Entries.Where(e => e.Id != node && IsKind(e) && IsListed(e) && (e.Category == node.Category || BaseOf(e.Name) == name))
            .OrderByDescending(e => (BaseOf(e.Name) == name ? 2 : 0) + (e.Category == node.Category ? 1 : 0)).ThenByDescending(Bonus);

        static string BaseOf(string name) => name.IndexOf(" (", StringComparison.Ordinal) is > 0 and var end ? name[..end] : name;
    }

    bool IsKind(NodeEntry entry) => Kind == NodeKind.All || (Kind == NodeKind.Starred ? shelf.HasStar(entry.Id) : entry.Kind == Kind);

    /// <summary>What the filters leave, if there are any.</summary>
    public bool IsIn(NodeEntry entry)
    {
        if (!IsKind(entry)) return false;
        return filters.Count == 0 || Passes(entry) != _isElsewhere;
    }

    /// <summary>Filters of the same sort add up, those of different sorts narrow it down: in Skia or Fuse, and gives a Layer.</summary>
    bool Passes(NodeEntry entry)
    {
        var (asked, met) = (0, 0);
        foreach (var filter in filters)
        {
            var sort = 1 << (int)filter.Sort;
            asked |= sort;
            if ((met & sort) == 0 && (filter.Sort == FilterSort.Star ? shelf.HasStar(entry.Id) : filter.Has(entry))) met |= sort;
        }
        return asked == met;
    }

    bool IsExactly(NodeEntry entry)
    {
        foreach (var (isInput, type) in _types)
        {
            var all = isInput ? entry.Takes : entry.Gives;
            if (!Is(type) && !Is("|i" + type[1..])) return false;

            bool Is(string name) => all.EndsWith(name, StringComparison.Ordinal) || all.Contains(name + "|", StringComparison.Ordinal);
        }
        return true;
    }

    bool HasTypes(NodeEntry entry)
    {
        foreach (var (isInput, type) in _types)
        {
            var all = isInput ? entry.Takes : entry.Gives;
            if (!all.Contains(type, StringComparison.Ordinal) && (type.Length < 4 || !all.Contains("|i" + type[1..], StringComparison.Ordinal))) return false; // layer is ILayer too
        }
        return true;
    }

    /// <summary>The types that could be meant by the last &lt; or &gt;. Without a name, those that most nodes have.</summary>
    public IEnumerable<Filter> TypesFor()
    {
        if (_types.Count == 0) return [];
        var (isInput, name) = _types[^1];
        name = name[1..];
        var all = index.Types(isInput).Where(f => !filters.Contains(f));
        return name.Length == 0 ? all.Take(6) : all.Select(f => (Filter: f, Match: Rate(f.Type!))).Where(f => f.Match > 0).OrderByDescending(f => f.Match).Select(f => f.Filter).Take(3);

        int Rate(string type) => type.Equals(name, StringComparison.OrdinalIgnoreCase) ? 5
            : type.Equals("I" + name, StringComparison.OrdinalIgnoreCase) ? 4
            : type.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? 3
            : name.Length < 3 ? 0
            : type.StartsWith("I" + name, StringComparison.OrdinalIgnoreCase) ? 2
            : type.Contains(name, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    /// <summary>The libraries and categories the text could mean, at most two.</summary>
    public IEnumerable<Filter> FiltersFor(string text)
    {
        text = text.Trim();
        if (text.Length < 2) return [];
        var words = text.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var found = index.Filters.Where(f => !filters.Contains(f)).Select(f => (Filter: f, Match: Rate(f))).Where(f => f.Match > 0)
            .OrderByDescending(f => f.Match).ThenByDescending(f => f.Filter.IsLibrary).ThenByDescending(f => f.Filter.Count).Select(f => f.Filter).ToList();
        // The category Fuse is about the same as the library VL.Fuse
        found.RemoveAll(f => !f.IsLibrary && found.Exists(l => l.IsLibrary && ("." + l.Name).EndsWith("." + f.Name, StringComparison.OrdinalIgnoreCase)));
        return found.Take(2).Select(Inside);

        // While one is in a library, its folders are meant
        Filter Inside(Filter filter)
        {
            if (filter.IsLibrary || filters.Where(f => f.IsPlace).Take(2).ToList() is not [{ Library: { Length: > 0 } library }]) return filter;
            var inside = filter with { Library = library };
            var count = index.Entries.Count(e => !e.IsAside && inside.Has(e));
            return count > 0 ? inside with { Count = count } : filter;
        }

        int Rate(Filter filter)
        {
            if (filter.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) return 4;
            var last = filter.Name[(filter.Name.LastIndexOf('.') + 1)..];
            if (last.Equals(text, StringComparison.OrdinalIgnoreCase)) return filter.IsLibrary ? 4 : 3;
            if (last.StartsWith(text, StringComparison.OrdinalIgnoreCase)) return 2;
            if (!text.Contains('.')) return 0;
            if (filter.Name.EndsWith("." + text, StringComparison.OrdinalIgnoreCase)) return 3;
            // Some of the way is enough, and the start of each word: dis.comp.ui
            var (steps, at) = (filter.Name.Split('.'), 0);
            foreach (var word in words)
            {
                while (at < steps.Length && !steps[at].StartsWith(word, StringComparison.OrdinalIgnoreCase)) at++;
                if (at++ >= steps.Length) return 0;
            }
            return at == steps.Length ? 2 : 1;
        }
    }

    List<(NodeEntry Entry, float Match, float Score)> Run(Func<NodeEntry, float> match)
    {
        var found = new List<(NodeEntry, float, float)>();
        foreach (var entry in index.Entries)
            if (IsIn(entry) && match(entry) is > 0 and var score && HasTypes(entry)) found.Add((entry, score, score + Bonus(entry)));
        return found;
    }

    public float Bonus(NodeEntry entry)
    {
        var bonus = PopularityWeight * MathF.Log2(1 + (habits?.Popularity(entry.Id) ?? 0)) + MathF.Min(24, 6 * MathF.Log2(1 + usage.Count(entry.Id)));
        if (shelf.HasStar(entry.Id)) bonus += 16;
        if (after.TryGetValue(entry.Id, out var rank)) bonus += 24f / (1 + rank * 0.25f);
        if (entry.IsFavorite) bonus += 20; // vvvv's basics, like ForEach and If. They are in few patches of the dictionary.
        if (entry.Definition.IsAdaptiveLeave) bonus += 3;
        if (entry.IsAside && usage.Count(entry.Id) == 0) bonus -= AsideMalus;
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
