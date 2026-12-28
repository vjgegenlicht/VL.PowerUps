using SkiaSharp;
using VL.Core;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>Everything the map shows of a patch, as plain rectangles and lines in patch coordinates.</summary>
sealed class PatchShapes
{
    public readonly record struct Frame(SKRect Bounds, string Title, SKColor Color);

    /// <summary>
    /// A definition or a group that shows as a label with a name. Except for operations, what is inside has its own patch.
    /// </summary>
    /// <param name="Kind">The letter vvvv shows in front of the name. Empty for groups.</param>
    /// <param name="Bounds">The area of the label.</param>
    public sealed record Definition(Compound Element, string Kind, string Name, SKRect Bounds)
    {
        public bool IsGroup => Element is Canvas;
        /// <summary>The patch behind the label. Null for operations, they are patched right there.</summary>
        public Canvas? Canvas => Element as Canvas ?? (Element as Node)?.InnerCanvas;
        public string KindName => Kind switch
        {
            "P" => "Process", "C" => "Class", "R" => "Record", "I" => "Interface", "F" => "Forward", "O" => "Operation",
            _ => IsGroup ? "Group" : "Definition",
        };
    }

    // Used for elements vvvv hasn't laid out yet (it measures them when their patch opens)
    static readonly SKSize s_defaultSize = new(65, 19);

    public List<Frame> Frames { get; } = new();
    public List<SKRect> Regions { get; } = new();
    public List<SKRect> Nodes { get; } = new();
    /// <summary>The centers of pads without an IO box.</summary>
    public List<SKPoint> Pads { get; } = new();
    /// <summary>IO boxes that feed values into the patch.</summary>
    public List<(SKPoint Pad, SKRect Box)> InputBoxes { get; } = new();
    /// <summary>IO boxes that show results.</summary>
    public List<(SKPoint Pad, SKRect Box)> OutputBoxes { get; } = new();
    /// <summary>IO boxes in the middle of the data flow.</summary>
    public List<(SKPoint Pad, SKRect Box)> IOBoxes { get; } = new();
    /// <summary>What regions have on their borders, for example splicers.</summary>
    public List<(SKPoint Place, ControlPointKind Kind, bool IsTop)> BorderPoints { get; } = new();
    /// <summary>The inputs of the patch itself: the pins its node has on the outside.</summary>
    public List<SKPoint> Inputs { get; } = new();
    /// <summary>The outputs of the patch itself.</summary>
    public List<SKPoint> Outputs { get; } = new();
    public List<SKRect> Comments { get; } = new();
    public List<Definition> Definitions { get; } = new();
    /// <summary>Pairs of points.</summary>
    public List<SKPoint> Links { get; } = new();

    /// <summary>All elements that have a place on the map, and the links.</summary>
    public Dictionary<ElementId, Element> Elements { get; } = new();

    /// <summary>The area all shapes cover. Empty for an empty patch.</summary>
    public SKRect Bounds { get; private set; }

    /// <summary>
    /// The model element a canvas shows. The links of a patch belong to the patch around the canvas, not to the canvas.
    /// The model is immutable: as long as this is the same object, nothing in the patch has changed.
    /// </summary>
    public static Compound SourceOf(Canvas canvas) => canvas.Parent is Patch { PatchTopo: PatchTopology.Master } patch ? patch : canvas;

    public ElementId CanvasId { get; }

    readonly Compound _source;
    Dictionary<UniqueId, SKPoint>? _places;
    readonly Dictionary<UniqueId, Element> _owners = new(); // filled together with _places
    readonly Dictionary<UniqueId, Definition> _definitions = new(); // and the elements inside that were asked for
    readonly Dictionary<ElementId, SKRect> _labels = new();

    static readonly WeakReference<PatchShapes?> s_latest = new(null);

