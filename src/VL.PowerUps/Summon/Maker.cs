using System.Collections.Immutable;
using System.Drawing;
using VL.Core;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

/// <summary>
/// Puts nodes and other things into the patch. Each returns what to make current, all in one, so one undo takes it back.
/// They fail with an ArgumentException, InvalidOperationException or NullReferenceException if vvvv can't do that there.
/// </summary>
static class Maker
{
    /// <summary>What was made. The user can type a name for it right away, if there is something to rename.</summary>
    public readonly record struct Made(Solution Solution, Element Element, bool WantsName = false);

    /// <summary>
    /// How a patch names a node. Null if vvvv wouldn't find it by that.
    /// By name and category, like its own node browser. That finds what comes from code as well, where vvvv's shorter way asks for each pin and then finds nothing.
    /// With overloads vvvv takes the shortest one.
    /// </summary>
    public static (ChoiceBasedNodeReference Reference, INodeDefinitionSymbol Definition)? ReferenceTo(INodeDefinitionSymbol definition, Resolver resolver)
    {
        const ElementKind sides = (ElementKind)0x7800;
        var kind = (ElementKind)((ulong)definition.Kind & ~(ulong)sides);
        if (!kind.IsAnyDefinition()) kind |= ElementKind.ApplicationFlag;
        if (kind.HasFlag(ElementKind.ApplicationFlag) && !kind.IsAnyProcessApp() && !kind.HasFlag(ElementKind.RegionFlag)) kind |= ElementKind.AtomicAppFlag;
        var category = definition.ParentCategory.Category.FullName;
        foreach (var way in definition.ApplicationKinds.Take(1).Append(kind))
        {
            var reference = new ChoiceBasedNodeReference(definition.Name, way, new FullNameCategoryReference(category));
            if (resolver.ResolveNode(reference) is not { Success: true, ResolvedSymbol: { } found } result) continue;
            reference.SyncToSymbol(found, result.FoundVia);
            reference.NormalizeNodeReferenceOnCreation(found);
            return (reference, found);
        }
        // Several that vvvv can't decide between: then the pins tell
        var exact = new ChoiceBasedNodeReference(definition.Name, ElementKind.OperationNode, new FullNameCategoryReference(category)) { OverloadStrategy = OverloadStrategy.UserSelectedPins };
        foreach (var pin in definition.Inputs.Concat(definition.Outputs))
            exact.AddChoice(new PinReference(pin.Name)
            {
                Kind = pin.IsInput ? ElementKind.InputPin : ElementKind.OutputPin,
                DataTypeReference = pin.Type.ToTypeReference(resolver),
                ParameterModifier = pin.GetParameterModifier()
            });
        return resolver.ResolveNode(exact) is { Success: true, ResolvedSymbol: { } same } ? (exact, same) : null;
    }

    public static Made Node(Spot spot, Patch patch, Canvas canvas, PointF place, ChoiceBasedNodeReference reference, INodeDefinitionSymbol definition, bool isRegion, Func<Element, PointF> placeOf)
    {
        if (spot.Kind == SpotKind.Instead) return Replace(spot.Node!, reference, definition);
        var node = patch.AddNode(place, reference, definition, canvas);
        if (spot.Kind == SpotKind.Free) return new(node.Solution, node);
        if (node.SupportedBorderControlPoints != ControlPointKind.None) return Region(spot, node, place, placeOf);

        var pins = spot.PinsFor(definition, isRegion) ?? throw new InvalidOperationException("It doesn't fit");
        if (spot.Kind == SpotKind.Between)
        {
            spot.Link!.GetFrom(node.ParentDefinition).InsertNodeIntoLink(node, e => placeOf(e), out var before, out var after);
            var linked = after ?? before ?? throw new InvalidOperationException("It has no pins");
            return new(linked.Solution, node.GetFrom(linked.ParentDefinition));
        }
        var isAfter = spot.Kind == SpotKind.After;
        var pin = node.GetOrAddPin((isAfter ? pins.Input : pins.Output)!, isAfter);
        return new(Connect(pin, spot).Solution, node);
    }

