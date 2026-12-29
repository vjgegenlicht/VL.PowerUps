using System.Drawing;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

enum SpotKind
{
    /// <summary>On its own.</summary>
    Free,
    /// <summary>A link from an output goes to it.</summary>
    After,
    /// <summary>A link goes from it to an input.</summary>
    Before,
    /// <summary>In the middle of a link.</summary>
    Between,
    /// <summary>Takes the place of a node, and its links.</summary>
    Instead
}

/// <summary>Where the new node goes, and so what it has to fit to.</summary>
sealed class Spot
{
    public SpotKind Kind { get; private init; }
    /// <summary>What the link comes from.</summary>
    public DataHub? Source { get; private init; }
    /// <summary>What the link goes to.</summary>
    public DataHub? Sink { get; private init; }
    public Link? Link { get; private init; }
    public Node? Node { get; private init; }
    /// <summary>For the user, like "after LFO". Empty for a free one.</summary>
    public string Label { get; private init; } = "";

    // Many nodes have pins of the same type, and to compare types takes longer than all the rest
    readonly Dictionary<ITypeSymbol, bool> _takes = new(), _gives = new();
    readonly Dictionary<NodeEntry, (string? Input, string? Output)?> _known = new();

    readonly Dictionary<NodeName, string> _usual = new(); // the input the link usually goes to

    /// <summary>What usually comes after it, the most frequent first. Only before anything else is asked.</summary>
    public void Expect(IEnumerable<Move> moves)
    {
        foreach (var move in moves) _usual.TryAdd(move.Node, move.Input);
    }

    public static readonly Spot Free = new();
    public static Spot After(DataHub source) => new() { Kind = SpotKind.After, Source = source, Label = $"after {NameOf(source)}" };
    public static Spot Before(DataHub sink) => new() { Kind = SpotKind.Before, Sink = sink, Label = $"before {NameOf(sink)}" };
    public static Spot Between(Link link) => new() { Kind = SpotKind.Between, Link = link, Source = link.Source, Sink = link.Sink, Label = $"{NameOf(link.Source)} \u2192 {NameOf(link.Sink)}" };
    public static Spot Instead(Node node) => new() { Kind = SpotKind.Instead, Node = node, Label = $"instead of {node.Name}" };

    static string NameOf(DataHub hub) => hub is Pin { ParentNode: { IsAnyDefinition: false } node } pin ? node.Pins.Count(p => p.IsInput == pin.IsInput) > 1 ? $"{node.Name} \u203a {pin.Name}" : node.Name.ToString()
        : hub is Pad { Comment: { Length: > 0 } comment } ? comment : hub.Name is { Length: > 0 } name ? name : hub is Pad { ShowValueBox: true } ? "IO box" : hub is Pad ? "pad" : "link";

    /// <summary>What is under the mouse: a node, a link, or nothing.</summary>
    public static Spot At(ActivePatch active, Canvas canvas, PointF place)
    {
        if (ElementAt(canvas, place) is { } element) return element is Node node ? Instead(node) : Free;
        // Like vvvv: links are easier to hit when zoomed out
        var reach = 5 / active.View.ZoomFactor;
        var (nearest, best) = ((Link?)null, reach);
        foreach (var (link, line) in active.Links)
        {
            PointF? last = null;
            foreach (var point in line.Points)
            {
                if (last is { } from && Distance(place, from, point) is var distance && distance < best) (nearest, best) = (link, distance);
                last = point;
            }
        }
        return nearest != null ? Between(nearest) : Free;
    }

    /// <summary>The node, IO box, pin or comment there. A region counts only at its bars, inside it is a place like the patch.</summary>
    public static Element? ElementAt(Canvas canvas, PointF place)
    {
        const float Bar = 9;
        foreach (var element in Minimap.PatchShapes.SourceOf(canvas).GetVisibleDescendents())
        {
            if (element is not (Node { IsApp: false } or Pad or ControlPoint { IsProxy: true }) || element.Identity == canvas.ParentDefinition?.Identity) continue;
            var (at, size) = (((IPositionAndSizeable)element).Position, ((IPositionAndSizeable)element).Bounds.Size);
            var (x, y) = (place.X - at.X, place.Y - at.Y);
            if (element is ControlPoint) (x, y) = (x + size.Width / 2, y + size.Height / 2);
            if (x < 0 || y < 0 || x > size.Width || y > size.Height) continue;
            if (element is Node { IsAnyDefinition: false } region && region.Patches.Any() && y > Bar && y < size.Height - Bar) continue;
            return element;
        }
        return null;
    }

