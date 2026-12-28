using Stride.Core.Mathematics;
using VL.Core;
using VL.Lang.Symbols;
using VL.Model;

namespace VL.PowerUps.LinkPortal;

/// <summary>A node the link went into.</summary>
/// <param name="Node">The node in the outer patch.</param>
/// <param name="Definition">What is inside.</param>
/// <param name="Pin">The unconnected pin it went through, or null to make a new one.</param>
readonly record struct Door(Node Node, Node Definition, string? Pin);

/// <summary>Connects two pins that are in different patches: makes the pins on the way and an ordinary link in each patch.</summary>
static class Wiring
{
    /// <param name="Solution">With all changes. Nothing is current yet.</param>
    /// <param name="Made">For each patch, from the start to the target: what is new in there.</param>
    public sealed record Result(Solution Solution, List<(Canvas Canvas, List<ElementId> Elements)> Made);

    /// <summary>The operation new pins belong to.</summary>
    public static Patch? OperationOf(Node definition)
    {
        var patches = definition.Patches.SelectMany(p => p.SubPatches).Concat(definition.Patches).Where(p => p.PatchTopo == PatchTopology.Sub).ToList();
        return patches.Find(p => p.Name == "Update") ?? patches.Find(p => p.Name != "Create");
    }

    /// <summary>Where the pins of a definition with that name appear in its patch.</summary>
    public static ControlPoint? PointOf(Node definition, string pin, bool isInput) => definition.Patches.SelectMany(p => p.SubPatches)
        .SelectMany(p => p.Pins).FirstOrDefault(p => p.IsInput == isInput && p.Name == pin)?.Proxy as ControlPoint;

    /// <param name="start">In the outermost patch.</param>
    /// <param name="target">In the innermost patch.</param>
    /// <param name="isInput">Whether the data goes in. If not, it comes from the target out to the start.</param>
    /// <param name="type">What the link carries.</param>
    public static Result Connect(Solution solution, DataHub start, IReadOnlyList<Door> doors, DataHub target, bool isInput, ITypeSymbol? type)
    {
        // A target with a type of its own tells it to the new pins. One that takes anything doesn't.
        var symbol = target.DataHubSymbol();
        if (IsKnown(isInput ? symbol?.SinkType : symbol?.SourceType)) type = null;
        return Connect(solution, start, doors, solution.GetNewElement(target), NameFor(target, start, isInput), isInput, type, [], doors.Count - 1);
    }

    /// <summary>The same without a target: the innermost patch gets a new pin at that place, and a pad below (or above) it if wanted.</summary>
    public static Result ConnectNew(Solution solution, DataHub start, IReadOnlyList<Door> doors, PointF at, bool withPad, bool isInput, ITypeSymbol? type)
    {
        var place = new Point2((int)MathF.Round(at.X), (int)MathF.Round(at.Y));
        var door = doors[^1];
        var definition = solution.GetNewElement(door.Definition);
        var elements = new List<ElementId>();
        string name;
        ControlPoint point;
        if (door.Pin is { } existing) // the pin the link came in through is there already
        {
            name = existing;
            point = PointOf(definition, existing, isInput) ?? throw new InvalidOperationException($"The pin {existing} isn't there any more.");
        }
        else (name, point) = AddPin(ref solution, definition, NameFor(start, start, isInput), place, isInput, type, elements);
        if (withPad)
        {
            var pad = OperationOf(solution.GetNewElement(definition))!.AddPad(door.Pin != null ? place : new Point2(place.X, place.Y + (isInput ? 40 : -40)), solution.GetNewElement(definition).InnerCanvas);
            solution = pad.Solution;
            elements.Add(pad.Identity);
            elements.Add(Link(ref solution, point, pad, isInput));
        }
        var made = new List<(Canvas, List<ElementId>)>();
        if (elements.Count > 0) made.Add((definition.InnerCanvas, elements));
        var pin = solution.GetNewElement(door.Node).GetOrAddPin(name, isInput);
        return Connect(pin.Solution, start, doors, pin, name, isInput, type, made, doors.Count - 2);
    }