    static Link Connect(DataHub hub, Spot spot)
    {
        var definition = hub.ParentDefinition;
        var patch = definition.SinglePatch;
        return spot.Kind == SpotKind.After ? patch.GetOrAddLink(spot.Source!.GetFrom(definition), hub) : patch.GetOrAddLink(hub, spot.Sink!.GetFrom(definition));
    }

    /// <summary>A link can go into a region through its border.</summary>
    static Made Region(Spot spot, Node region, PointF place, Func<Element, PointF> placeOf)
    {
        var isAfter = spot.Kind != SpotKind.Before;
        region = region.WithBorderAt(isAfter ? Alignment.Top : Alignment.Bottom, place);
        Link link;
        if (spot.Kind == SpotKind.Between) link = spot.Link!.GetFrom(region.ParentDefinition).InsertRegionIntoLink(region, e => placeOf(e));
        else
        {
            // As vvvv does it: first a link that ends in the air, and then the region at its end
            var end = region.ParentPatch.AddControlPoint(place, region.ParentCanvas);
            var loose = Connect(end, spot);
            link = loose.AddRegionToLink(region.GetFrom(loose.ParentDefinition), !isAfter);
        }
        return new(link.Solution, region);
    }

    /// <summary>The links stay where the pins have the same names. The others go to a free pin of a type that fits, if there is one.</summary>
    static Made Replace(Node node, ChoiceBasedNodeReference reference, INodeDefinitionSymbol definition)
    {
        var links = node.Pins.SelectMany(p => p.Links.Where(l => !l.IsReference).Select(l => (Pin: p, Link: l))).ToList();
        var taken = links.Select(l => (l.Pin.IsInput, Name: l.Pin.Name.ToString())).Where(p => definition.HasPin(p.Name, p.IsInput)).ToHashSet();
        var moves = new List<(DataHub Other, string Pin, bool IsInput)>();
        foreach (var group in links.Where(l => !definition.HasPin(l.Pin.Name.ToString(), l.Pin.IsInput)).GroupBy(l => l.Pin))
        {
            var isInput = group.Key.IsInput;
            var others = group.Select(l => isInput ? l.Link.Source : l.Link.Sink).ToList();
            var spot = isInput ? Spot.After(others[0]) : Spot.Before(others[0]);
            var free = (isInput ? definition.Inputs : definition.Outputs).Where(p => Spot.IsShown(p) && !taken.Contains((isInput, p.Name))).FirstOrDefault(p => spot.Accepts(p));
            if (free == null) continue;
            taken.Add((isInput, free.Name));
            moves.AddRange(others.Select(o => (o, free.Name, isInput)));
        }
        var changed = node.WithNodeReference(reference);
        changed = changed.RemoveChildren(changed.Pins.Where(p => !definition.HasPin(p.Name.ToString(), p.IsInput)));
        var solution = changed.Solution;
        foreach (var (other, name, isInput) in moves)
        {
            if (solution.GetNewElement(other) is null) continue;
            var pin = solution.GetNewElement(changed).GetOrAddPin(name, isInput);
            var hub = pin.Solution.GetNewElement(other);
            var patch = pin.ParentDefinition.SinglePatch;
            solution = (isInput ? patch.GetOrAddLink(hub, pin) : patch.GetOrAddLink(pin, hub)).Solution;
        }
        return new(solution, changed);
    }

    static bool HasPin(this INodeDefinitionSymbol definition, string name, bool isInput)
    {
        foreach (var pin in isInput ? definition.Inputs : definition.Outputs)
            if (pin.Name == name) return true;
        return false;
    }

