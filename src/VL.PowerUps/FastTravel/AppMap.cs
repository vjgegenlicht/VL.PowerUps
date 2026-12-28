using System.Collections.Immutable;
using System.Diagnostics;
using VL.Core;
using VL.Lang;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;
using Message = VL.Lang.Message;

namespace VL.PowerUps.FastTravel;

/// <summary>A process node in a patch that has a patch itself.</summary>
/// <param name="Id">The node. For an application its process definition, that is what vvvv starts its paths with.</param>
/// <param name="Target">The definition with the patch one gets into.</param>
/// <param name="Kind">What it is, if there is nothing to get into: it only exists as the result of a search.</param>
readonly record struct PlacedNode(UniqueId Id, string Name, UniqueId Target, ThingKind Kind = ThingKind.Patch);

enum ThingKind { Patch, Node, Pad, IOBox, Comment }

/// <summary>What is needed to know of a definition. It exists once, no matter how often the definition is used.</summary>
sealed class PatchInfo(Document document, Canvas canvas, Compound source, List<PlacedNode> nodes, bool isComplete)
{
    public Document Document { get; private set; } = document;
    public Canvas Canvas { get; private set; } = canvas;
    public Compound Source { get; private set; } = source;
    /// <summary>In alphabetical order, those with the same name in reading order.</summary>
    public List<PlacedNode> Nodes => nodes;
    /// <summary>False if vvvv didn't know yet what some nodes are.</summary>
    public bool IsComplete => isComplete;

    /// <summary>Everything else in the patch that has a name or a text. Found out when somebody searches for the first time.</summary>
    public List<PlacedNode> Things => _things ??= FindThings();
    List<PlacedNode>? _things;

    List<PlacedNode> FindThings()
    {
        var known = nodes.Select(n => n.Id).ToHashSet();
        var things = new List<PlacedNode>();
        var stack = new Stack<Compound>();
        stack.Push(Source);
        while (stack.TryPop(out var compound))
            foreach (var child in compound.Children)
            {
                if (child is Pad pad)
                {
                    var isText = pad.IsComment || pad.IsHyperLink;
                    var name = isText ? pad.Comment : pad.Name;
                    if (string.IsNullOrWhiteSpace(name)) name = pad.IsIOBox ? pad.SerializedValue?.ToString() : pad.Comment;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    name = name.ReplaceLineEndings(" ").Trim();
                    things.Add(new PlacedNode(pad.UniqueId, name.Length > 80 ? name[..80] + "\u2026" : name, default, isText ? ThingKind.Comment : pad.IsIOBox ? ThingKind.IOBox : ThingKind.Pad));
                }
                if (child is not Compound inner || child is Node { IsAnyDefinition: true } and not ProcessDefinition) continue;
                stack.Push(inner);
                if (child is Node { IsAnyDefinition: false } node && !known.Contains(node.UniqueId) && node.Name.ToString() is { Length: > 0 } text)
                    things.Add(new PlacedNode(node.UniqueId, text, default, ThingKind.Node));
            }
        return things;
    }

    /// <summary>All process nodes with a patch in here at any depth, each instance counted. Null until everything was looked at.</summary>
    public double? CountBelow { get; set; }
    /// <summary>How many of them have nothing inside, so how many lines a list of them needs. At least 1.</summary>
    public double Leaves { get; set; } = 1;
    /// <summary>Something in here, at any depth, has an error.</summary>
    public bool HasError { get; set; }

    /// <summary>The same patch in a newer version of the document. Without this the old version would stay in memory.</summary>
    public void Renew(Document document, Canvas canvas, Compound source) => (Document, Canvas, Source) = (document, canvas, source);
}

/// <summary>A process node of a running application, reached on a certain way from its root.</summary>
sealed class Place(PlacedNode node, Place? parent)
{
    public PlacedNode Node => node;
    public Place? Parent => parent;
    public Place Root => parent?.Root ?? this;