    /// <summary>The shapes of a patch. The ones made last are used again if nothing changed: the Minimap and the Tab Deck show the same patch.</summary>
    /// <param name="isThemeNew">The colors changed.</param>
    public static PatchShapes Of(Compound source, Canvas canvas, bool isThemeNew = false)
    {
        if (!isThemeNew && s_latest.TryGetTarget(out var latest) && ReferenceEquals(latest._source, source) && latest.CanvasId == canvas.Identity) return latest;
        var shapes = new PatchShapes(source, canvas);
        s_latest.SetTarget(shapes);
        return shapes;
    }

    PatchShapes(Compound source, Canvas canvas)
    {
        _source = source;
        CanvasId = canvas.Identity;
        var elements = source.GetVisibleDescendents();
        Elements.EnsureCapacity(elements.Length);
        foreach (var element in elements)
        {
            // Each document has one, next to its definitions. vvvv doesn't show it there, it has its own tab.
            if (element is Node { IsApp: true }) continue;
            if (element is Node { IsAnyDefinition: true, IsProcessDefinition: false } or Canvas && element.Identity != canvas.Identity)
            {
                AddDefinition((Compound)element);
                continue;
            }
            // Some elements have no place in the patch
            if (element is IHasBounds { Bounds: var bounds } && bounds == default) continue;
            Elements[element.Identity] = element;
            switch (element)
            {
                case Overlay { InViewSpace: false } overlay:
                    Frames.Add(new Frame(Include(overlay.Bounds), overlay.Name ?? "", ColorOf(overlay)));
                    break;
                case Node node:
                    (node.IsAnyRegion ? Regions : Nodes).Add(Include(node.Bounds));
                    break;
                case Pad pad:
                    AddPad(pad);
                    break;
                case ControlPoint { ReferencedHub: Pin pin } point:
                    // Has no size, it is a dot with a name
                    var place = new SKPoint(point.Bounds.Position.X, point.Bounds.Position.Y);
                    (pin.IsInput ? Inputs : Outputs).Add(place);
                    Include(new Rectangle2(point.Bounds.Position, default));
                    break;
                case ControlPoint { IsBorderControlPoint: true, ParentNode: { } region } point:
                    // vvvv keeps them just inside the border
                    var isTop = point.Alignment == Alignment.Top;
                    var regionBounds = ToRect(region.Bounds);
                    BorderPoints.Add((new SKPoint(point.Bounds.Position.X, isTop ? regionBounds.Top + 9 : regionBounds.Bottom - 9), point.ControlPointKind, isTop));
                    break;
                case Link { IsReference: false } link:
                    AddLink(link);
                    break;
                default:
                    Elements.Remove(element.Identity);
                    break;
            }
        }
    }

    void AddDefinition(Compound element)
    {
        string kind = "", name;
        Point2 position;
        if (element is Node node)
        {
            kind = node.Kind switch
            {
                ElementKind.ContainerDefinition or ElementKind.ProcessDefinition => "P",
                ElementKind.ClassDefinition => "C",
                ElementKind.RecordDefinition => "R",
                ElementKind.InterfaceDefinition => "I",
                ElementKind.OperationDefinition => "O",
                ElementKind.ForwardDefinition or ElementKind.ForwardRecordDefinition => "F",
                _ => "",
            };
            name = node.Name.ToString();
            position = node.Position;
            if (node.IsAnyOperationDefinition) Regions.Add(Include(node.Bounds)); // patched right here
        }
        else
        {
            var group = (Canvas)element;
            name = (group.CanvasType == CanvasType.FullCategory ? group.ManualCategory.FullName : group.Name) ?? "";
            position = group.Position;
        }
        // vvvv puts the label above the position. How wide it gets only the editor knows, so this is an estimate.
        var bounds = SKRect.Create(position.X, position.Y - LabelHeight, LabelHeight + 8 * name.Length, LabelHeight);
        Bounds = Bounds.IsEmpty ? bounds : SKRect.Union(Bounds, bounds);
        var definition = new Definition(element, kind, name, bounds);
        Definitions.Add(definition);
        Elements[element.Identity] = element;
        _labels[element.Identity] = bounds;
        _definitions[element.UniqueId] = definition;
    }

