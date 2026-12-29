using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using VL.Core;
using VL.Lang.Symbols;
using VL.Model;

namespace VL.PowerUps.Summon;

/// <summary>What a node is. A type is a class, record or interface, and the node one of its members. New is everything that is no node, see <see cref="Thing"/>.</summary>
enum NodeKind { All, Starred, Process, Operation, Type, Region, New }

/// <summary>What vvvv calls aspects: how its author marked a node.</summary>
enum Aspect { None, Advanced, Experimental, Obsolete }

/// <summary>One node to choose. Its overloads are one entry.</summary>
sealed class NodeEntry
{
    public INodeDefinitionSymbol Definition { get; }
    public NodeName Id { get; }
    public string Name => Id.Name;
    public string Category => Id.Category;
    /// <summary>Lower case, for the search. The ending in brackets, like (Float32), is not a part of <see cref="BaseLength"/>.</summary>
    public string Lower { get; }
    public int BaseLength { get; }
    public string[] Segments { get; }
    public string[] Tags { get; }
    /// <summary>The library it is from, for example VL.Fuse. The name of the document if it isn't in one.</summary>
    public string Library { get; }
    /// <summary>The first letters of the words: ks for KeyboardState.</summary>
    public string Initials { get; }
    /// <summary>Where the words start.</summary>
    public ulong Starts { get; }
    /// <summary>vvvv hides all but None at first.</summary>
    public Aspect Aspect { get; }
    public bool IsAside => Aspect != Aspect.None;
    /// <summary>Only for the document it is in, and its friends.</summary>
    public bool IsInternal { get; }
    public bool IsFavorite { get; }
    public int Variants { get; }
    public NodeKind Kind { get; }

    NodeEntry(NodeEntry other, int variants)
    {
        (Definition, Id, Lower, BaseLength, Segments, Tags) = (other.Definition, other.Id, other.Lower, other.BaseLength, other.Segments, other.Tags);
        (Library, Kind) = (other.Library, other.Kind);
        (Initials, Starts, Aspect, IsInternal, IsFavorite, Variants) = (other.Initials, other.Starts, other.Aspect, other.IsInternal, other.IsFavorite, variants);
    }

    public NodeEntry(INodeDefinitionSymbol definition, string category, string library)
    {
        Library = library;
        Definition = definition;
        Id = new(definition.Name.ToString(), category);
        Lower = Name.ToLowerInvariant();
        var bracket = Lower.IndexOf(" (", StringComparison.Ordinal);
        BaseLength = bracket > 0 ? bracket : Lower.Length;
        Segments = category.ToLowerInvariant().Split('.');
        Tags = definition.Tags.IsDefaultOrEmpty ? [] : definition.Tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.ToLowerInvariant()).ToArray();
        var initials = "";
        for (var i = 0; i < Math.Min(BaseLength, 64); i++)
        {
            if (!char.IsLetterOrDigit(Name[i])) continue;
            // KeyboardState, S+H, From Radians, HSVToRGB, Vector2
            var isStart = i == 0 || !char.IsLetterOrDigit(Name[i - 1]) || char.IsUpper(Name[i]) && (!char.IsUpper(Name[i - 1]) || i + 1 < BaseLength && char.IsLower(Name[i + 1]))
                || char.IsDigit(Name[i]) && !char.IsDigit(Name[i - 1]);
            if (!isStart) continue;
            Starts |= 1ul << i;
            initials += Lower[i];
        }
        Initials = initials;
        var smell = definition.Smell;
        Aspect = smell.IsLegacy() ? Aspect.Obsolete : smell.IsExperimental() ? Aspect.Experimental : smell.IsAdvanced() ? Aspect.Advanced : Aspect.None;
        IsInternal = smell.IsInternal();
        IsFavorite = definition.FavorInNodeBrowser;
        Variants = 1;
        Kind = definition.ApplicationKinds.Any(k => k.IsAnyRegion()) ? NodeKind.Region
            : definition.ApplicationKinds.Any(k => k.IsAnyProcessApp()) ? NodeKind.Process
            : definition.ContainingType?.Name.ToString() is { } type && !type.StartsWith('_') && !type.StartsWith("IAdaptive") ? NodeKind.Type // that's only where vvvv keeps loose ones, like +
            : NodeKind.Operation;
    }

    // Read when someone looks for a type for the first time
    string? _takes, _gives;
    /// <summary>The types of its inputs, in lower case, each one with a | in front.</summary>
    public string Takes => _takes ??= TypesOf(Definition.Inputs);
    public string Gives => _gives ??= TypesOf(Definition.Outputs);

    static string TypesOf(ImmutableArray<IPinDefinitionSymbol> pins)
    {
        var types = "";
        foreach (var pin in pins.Where(Spot.IsShown))
        {
            var name = SummonPowerUp.NameOf(pin.Type);
            var only = WithoutContent(name);
            TypeNames.TryAdd(only.ToLowerInvariant(), only);
            types += "|" + name;
        }
        return types.ToLowerInvariant();
    }

    /// <summary>How the types are really written.</summary>
    internal static readonly ConcurrentDictionary<string, string> TypeNames = new();
    internal static string WithoutContent(string type) => type.IndexOf('<') is > 0 and var end ? type[..end] : type;

    public NodeEntry With(int variants) => new(this, variants);
}