    /// <summary>From the root to here.</summary>
    public List<Place> Way
    {
        get
        {
            var way = new List<Place>();
            for (var place = this; place != null; place = place.Parent) way.Add(place);
            way.Reverse();
            return way;
        }
    }

    /// <summary>What vvvv calls the node path: tells the instances of a definition apart.</summary>
    public ImmutableStack<UniqueId> Path => (parent?.Path ?? []).Push(node.Id);

    public bool IsSame(Place? other)
    {
        for (var place = this; ; place = place.Parent!, other = other.Parent)
        {
            if (ReferenceEquals(place, other)) return true;
            if (place == null || other == null || place.Node.Id != other.Node.Id) return false;
        }
    }
}

/// <summary>
/// Knows which process nodes are in which patch, from the running applications down.
/// It works with definitions, not with instances: a definition that is used a thousand times is looked at once. So its cost depends on how much
/// was patched, not on how deep or how often that is nested. After a change only the changed patches are looked at again.
/// </summary>
sealed class AppMap
{
    readonly Dictionary<UniqueId, PatchInfo?> _patches = new();
    readonly HashSet<UniqueId> _checked = new(); // those that are up to date
    readonly HashSet<UniqueId> _reached = new();
    readonly Stack<UniqueId> _pending = new();
    readonly List<UniqueId> _order = new(); // definitions before those they are used in
    ImmutableArray<UniqueId> _instances = [];
    ImmutableArray<Message> _runtimeMessages = [];
    Solution? _solution;
    object? _compilation;

    public List<PlacedNode> Roots { get; private set; } = new();
    /// <summary>Changes with everything that can be seen on the map.</summary>
    public int Version { get; private set; }
    /// <summary>All patches of the applications were looked at.</summary>
    public bool IsComplete { get; private set; }
    public int PatchCount => _reached.Count;
    public double PlaceCount => Roots.Sum(r => 1 + (Known(r.Target)?.CountBelow ?? 0));

    /// <summary>Looks for changes and works on them, but not longer than given. Returns true if there is something new.</summary>
    public bool Update(TimeSpan budget)
    {
        if (VLSession.Instance is not { CurrentSolution: { } solution } session) return false;
        var before = Version;
        ImmutableArray<UniqueId> instances = session.UserRuntime?.ImplicitEntryPointInstances.Select(i => i.NodeId).ToImmutableArray() ?? [];
        if (solution != _solution || !ReferenceEquals(solution.Compilation, _compilation) || !instances.SequenceEqual(_instances))
        {
            // vvvv finds out what nodes are after the solution changed. Only then the unknown ones can be known.
            if (!ReferenceEquals(solution.Compilation, _compilation))
                foreach (var (id, _) in _patches.Where(p => p.Value is not { IsComplete: true } patch || patch.Nodes.Any(n => _patches.GetValueOrDefault(n.Target) == null)).ToList())
                    _patches.Remove(id);
            (_solution, _compilation, _instances) = (solution, solution.Compilation, instances);
            Roots = FindRoots(session, solution);
            _checked.Clear();
            _reached.Clear();
            _pending.Clear();
            foreach (var root in Roots) if (_reached.Add(root.Target)) _pending.Push(root.Target);
            IsComplete = false;
            Version++;
        }
        if (!IsComplete)
        {
            var start = Stopwatch.GetTimestamp();
            while (_pending.TryPop(out var id))
            {
                if (Get(id) is { } patch)
                    foreach (var node in patch.Nodes)
                        if (_reached.Add(node.Target)) _pending.Push(node.Target);
                if (_pending.Count > 0 && Stopwatch.GetElapsedTime(start) > budget) return true;
            }
            foreach (var id in _patches.Keys.Where(id => !_reached.Contains(id)).ToList()) _patches.Remove(id);
            IsComplete = true;
            Summarize();
            Version++;
        }
        else if ((session.UserRuntime?.RuntimeMessages ?? []) != _runtimeMessages) Summarize();
        return Version != before;
    }