    const float LabelHeight = 30;

    public const float PadRadius = 4.5f; // in vvvv

    void AddPad(Pad pad)
    {
        var area = AreaOf(pad);
        Bounds = Bounds.IsEmpty ? area : SKRect.Union(Bounds, area);
        var center = new SKPoint(pad.Position.X, pad.Position.Y);
        if (pad.IsComment || pad.IsHyperLink) Comments.Add(BoxOf(pad));
        else if (!pad.IsIOBox) Pads.Add(center);
        else (!pad.IncomingLinks.Any() ? InputBoxes : pad.OutgoingLinks.Any() ? IOBoxes : OutputBoxes).Add((center, BoxOf(pad)));
    }

    /// <summary>The position of a pad is the center of its circle. The box comes to the right of it.</summary>
    static SKRect BoxOf(Pad pad)
    {
        var box = WithSize(ToRect(pad.Bounds));
        box.Offset(PadRadius + 2, -7);
        return box;
    }

    static SKRect AreaOf(Pad pad)
    {
        if (pad.IsComment || pad.IsHyperLink) return BoxOf(pad);
        var circle = SKRect.Create(pad.Position.X - PadRadius, pad.Position.Y - PadRadius, 2 * PadRadius, 2 * PadRadius);
        return pad.IsIOBox ? SKRect.Union(circle, BoxOf(pad)) : circle;
    }

    public bool IsPatchPin(SKPoint place) => Inputs.Contains(place) || Outputs.Contains(place);

    public string DocumentId => _source.Document.SerializedId;

    /// <summary>It belongs to an installed package that vvvv doesn't compile from its patches.</summary>
    public bool IsPreCompiled => _source.Document.IsPreCompiled;

    /// <summary>Where the element with the given id is, or null if the patch doesn't show it.</summary>
    public SKPoint? PlaceOf(UniqueId id)
    {
        _places ??= FindPlaces(); // most patches have no errors, so only when needed
        return _places.TryGetValue(id, out var place) ? place : null;
    }

    /// <summary>The element on the map that the given id belongs to: a pin belongs to its node.</summary>
    public Element? ElementOf(UniqueId id) => PlaceOf(id) != null ? _owners.GetValueOrDefault(id) : null;

    /// <summary>What the label of a definition or group shows and where, to compare it.</summary>
    public (string Kind, string Name, SKRect Bounds)? LabelOf(Element element) =>
        _definitions.TryGetValue(element.UniqueId, out var d) ? (d.Kind, d.Name, d.Bounds) : null;

    /// <summary>The definition or group with the given id, or the one around it if <see cref="FindDefinitions"/> has looked for it.</summary>
    public Definition? DefinitionOf(UniqueId id) => _definitions.GetValueOrDefault(id);

    /// <summary>
    /// Finds out in which definitions these elements are. vvvv needs one search through the document for each id,
    /// so this looks for all of them at once.
    /// </summary>
    public void FindDefinitions(IEnumerable<UniqueId> ids)
    {
        if (Definitions.Count == 0) return;
        var wanted = ids.Where(id => !_definitions.ContainsKey(id)).ToHashSet();
        var stack = new Stack<Compound>();
        foreach (var definition in Definitions)
        {
            if (wanted.Count == 0) return;
            stack.Push(definition.Element);
            while (stack.TryPop(out var compound))
                foreach (var child in compound.Children)
                {
                    // A definition with its own label takes care of what is inside
                    if (_labels.ContainsKey(child.Identity)) continue;
                    if (wanted.Remove(child.UniqueId)) _definitions[child.UniqueId] = definition;
                    if (child is Compound inner) stack.Push(inner);
                }
        }
    }