    static float Distance(PointF point, PointF a, PointF b)
    {
        var (x, y) = (b.X - a.X, b.Y - a.Y);
        var length = x * x + y * y;
        var at = length == 0 ? 0 : Math.Clamp(((point.X - a.X) * x + (point.Y - a.Y) * y) / length, 0, 1);
        return MathF.Sqrt(MathF.Pow(point.X - a.X - at * x, 2) + MathF.Pow(point.Y - a.Y - at * y, 2));
    }

    /// <summary>The same in another version of the document. Null if it isn't there any more.</summary>
    public Spot? In(Solution solution)
    {
        switch (Kind)
        {
            case SpotKind.After:
                if (solution.GetNewElement(Source!) is not { } source) return null;
                var after = After(source);
                foreach (var (next, input) in _usual) after._usual[next] = input;
                return after;
            case SpotKind.Before: return solution.GetNewElement(Sink!) is { } sink ? Before(sink) : null;
            case SpotKind.Between: return solution.GetNewElement(Link!) is { } link ? Between(link) : null;
            case SpotKind.Instead: return solution.GetNewElement(Node!) is { } node ? Instead(node) : null;
            default: return this;
        }
    }

    public static bool IsShown(IPinDefinitionSymbol pin) => pin.Visibility == PinVisibility.Visible && pin.Name != "Node Context";

    /// <summary>The pins the links go to. Null if the node doesn't fit.</summary>
    public (string? Input, string? Output)? PinsFor(NodeEntry entry)
    {
        if (Kind is SpotKind.Free or SpotKind.Instead) return (null, null);
        if (_known.TryGetValue(entry, out var known)) return known;
        return _known[entry] = PinsFor(entry.Definition, entry.Kind == NodeKind.Region);
    }

    public (string? Input, string? Output)? PinsFor(INodeDefinitionSymbol definition, bool isRegion)
    {
        // The usual one first, then the one with the same name, like Layer to Layer
        var usual = _usual.Count == 0 ? null : _usual.GetValueOrDefault(new(definition.Name.ToString(), definition.ParentCategory.Category.FullName));
        var input = Source == null ? null : definition.Inputs.Where(IsShown).OrderByDescending(i => i.Name == usual).ThenByDescending(i => i.Name == Source.Name).FirstOrDefault(TakesSource)?.Name;
        var output = Sink == null ? null : definition.Outputs.Where(IsShown).OrderByDescending(o => o.Name == Sink.Name).FirstOrDefault(GivesSink)?.Name;
        if (!isRegion && (Source != null && input == null || Sink != null && output == null)) return null;
        return (input, output); // a link can enter a region anywhere
    }

    /// <summary>What an IO box at the link has to be. Null if it can be anything.</summary>
    public IConcreteTypeSymbol? LinkType
    {
        get
        {
            var type = Source != null ? Source.DataHubSymbol()?.SourceType : Sink?.DataHubSymbol()?.SinkType;
            if (type != null && type.IsMonadicType(out var inner)) type = inner;
            return type is IConcreteTypeSymbol concrete && !concrete.IsObject() ? concrete : null;
        }
    }

    public bool Accepts(IPinDefinitionSymbol pin) => Source != null ? TakesSource(pin) : GivesSink(pin);

    bool TakesSource(IPinDefinitionSymbol input)
    {
        if (Source!.DataHubSymbol() is not { SourceType: { } source } symbol || input.Type is not { } sink) return input.Name == Source!.Name; // vvvv doesn't know yet
        if (_takes.TryGetValue(sink, out var fits)) return fits;
        return _takes[sink] = source.Equals(sink) || source.CanConnectToSink(sink, allowAdditionalConstraints: true, (symbol.SymbolSource as DocSymbols)?.DefaultScope);
    }

    bool GivesSink(IPinDefinitionSymbol output)
    {
        if (Sink!.DataHubSymbol() is not { SinkType: { } sink } symbol || output.Type is not { } source) return output.Name == Sink!.Name;
        if (_gives.TryGetValue(source, out var fits)) return fits;
        return _gives[source] = source.Equals(sink) || source.CanConnectToSink(sink, allowAdditionalConstraints: true, (symbol.SymbolSource as DocSymbols)?.DefaultScope);
    }
}