    /// <summary>Makes a pin of the definition, named like this or with a number.</summary>
    /// <param name="type">Written on the pin like vvvv does it. Without one, vvvv finds out from what the pin is connected to inside.</param>
    static (string, ControlPoint) AddPin(ref Solution solution, Node definition, string name, Point2 place, bool isInput, ITypeSymbol? type, List<ElementId> elements)
    {
        name = FreeName(definition, name, isInput);
        var operation = OperationOf(definition)!;
        var point = operation.AddPinAndProxy(name, isInput, place);
        if (IsKnown(type) && type!.ToTypeReference(operation.GetResolver(), null, expandConstraints: true) is TypeReference reference) point = point.WithTypeAnnotation(reference);
        solution = point.Solution;
        elements.Add(point.Identity);
        elements.AddRange(solution.GetNewElement(definition).Patches.SelectMany(p => p.SubPatches).SelectMany(p => p.Pins)
            .Where(p => p.IsInput == isInput && p.Name == name).Select(p => (ElementId)p.Identity));
        return (name, point);
    }

    static bool IsKnown(ITypeSymbol? type) => type is IConcreteTypeSymbol concrete && concrete.Arguments.All(IsKnown);

    /// <param name="end">What to connect to, inside of the last door.</param>
    /// <param name="made">What was made already.</param>
    /// <param name="last">The innermost door that is left.</param>
    static Result Connect(Solution solution, DataHub start, IReadOnlyList<Door> doors, DataHub end, string name, bool isInput, ITypeSymbol? type, List<(Canvas, List<ElementId>)> made, int last)
    {
        for (var i = last; i >= 0; i--)
        {
            var elements = new List<ElementId>();
            var definition = solution.GetNewElement(doors[i].Definition);
            ControlPoint point;
            if (doors[i].Pin is { } existing)
            {
                name = existing;
                point = PointOf(definition, existing, isInput) ?? throw new InvalidOperationException($"The pin {existing} isn't there any more.");
            }
            else (name, point) = AddPin(ref solution, definition, name, PlaceFor(definition, end, isInput), isInput, type, elements);
            elements.Add(Link(ref solution, point, end, isInput));
            made.Add((definition.InnerCanvas, elements));
            // One level up, that pin is on the node
            var pin = solution.GetNewElement(doors[i].Node).GetOrAddPin(name, isInput);
            solution = pin.Solution;
            end = pin;
        }
        made.Add((start.ParentCanvas, [Link(ref solution, start, end, isInput)]));
        made.Reverse();
        return new Result(solution, made);
    }

    static ElementId Link(ref Solution solution, DataHub outer, DataHub inner, bool isInput)
    {
        var (a, b) = (solution.GetNewElement(outer), solution.GetNewElement(inner));
        var (source, sink) = isInput ? (a, b) : (b, a);
        var link = source.ParentDefinition.SinglePatch.GetOrAddLink(source, sink);
        solution = link.Solution;
        return link.Identity;
    }

    static string NameFor(DataHub target, DataHub start, bool isInput)
    {
        if (!string.IsNullOrWhiteSpace(target.Name)) return target.Name;
        return !string.IsNullOrWhiteSpace(start.Name) ? start.Name : isInput ? "Input" : "Output";
    }

    static string FreeName(Node definition, string name, bool isInput)
    {
        var taken = definition.Patches.SelectMany(p => p.SubPatches).SelectMany(p => p.Pins).Where(p => p.IsInput == isInput).Select(p => p.Name.ToString()).ToHashSet();
        if (!taken.Contains(name)) return name;
        for (var i = 2; ; i++)
            if (!taken.Contains($"{name} {i}")) return $"{name} {i}";
    }

    /// <summary>In line with what it connects to, above (or below) everything else, and not on top of another one.</summary>
    static Point2 PlaceFor(Node definition, DataHub end, bool isInput)
    {
        var placed = definition.InnerCanvas.Children.OfType<IHasBounds>().Where(e => e is not Node { IsAnyDefinition: true }).Select(e => e.Bounds).ToList();
        var points = definition.Patches.SelectMany(p => p.SubPatches).SelectMany(p => p.Pins).Where(p => p.IsInput == isInput)
            .Select(p => p.Proxy as ControlPoint).OfType<ControlPoint>().Select(p => p.Bounds.Position).ToList();
        var outer = end is Pin { ParentNode: { } node } ? node.Bounds : (end as IHasBounds)?.Bounds ?? default;
        var x = outer.Position.X + 5;
        var y = points.Count > 0
            ? isInput ? points.Min(p => p.Y) : points.Max(p => p.Y)
            : isInput ? placed.Select(b => b.Position.Y).DefaultIfEmpty(outer.Position.Y).Min() - 50 : placed.Select(b => b.Position.Y + b.Size.Height).DefaultIfEmpty(outer.Position.Y).Max() + 50;
        while (points.Any(p => Math.Abs(p.X - x) < 20 && Math.Abs(p.Y - y) < 15)) x += 30;
        return new Point2(x, y);
    }
}