    Dictionary<UniqueId, SKPoint> FindPlaces()
    {
        var places = new Dictionary<UniqueId, SKPoint>();
        foreach (var element in _source.GetVisibleDescendents())
        {
            if (element is Node { IsApp: true } || _labels.ContainsKey(element.Identity)) continue;
            _owners[element.UniqueId] = element;
            switch (element)
            {
                case Node node:
                    var bounds = WithSize(ToRect(node.Bounds));
                    // The middle of a region belongs to the nodes inside
                    var place = node.IsAnyRegion ? bounds.Location : new SKPoint(bounds.MidX, bounds.MidY);
                    places[node.UniqueId] = place;
                    foreach (var pin in node.Pins)
                    {
                        places[pin.UniqueId] = place;
                        _owners[pin.UniqueId] = node;
                    }
                    break;
                case ControlPoint { ReferencedHub: Pin pin } point:
                    // Messages about a pin of the patch belong to the dot that stands for it
                    places[point.UniqueId] = places[pin.UniqueId] = new SKPoint(point.Bounds.Position.X, point.Bounds.Position.Y);
                    _owners[pin.UniqueId] = point;
                    break;
                case DataHub hub and not Pin when PositionOf(hub) is { } position:
                    places.TryAdd(hub.UniqueId, position);
                    break;
                case Link link when PositionOf(link.DataHubs.FirstOrDefault()) is { } start && PositionOf(link.DataHubs.LastOrDefault()) is { } end:
                    places[link.UniqueId] = new SKPoint((start.X + end.X) / 2, (start.Y + end.Y) / 2);
                    break;
            }
        }
        return places;
    }

    /// <summary>The area of an element, in its current state. A pin takes the place of its node. Null for links and what isn't in the patch.</summary>
    public SKRect? PlaceOf(Element element)
    {
        if (!Elements.TryGetValue(element.Identity, out var current))
            return element is Pin { ParentNode: { } node } && Elements.ContainsKey(node.Identity) ? PlaceOf(node) : null;
        if (_labels.TryGetValue(element.Identity, out var label)) return label;
        return current switch
        {
            ControlPoint point => SKRect.Create(point.Bounds.Position.X - 5, point.Bounds.Position.Y - 5, 10, 10),
            Link => null,
            Pad pad => AreaOf(pad),
            IHasBounds placed => WithSize(ToRect(placed.Bounds)),
            _ => null,
        };
    }

    void AddLink(Link link) => AddLine(link, Links);

    /// <summary>Adds the line of a link as pairs of points.</summary>
    public static void AddLine(Link link, List<SKPoint> line)
    {
        SKPoint? last = null;
        foreach (var hub in link.DataHubs)
        {
            if (PositionOf(hub) is not { } point) continue;
            if (last is { } start) { line.Add(start); line.Add(point); }
            last = point;
        }
    }

    internal static SKPoint? PositionOf(DataHub? hub)
    {
        if (hub == null) return null;
        if (hub is Pad pad) return new SKPoint(pad.Position.X, pad.Position.Y);
        var bounds = ToRect(hub.Bounds);
        if (bounds.Location != default) return new SKPoint(bounds.MidX, bounds.MidY);
        // Pins get their place when the patch is laid out. Until then take the middle of the node.
        if (hub is not Pin || hub.ParentNode is not { } node) return null;
        bounds = WithSize(ToRect(node.Bounds));
        return new SKPoint(bounds.MidX, bounds.MidY);
    }

    SKRect Include(Rectangle2 bounds)
    {
        var rect = WithSize(ToRect(bounds));
        Bounds = Bounds.IsEmpty ? rect : SKRect.Union(Bounds, rect);
        return rect;
    }

    static SKRect ToRect(Rectangle2 r) => SKRect.Create(r.Position.X, r.Position.Y, r.Size.Width, r.Size.Height);

    static SKRect WithSize(SKRect r) => SKRect.Create(r.Left, r.Top, r.Width > 0 ? r.Width : s_defaultSize.Width, r.Height > 0 ? r.Height : s_defaultSize.Height);

    static SKColor ColorOf(Overlay overlay) => overlay.HasCustomStyle && overlay.CustomStyle?.Fill is { } fill
        ? fill.Color
        : EditorTheme.Fill($".frame{overlay.ColorIndex ?? 0}");
}