enum FilterSort { Place, Takes, Gives, Star }

/// <summary>Only what is in a library, in a category and those below it, or in both. Or what has a pin of a type, or a star.</summary>
readonly record struct Filter(string Library, string Category)
{
    public int Count { get; init; }
    public FilterSort Sort { get; init; }

    readonly string? _type, _key;
    /// <summary>Without what is in it: Spread for a Spread&lt;Float32&gt;.</summary>
    public string? Type
    {
        get => _type;
        init => (_type, _key) = (value, value == null ? null : "|" + value.ToLowerInvariant());
    }

    public static Filter ForType(bool isInput, string type) => new("", "") { Sort = isInput ? FilterSort.Takes : FilterSort.Gives, Type = type };
    public static Filter Star => new("", "") { Sort = FilterSort.Star };

    public bool IsPlace => Sort == FilterSort.Place;
    public bool IsLibrary => IsPlace && Category.Length == 0;
    public string Name => Sort switch { FilterSort.Takes => $"< {Type}", FilterSort.Gives => $"> {Type}", FilterSort.Star => "Favorites", _ => Category.Length == 0 ? Library : Category };
    /// <summary>As part of a sentence.</summary>
    public string What => Sort switch { FilterSort.Takes => $"what takes {Type}", FilterSort.Gives => $"what gives {Type}", FilterSort.Star => "your favorites", _ => Name };

    /// <summary>Whether it has a star, only the <see cref="Shelf"/> knows.</summary>
    public bool Has(NodeEntry entry) => Sort switch
    {
        FilterSort.Place => (Library.Length == 0 || entry.Library == Library) && IsBelow(entry.Category),
        FilterSort.Takes => HasType(entry.Takes),
        FilterSort.Gives => HasType(entry.Gives),
        _ => true
    };

    bool HasType(string types)
    {
        for (var at = types.IndexOf(_key!, StringComparison.Ordinal); at >= 0; at = types.IndexOf(_key!, at + 1, StringComparison.Ordinal))
            if (at + _key!.Length == types.Length || types[at + _key.Length] is '|' or '<') return true;
        return false;
    }

    public bool Contains(Filter other) => IsPlace && other.IsPlace && (Library.Length == 0 || other.Library == Library) && IsBelow(other.Category);

    bool IsBelow(string category) => Category.Length == 0
        || category.StartsWith(Category, StringComparison.Ordinal) && (category.Length == Category.Length || category[Category.Length] == '.');

    public bool Equals(Filter other) => Sort == other.Sort && Library == other.Library && Category == other.Category && _key == other._key;
    public override int GetHashCode() => HashCode.Combine(Sort, Library, Category, _key);
}

/// <summary>
/// All nodes a document can use, prepared for searching. What comes from a library is read once and kept as long as vvvv keeps the library,
/// so after an edit only the document itself is read again.
/// </summary>
sealed class NodeIndex
{
    static readonly ConditionalWeakTable<ISymbolSource, NodeEntry[]> s_sources = new();
    static NodeIndex? s_latest;

    public static void Forget()
    {
        s_latest = null;
        s_sources.Clear();
    }

    readonly Dictionary<NodeName, NodeEntry> _byName = new();
    readonly WeakReference<ISymbolSource>[] _from;
    readonly bool[] _friends;

    public NodeEntry[] Entries { get; }

    Filter[]? _filters;

    /// <summary>All libraries and categories one can stay in. The large ones first.</summary>
    public IReadOnlyList<Filter> Filters => _filters ??= Entries.Where(e => !e.IsAside).SelectMany(e => Parents(e.Category).Select(c => new Filter("", c)).Prepend(new Filter(e.Library, "")))
        .GroupBy(f => f).OrderByDescending(g => g.Key.IsLibrary).ThenByDescending(g => g.Count()).Select(g => g.Key with { Count = g.Count() }).ToArray();