    public static Made Thing(Thing thing, Spot spot, Patch patch, Canvas canvas, PointF place, Func<Element, PointF> placeOf)
    {
        var name = thing.Text;
        switch (thing.Kind)
        {
            case ThingKind.Box:
                return Hub(patch.AddPad(place, canvas, thing.OtherType ?? thing.Box!.TypeOf(thing.IsSpread), ValueOf(thing, patch.Document.UniqueId), showValueBox: true).WithComment(name).WithValueBoxSettings(SettingsOf(thing)), false);
            case ThingKind.Pad:
                if (name == null) return Hub(patch.AddPad(place, canvas), true);
                var slot = patch.GetOrAddSlot(name);
                return Hub(slot.Parent.GetNewElement(patch).AddPad(place, canvas).WithSlot(slot), false);
            case ThingKind.Input or ThingKind.Output:
                var isInput = thing.Kind == ThingKind.Input;
                return Hub(patch.AddPinAndProxy(name ?? NameFrom(spot) ?? (isInput ? "Input" : "Output"), isInput, place), name == null && NameFrom(spot) == null);
            case ThingKind.Comment:
                var isLink = name != null && (name.StartsWith("http://") || name.StartsWith("https://"));
                var settings = ImmutableDictionary<string, object>.Empty.Add("stringtype", isLink ? StringType.Link : StringType.Comment).Add("fontsize", 9);
                return Hub(patch.AddPad(place, canvas, TypeReference.StringRef, new CompileTimeValue(name ?? ""), showValueBox: true).WithValueBoxSettings(settings), false);
            case ThingKind.Frame:
                var frame = patch.AddOverlay(new Rectangle2(place, new Size2(200, 200)), canvas, false, name);
                return new(frame.Solution, frame, name == null);
            case ThingKind.Group or ThingKind.Category or ThingKind.GlobalCategory:
                var category = name ?? (thing.Kind == ThingKind.Group ? "Group" : "Category");
                var made = thing.Kind == ThingKind.GlobalCategory
                    ? patch.AddCanvas(place, category, canvas, Category.GetCategoryForFullName(category), CanvasType.FullCategory)
                    : patch.AddCanvas(place, category, canvas, canvasType: thing.Kind == ThingKind.Group ? CanvasType.Group : CanvasType.Category);
                return new(made.Solution, made, name == null);
            default:
                var kind = thing.Kind switch
                {
                    ThingKind.Operation => ElementKind.OperationDefinition,
                    ThingKind.Class => ElementKind.ClassDefinition,
                    ThingKind.Record => ElementKind.RecordDefinition,
                    ThingKind.Interface => ElementKind.InterfaceDefinition,
                    _ => ElementKind.ContainerDefinition
                };
                var reference = new ChoiceBasedNodeReference();
                reference.AddChoice(new Choice(kind, (string)null!));
                var definition = patch.AddNode(place, reference, null, canvas, (NameAndVersion)(name ?? thing.Label));
                return new(definition.Solution, definition, name == null);
        }

        Made Hub(DataHub hub, bool wantsName)
        {
            if (spot.Kind == SpotKind.Free) return new(hub.Solution, hub, wantsName);
            var link = spot.Kind == SpotKind.Between && hub is Pad pad ? spot.Link!.GetFrom(pad.ParentDefinition).InsertPadIntoLink(pad, e => placeOf(e)) : Connect(hub, spot);
            return new(link.Solution, hub, wantsName);
        }
    }

    /// <summary>A pin gets the name of what it is connected to.</summary>
    static string? NameFrom(Spot spot) => (spot.Source ?? spot.Sink)?.Name is { Length: > 0 } name && name != "Input" && name != "Output" ? name : null;

    static CompileTimeValue? ValueOf(Thing thing, UniqueId document)
    {
        if (thing.Box is not { } box) return null;
        var value = thing.Value ?? (thing.IsSpread ? box.ParseSpread("") : box.Default);
        return CompileTimeValue.From(value, wrapNull: false, document, box.ClrType(thing.IsSpread));
    }

    static ImmutableDictionary<string, object> SettingsOf(Thing thing) =>
        thing.Box?.Button is { } button && !thing.IsSpread ? ImmutableDictionary<string, object>.Empty.Add("buttonmode", button) : ImmutableDictionary<string, object>.Empty;
}