    /// <summary>The applications that run. If none does, those of the open documents.</summary>
    List<PlacedNode> FindRoots(VLSession session, Solution solution)
    {
        var apps = _instances.Select(solution.GetDescendent).OfType<ProcessDefinition>().ToList();
        if (apps.Count == 0)
            apps = session.RootDocuments.Where(d => d?.Patch != null)
                .SelectMany(d => d.Patch.Children.OfType<Node>().Where(n => n.IsApp))
                .SelectMany(n => n.GetDescendents(c => c is not Node { IsAnyDefinition: true }).OfType<ProcessDefinition>().Take(1)).ToList();
        return apps.Where(a => a.ParentDefinition != null)
            .Select(a => new PlacedNode(a.UniqueId, Path.GetFileNameWithoutExtension(a.Document.FilePath), a.ParentDefinition.UniqueId))
            .DistinctBy(p => p.Id).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>What was found out about a definition so far.</summary>
    public PatchInfo? Known(UniqueId definition) => definition == default ? null : _patches.GetValueOrDefault(definition);

    /// <summary>The same, but looks at the patch if that wasn't done yet.</summary>
    public PatchInfo? Get(UniqueId definition)
    {
        if (_solution == null || definition == default) return null;
        if (_checked.Contains(definition)) return _patches.GetValueOrDefault(definition);
        _checked.Add(definition);
        if (_patches.TryGetValue(definition, out var known) && known != null
            && _solution.DocumentMap.TryGetValue(known.Document.FilePath, out var document) && ReferenceEquals(document, known.Document)) return known;
        if (_solution.GetDescendent(definition) is not Node { InnerCanvas: { } canvas } node) return _patches[definition] = null;
        var source = PatchShapes.SourceOf(canvas);
        if (known != null && !source.ChangedSince(known.Source))
        {
            known.Renew(node.Document, canvas, source);
            return known;
        }
        return _patches[definition] = Look(node.Document, canvas, source);
    }

    static PatchInfo Look(Document document, Canvas canvas, Compound source)
    {
        var found = new List<(PlacedNode Node, float X, float Y)>();
        var isComplete = true;
        var stack = new Stack<Compound>();
        stack.Push(source);
        while (stack.TryPop(out var compound))
            foreach (var child in compound.Children)
            {
                // What is defined inside isn't placed inside
                if (child is not Compound inner || child is Node { IsAnyDefinition: true } and not ProcessDefinition) continue;
                stack.Push(inner);
                if (child is not Node { IsAnyProcessApp: true } node) continue;
                if (node.GetSymbol() is not INodeSymbol { NodeDefinition: not null }) isComplete = false;
                else if (node.GetDefiningCanvas()?.ParentDefinition is { } target)
                    found.Add((new PlacedNode(node.UniqueId, node.Name.ToString(), target.UniqueId), node.Bounds.Position.X, node.Bounds.Position.Y));
            }
        return new PatchInfo(document, canvas, source,
            found.OrderBy(f => f.Node.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(f => MathF.Floor(f.Y / 40)).ThenBy(f => f.X).Select(f => f.Node).ToList(), isComplete);
    }

    /// <summary>Counts what is inside each patch and finds out where the errors are.</summary>
    void Summarize()
    {
        if (_solution == null) return;
        _runtimeMessages = VLSession.Instance?.UserRuntime?.RuntimeMessages ?? [];
        SortByUse();
        var broken = FindErrors(_solution);
        foreach (var id in _order)
        {
            if (_patches.GetValueOrDefault(id) is not { } patch) continue;
            var (count, leaves) = (0.0, 0.0);
            patch.HasError = broken.Contains(id);
            foreach (var node in patch.Nodes)
            {
                var inner = _patches.GetValueOrDefault(node.Target);
                count += 1 + (inner?.CountBelow ?? 0);
                leaves += inner?.Leaves ?? 1;
                patch.HasError |= inner?.HasError == true;
            }
            patch.CountBelow = count;
            patch.Leaves = Math.Max(1, leaves);
        }
        Version++;
    }

    void SortByUse()
    {
        _order.Clear();
        var seen = new HashSet<UniqueId>();
        var stack = new Stack<(UniqueId Id, int Next)>();
        foreach (var root in Roots)
        {
            if (!seen.Add(root.Target)) continue;
            stack.Push((root.Target, 0));
            while (stack.TryPop(out var top))
            {
                var nodes = _patches.GetValueOrDefault(top.Id)?.Nodes;
                if (nodes == null || top.Next >= nodes.Count)
                {
                    _order.Add(top.Id);
                    continue;
                }
                stack.Push((top.Id, top.Next + 1));
                if (seen.Add(nodes[top.Next].Target)) stack.Push((nodes[top.Next].Target, 0));
            }
        }
    }

    HashSet<UniqueId> FindErrors(Solution solution)
    {
        var broken = new HashSet<UniqueId>();
        IEnumerable<Message> messages = _runtimeMessages;
        if (solution.Compilation is { DocumentSymbolsMap: not null } compilation)
            foreach (var document in _patches.Values.OfType<PatchInfo>().Select(p => p.Document).Distinct())
                if (compilation.GetDocSymbols(document)?.Messages is { IsDefault: false } own) messages = messages.Concat(own);
        // vvvv has to search for each. With hundreds of errors the first ones have to do.
        foreach (var location in messages.Where(m => m.Severity >= MessageSeverity.Error).Select(m => m.Location).Distinct().Take(200))
            if (solution.GetDescendent(location) is { } element && (element as Node is { IsAnyTypeDefinition: true } node ? node : TypeAround(element)) is { } definition)
                broken.Add(definition.UniqueId);
        return broken;

        static Node? TypeAround(Element element)
        {
            var definition = element.ParentDefinition;
            while (definition is { IsAnyTypeDefinition: false }) definition = definition.ParentDefinition;
            return definition;
        }
    }

    /// <summary>The place vvvv's node path leads to. Null if that doesn't exist (any more).</summary>
    public Place? Find(ImmutableStack<UniqueId> path)
    {
        Place? place = null;
        foreach (var id in path.Reverse())
        {
            var nodes = place == null ? Roots : Get(place.Node.Target)?.Nodes;
            if (nodes?.FindIndex(n => n.Id == id) is not (>= 0 and var i)) return null;
            place = new Place(nodes[i], place);
        }
        return place;
    }

    /// <summary>In how many places of the patches a definition is placed.</summary>
    public int UsesOf(UniqueId definition) => _reached.Sum(id => _patches.GetValueOrDefault(id)?.Nodes.Count(n => n.Target == definition) ?? 0);

    /// <summary>The place closest to a root where this definition is used.</summary>
    public Place? FirstPlaceOf(UniqueId definition)
    {
        var seen = new HashSet<UniqueId>();
        var queue = new Queue<Place>(Roots.Select(r => new Place(r, null)));
        while (queue.TryDequeue(out var place))
        {
            if (place.Node.Target == definition) return place;
            if (!seen.Add(place.Node.Target)) continue;
            foreach (var node in Known(place.Node.Target)?.Nodes ?? []) queue.Enqueue(new Place(node, place));
        }
        return null;
    }

    /// <summary>
    /// Finds places by name. With several words, the last one is the name and the ones before it are on the way: "mixer lfo" finds each LFO in a Mixer.
    /// </summary>
    /// It also finds what one can't get into: nodes, pads, IO boxes and comments, after the patches. A single letter in front asks only for one kind, see <see cref="KindOf"/>.
    /// <param name="scope">Look only inside this place. Null for everywhere.</param>
    public List<Place> Search(string text, Place? scope, int limit)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return new();
        ThingKind? only = words.Length > 1 || text.EndsWith(' ') ? KindOf(words[0]) : null;
        if (only != null) words = words.Length > 1 ? words[1..] : [""]; // only the letter: all of them
        var wantsPatches = only is null or ThingKind.Node;

        // First which definitions have it anywhere inside. Ways that lead nowhere aren't walked, however many there are.
        var leadsThere = new HashSet<UniqueId>();
        foreach (var id in _order)
            if (_patches.GetValueOrDefault(id) is { } patch && (patch.Nodes.Any(n => leadsThere.Contains(n.Target) || wantsPatches && Quality(n.Name, words[^1]) > 0) || patch.Things.Exists(IsWanted))) leadsThere.Add(id);

        var found = new List<(Place Place, int Quality, int Depth)>();
        var things = new List<(Place Place, int Quality, int Depth)>();
        var queue = new Queue<(Place Place, int Words, int Depth)>();
        if (scope != null) queue.Enqueue((scope, 0, 0));
        else foreach (var root in Roots) Visit(new Place(root, null), 0, 0);
        var steps = 0;
        while (found.Count < limit && steps++ < 20000 && queue.TryDequeue(out var next))
            foreach (var node in Known(next.Place.Node.Target)?.Nodes ?? []) Visit(new Place(node, next.Place), next.Words, next.Depth + 1);
        return Sorted(found).Concat(Sorted(things)).Take(limit).ToList();

        static IEnumerable<Place> Sorted(List<(Place Place, int Quality, int Depth)> results) => results.OrderByDescending(f => f.Quality).ThenBy(f => f.Depth).Select(f => f.Place);

        bool IsWanted(PlacedNode thing) => (only == null || only == thing.Kind) && Quality(thing.Name, words[^1]) > 0;

        void Visit(Place place, int matched, int depth)
        {
            if (wantsPatches && matched == words.Length - 1 && Quality(place.Node.Name, words[^1]) is > 0 and var quality) found.Add((place, quality, depth));
            if (matched < words.Length - 1 && Quality(place.Node.Name, words[matched]) > 0) matched++;
            if (!leadsThere.Contains(place.Node.Target) || IsRecursion(place)) return;
            if (matched == words.Length - 1 && things.Count < limit)
                foreach (var thing in Known(place.Node.Target)!.Things)
                    if (IsWanted(thing)) things.Add((new Place(thing, place), Quality(thing.Name, words[^1]), depth + 1));
            queue.Enqueue((place, matched, depth));
        }
    }

    /// <summary>What a letter in front of a search stands for.</summary>
    static ThingKind? KindOf(string word) => word switch
    {
        "n" or "N" => ThingKind.Node,
        "p" or "P" => ThingKind.Pad,
        "i" or "I" => ThingKind.IOBox,
        "c" or "C" => ThingKind.Comment,
        _ => null,
    };

    /// <summary>A definition inside itself. It goes on like that forever.</summary>
    public static bool IsRecursion(Place place)
    {
        for (var outer = place.Parent; outer != null; outer = outer.Parent)
            if (outer.Node.Target == place.Node.Target) return true;
        return false;
    }

    /// <summary>How well a name fits: 4 the same, 3 starts with it, 2 a word in it does ("field" in "NoiseField"), 1 is anywhere in it, 0 not at all.</summary>
    static int Quality(string name, string word)
    {
        if (word.Length == 0) return 1;
        var at = name.IndexOf(word, StringComparison.CurrentCultureIgnoreCase);
        if (at < 0) return 0;
        if (at == 0) return name.Length == word.Length ? 4 : 3;
        for (; at > 0; at = name.IndexOf(word, at + 1, StringComparison.CurrentCultureIgnoreCase))
            if (char.IsUpper(name[at]) || !char.IsLetterOrDigit(name[at - 1])) return 2;
        return 1;
    }
}