    Filter[]? _taken, _given;
    /// <summary>All types nodes take or give, the usual ones first. Only read when someone types &lt; or &gt;.</summary>
    public IReadOnlyList<Filter> Types(bool isInput) => isInput ? _taken ??= ReadTypes(true) : _given ??= ReadTypes(false);

    Filter[] ReadTypes(bool isInput) => Entries.Where(e => !e.IsAside)
        .SelectMany(e => (isInput ? e.Takes : e.Gives).Split('|', StringSplitOptions.RemoveEmptyEntries).Select(NodeEntry.WithoutContent).Distinct())
        .Where(t => t != "any").GroupBy(t => t).OrderByDescending(g => g.Count())
        .Select(g => Filter.ForType(isInput, NodeEntry.TypeNames.GetValueOrDefault(g.Key, g.Key)) with { Count = g.Count() }).ToArray();

    int[]? _aspects;
    /// <summary>How many there are of each <see cref="Aspect"/>.</summary>
    public int[] Aspects
    {
        get
        {
            if (_aspects != null) return _aspects;
            var counts = new int[Enum.GetValues<Aspect>().Length];
            foreach (var entry in Entries) counts[(int)entry.Aspect]++;
            return _aspects = counts;
        }
    }

    static IEnumerable<string> Parents(string category)
    {
        for (var at = category.IndexOf('.'); at > 0; at = category.IndexOf('.', at + 1)) yield return category[..at];
        if (category.Length > 0) yield return category;
    }

    public NodeEntry? Find(NodeName name) => _byName.GetValueOrDefault(name);

    /// <summary>Can be called on any thread.</summary>
    public static NodeIndex Of(Scope scope)
    {
        // Assemblies nobody made for vvvv are left out, as in vvvv's node browser
        var sources = scope.Layers.Where(l => !l.IsExtended).SelectMany(l => l.Entries).Where(e => !e.IsForeign && !e.SymbolSource.IsForeign)
            .GroupBy(e => e.SymbolSource, ReferenceEqualityComparer.Instance).Select(g => (Source: (ISymbolSource)g.Key!, IsFriend: g.Any(e => e.IsFriend))).ToList();
        if (s_latest is { } latest && latest.IsFrom(sources)) return latest;
        return s_latest = new NodeIndex(sources);
    }

    bool IsFrom(List<(ISymbolSource Source, bool IsFriend)> sources)
    {
        if (sources.Count != _from.Length) return false;
        for (var i = 0; i < _from.Length; i++)
            if (!_from[i].TryGetTarget(out var source) || !ReferenceEquals(source, sources[i].Source) || _friends[i] != sources[i].IsFriend) return false;
        return true;
    }

    NodeIndex(List<(ISymbolSource Source, bool IsFriend)> sources)
    {
        _from = sources.Select(s => new WeakReference<ISymbolSource>(s.Source)).ToArray();
        _friends = sources.Select(s => s.IsFriend).ToArray();
        foreach (var (source, isFriend) in sources)
            foreach (var entry in s_sources.GetValue(source, Read))
            {
                if (entry.IsInternal && !isFriend) continue;
                // The one that isn't hidden stands for all of them
                _byName[entry.Id] = !_byName.TryGetValue(entry.Id, out var known) ? entry
                    : (known.IsAside && !entry.IsAside ? entry : known).With(known.Variants + entry.Variants);
            }
        Entries = _byName.Values.ToArray();
    }

    static NodeEntry[] Read(ISymbolSource source)
    {
        var entries = new List<NodeEntry>();
        var library = source.Package?.Id is { Length: > 0 } package ? package : Path.GetFileNameWithoutExtension(source.FileNameWithExtension ?? "");
        foreach (var symbols in source.DefinedSymbols)
            foreach (var symbol in symbols)
            {
                if (symbol is not INodeDefinitionSymbol definition || symbol.Smell.IsHidden() || symbol.Smell.IsForeign()) continue;
                if (definition.ApplicationKinds.IsDefaultOrEmpty || definition.ParentCategory.Category?.FullName is not { } category) continue;
                if (category.EndsWith("AssemblyProcessedAttribute", StringComparison.Ordinal)) continue; // Stride's mark in each library, no node
                entries.Add(new NodeEntry(definition, category, library));
            }
        return entries.ToArray();
    }
}
