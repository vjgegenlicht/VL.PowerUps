using System.Runtime.CompilerServices;
using VL.Core;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Combo;

namespace VL.PowerUps.Summon;

/// <summary>What a node is. A type is a class, record or interface, and the node one of its members. New is everything that is no node, see <see cref="Thing"/>.</summary>
enum NodeKind { All, Process, Operation, Type, Region, New }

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
    /// <summary>Why vvvv hides it at first: advanced, experimental or obsolete. Null for most.</summary>
    public string? Aside { get; }
    /// <summary>Only for the document it is in, and its friends.</summary>
    public bool IsInternal { get; }
    public bool IsFavorite { get; }
    public int Variants { get; }
    public NodeKind Kind { get; }

    NodeEntry(NodeEntry other, int variants)
    {
        (Definition, Id, Lower, BaseLength, Segments, Tags) = (other.Definition, other.Id, other.Lower, other.BaseLength, other.Segments, other.Tags);
        (Library, Kind) = (other.Library, other.Kind);
        (Initials, Starts, Aside, IsInternal, IsFavorite, Variants) = (other.Initials, other.Starts, other.Aside, other.IsInternal, other.IsFavorite, variants);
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
        Aside = smell.IsLegacy() ? "obsolete" : smell.IsExperimental() ? "experimental" : smell.IsAdvanced() ? "advanced" : null;
        IsInternal = smell.IsInternal();
        IsFavorite = definition.FavorInNodeBrowser;
        Variants = 1;
        Kind = definition.ApplicationKinds.Any(k => k.IsAnyRegion()) ? NodeKind.Region
            : definition.ApplicationKinds.Any(k => k.IsAnyProcessApp()) ? NodeKind.Process
            : definition.ContainingType?.Name.ToString() is { } type && !type.StartsWith('_') && !type.StartsWith("IAdaptive") ? NodeKind.Type // that's only where vvvv keeps loose ones, like +
            : NodeKind.Operation;
    }

    public NodeEntry With(int variants) => new(this, variants);
}

/// <summary>Only what is in a library, or in a category and those below it.</summary>
readonly record struct Filter(bool IsLibrary, string Name)
{
    public int Count { get; init; }

    public bool Has(NodeEntry entry) => IsLibrary ? entry.Library == Name
        : entry.Category.StartsWith(Name, StringComparison.Ordinal) && (entry.Category.Length == Name.Length || entry.Category[Name.Length] == '.');

    public bool Equals(Filter other) => IsLibrary == other.IsLibrary && Name == other.Name;
    public override int GetHashCode() => HashCode.Combine(IsLibrary, Name);
}

/// <summary>
/// All nodes a document can use, prepared for searching. What comes from a library is read once and kept as long as vvvv keeps the library,
/// so after an edit only the document itself is read again.
/// </summary>
sealed class NodeIndex
{
    static readonly ConditionalWeakTable<ISymbolSource, NodeEntry[]> s_sources = new();
    static NodeIndex? s_latest;

    readonly Dictionary<NodeName, NodeEntry> _byName = new();
    readonly WeakReference<ISymbolSource>[] _from;
    readonly bool[] _friends;

    public NodeEntry[] Entries { get; }

    Filter[]? _filters;

    /// <summary>All libraries and categories one can stay in. The large ones first.</summary>
    public IReadOnlyList<Filter> Filters => _filters ??= Entries.Where(e => e.Aside == null).SelectMany(e => Parents(e.Category).Select(c => new Filter(false, c)).Prepend(new Filter(true, e.Library)))
        .GroupBy(f => f).OrderByDescending(g => g.Key.IsLibrary).ThenByDescending(g => g.Count()).Select(g => g.Key with { Count = g.Count() }).ToArray();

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
                    : (known.Aside != null && entry.Aside == null ? entry : known).With(known.Variants + entry.Variants);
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
