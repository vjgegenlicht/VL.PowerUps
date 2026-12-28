using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using VL.Core;
using VL.Core.Import;
using VL.Core.View;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.FastTravel;
using VL.PowerUps.Minimap;
using VL.Skia;

namespace VL.PowerUps.LinkPortal;

/// <summary>
/// A tool for a link in the hand: hold its keys, and the nodes one can get into light up. A click dives into one, and the link comes along. In there
/// it can be dropped on a pin, or on an empty place to make a new one. The pins and links in between get made at once.
/// Nothing changes until the drop. Without the keys it only waits: as long as no link is drawn, this costs two property reads per frame.
/// </summary>
[ProcessNode(Name = "LinkPortal")]
public sealed class LinkPortalPowerUp : IMessageFilter, IDisposable
{
    const string Group = "Link Portal";
    const float SnapPixels = 14;

    internal static readonly KeyShortcut
        HoldKey = KeyShortcut.Define("LinkPortal.Hold", Group, "Show the nodes to go into (hold)", Keys.Control | Keys.Alt),
        OutKey = KeyShortcut.Define("LinkPortal.Out", Group, "Back out", Keys.Back);

    /// <summary>A node that can be pointed at.</summary>
    /// <param name="WhyNot">Why one can't get into it, or null if one can.</param>
    internal readonly record struct Exit(SKRect Area, Node Node, Node Definition, string? WhyNot);
    internal readonly record struct Target(DataHub Hub, SKPoint Place, bool IsFree, bool IsSameType);
    /// <summary>A patch the link was carried into.</summary>
    internal sealed record Level(Door Door, Canvas Canvas, ImmutableStack<UniqueId>? Path);

    readonly PortalOverlay _overlay;
    readonly Traveler _traveler = new();
    readonly SharedUndo _undo = new();
    readonly AppMap _map = new();
    readonly List<Exit> _exits = new();
    readonly List<Target> _targets = new();
    readonly List<Level> _levels = new();
    object? _handler; // vvvv's own link, as long as it is in the patch where it started
    SkiaControl? _surface;
    DataHub? _start;
    Canvas? _startCanvas;
    ImmutableStack<UniqueId>? _startPath;
    IDataHubSymbol? _startSymbol;
    object? _compilation;
    int _uses = 1, _usesVersion = -1;
    bool _isFiltering, _pressed;
    ElementId? _known; // the patch the exits are from
    object? _knownSolution;

    public LinkPortalPowerUp()
    {
        _overlay = new PortalOverlay(this);
    }

    /// <summary>The keys are held: a click goes into a node now.</summary>
    internal bool IsHeld { get; private set; }
    /// <summary>The mouse is on the way back out.</summary>
    internal bool IsAtOut { get; private set; }
    /// <summary>Whether data goes into the nodes, so the link started at an output.</summary>
    internal bool IsInput { get; private set; }
    internal bool IsCarrying => _levels.Count > 0;
    /// <summary>Whether a link is carried through nested patches right now. For the other power-ups, to step back.</summary>
    internal static bool HasLink { get; private set; }
    internal IReadOnlyList<Exit> Exits => _exits;
    internal IReadOnlyList<Target> Targets => _targets;
    internal IReadOnlyList<Level> Levels => _levels;
    /// <summary>The target the link would connect to now, or -1.</summary>
    internal int Current { get; private set; } = -1;
    /// <summary>The node under the mouse one can get into, or -1.</summary>
    internal int Hovered { get; private set; } = -1;
    internal Point Mouse { get; private set; }
    /// <summary>Where the link comes from in this patch if it went through an existing pin.</summary>
    internal SKPoint? Origin { get; private set; }
    internal int NewPins => _levels.Count(l => l.Door.Pin == null);
    /// <summary>In how many places the patch that gets a new pin is used at most.</summary>
    internal int Uses => _uses;

    public void Update()
    {
        if (!PowerUpInfo.LinkPortal.IsOn)
        {
            if (_handler != null) End();
            HasLink = false;
            return;
        }
        _undo.Tick();
        HasLink = _levels.Count > 0;
        if (_levels.Count > 0) Carry();
        else
        {
            var link = PendingLink.Current;
            if (link?.Handler != _handler)
            {
                if (_handler != null) End();
                if (link is { } begun && ActivePatch.Current is { } patch) Begin(begun, patch);
            }
            if (_handler != null && ActivePatch.Current is { } current) Hover(current);
        }
        _overlay.Tick();
    }

    void Begin(PendingLink link, ActivePatch patch)
    {
        _handler = link.Handler;
        IsInput = !link.IsUpwards;
        _start = VLSession.Instance?.CurrentSolution?.GetNewElement(link.Start.DataHub);
        if (_start == null) return; // vvvv made it only for this link
        (_startCanvas, _startPath) = (patch.Canvas, ActivePatch.InstancePath);
        if (!_isFiltering) Application.AddMessageFilter(this);
        _isFiltering = true;
    }

    void End()
    {
        if (_isFiltering) Application.RemoveMessageFilter(this);
        _isFiltering = _pressed = false;
        Attach(null);
        _handler = null;
        _start = null;
        _startCanvas = null;
        _startPath = null;
        _startSymbol = null;
        _compilation = null;
        _levels.Clear();
        _exits.Clear();
        _targets.Clear();
        Current = Hovered = -1;
        IsHeld = IsAtOut = false;
        _known = null;
        _knownSolution = null;
        Origin = null;
        _uses = 1;
        _usesVersion = -1;
    }

    /// <summary>Draws on this patch from now on, and on no other.</summary>
    void Attach(ActivePatch? patch)
    {
        var surface = patch?.Control as SkiaControl;
        if (surface == _surface) return;
        if (_surface != null) _surface.OnRender -= _overlay.Render;
        if (_surface is { IsDisposed: false }) _surface.Invalidate();
        _surface = surface;
        if (_surface != null) _surface.OnRender += _overlay.Render;
        _overlay.Surface = _surface;
    }

    /// <summary>Finds the nodes one can get into with this link.</summary>
    void FindExits(ActivePatch patch)
    {
        _exits.Clear();
        if (VLSession.Instance is not { CurrentSolution: { } solution } session || solution.GetNewElement(patch.Canvas) is not { } canvas || _start == null) return;
        var around = _levels.Select(l => l.Door.Definition.Identity).Append(_startCanvas!.ParentDefinition?.Identity ?? default).ToHashSet();
        var before = _levels.Count == 0 ? Before(_start) : [];
        foreach (var node in PatchShapes.SourceOf(canvas).GetVisibleDescendents().OfType<Node>())
        {
            if (node.IsAnyDefinition || node.IsAnyRegion) continue;
            var bounds = node.Bounds;
            var definition = node.GetDefiningCanvas()?.ParentDefinition;
            _exits.Add(new Exit(SKRect.Create(bounds.Position.X, bounds.Position.Y, Math.Max(bounds.Size.Width, 20), Math.Max(bounds.Size.Height, 19)), node, definition!, WhyNot(node, definition)));
        }

        string? WhyNot(Node node, Node? definition)
        {
            if (!node.IsAnyProcessApp) return "Only process nodes can be entered with a link";
            if (definition?.InnerCanvas == null) return "This node has no patch inside";
            if (before.Contains(node.Identity)) return "The link comes from here, that would make a circle";
            if (around.Contains(definition.Identity)) return "You are inside of this one already";
            var document = definition.Document;
            if (document.IsPreCompiled || document.IsReadOnly || document != canvas.Document && session.IsPackageFile(document)) return "This node belongs to a package, it can't be changed from here";
            if (Wiring.OperationOf(definition) == null) return "This node has no operation that could get a pin";
            // Not out of the region the link starts in
            if (_levels.Count == 0 && !(IsInput ? _start.CanBeSource(node.ParentPatch) : _start.CanBeSink(node.ParentPatch))) return "The link can't leave its region";
            return null;
        }
    }

    /// <summary>The nodes the data comes from (or goes to, for a link from an input). Connecting to these would make a circle.</summary>
    HashSet<ElementId> Before(DataHub start)
    {
        var seen = new HashSet<ElementId>();
        var stack = new Stack<DataHub>();
        stack.Push(start);
        while (stack.TryPop(out var hub))
        {
            if (hub is Pin { ParentNode: { } node } && !node.IsAnyDefinition && seen.Add(node.Identity))
                foreach (var pin in node.Pins.Where(p => p.IsInput == IsInput)) Follow(pin);
            if (hub is not Pin && seen.Add(hub.Identity)) Follow(hub);
        }
        return seen;

        void Follow(DataHub hub)
        {
            foreach (var link in hub.Links)
                if (!link.IsReference && !link.IsFeedback && (IsInput ? link.SinkId : link.SourceId) == hub.Identity) stack.Push(IsInput ? link.Source : link.Sink);
        }
    }

    /// <summary>While the keys are held, it looks which node is below the mouse. Otherwise nothing.</summary>
    void Hover(ActivePatch patch)
    {
        IsHeld = HoldKey.IsHeld && _start != null;
        if (!IsHeld)
        {
            Hovered = -1;
            IsAtOut = false;
            if (!IsCarrying) Attach(null); // vvvv's own link needs nothing from here
            return;
        }
        if (_known != patch.Canvas.Identity || !ReferenceEquals(_knownSolution, VLSession.Instance?.LatestCompilation))
        {
            FindExits(patch);
            (_known, _knownSolution) = (patch.Canvas.Identity, VLSession.Instance?.LatestCompilation);
        }
        Attach(patch);
        Mouse = MouseIn(patch);
        IsAtOut = IsCarrying && _overlay.OutArea.Contains(Mouse.X, Mouse.Y);
        Hovered = IsAtOut ? -1 : NodeAt(patch, Mouse);
    }
    Point? _mouse = null; // for tests

    Point MouseIn(ActivePatch patch) => _mouse ?? patch.Control.PointToClient(Cursor.Position);

    int NodeAt(ActivePatch patch, Point pixel)
    {
        var place = patch.ToPatch(pixel);
        // Nodes in front come later
        return _exits.FindLastIndex(e => { var a = e.Area; a.Inflate(3, 3); return a.Contains(place.X, place.Y); });
    }

    void Dive(ActivePatch patch)
    {
        if (Hovered < 0 || _start == null) return;
        var exit = _exits[Hovered];
        if (exit.WhyNot is { } reason)
        {
            _overlay.Say(reason);
            return;
        }
        _startSymbol ??= _start.DataHubSymbol();
        var pin = PinUnderMouse(patch, exit.Node);
        var path = (_levels.Count > 0 ? _levels[^1].Path : _startPath)?.Push(exit.Node.UniqueId);
        if (_levels.Count == 0)
        {
            // vvvv's own link can't leave its patch. From here on it is ours.
            _handler = null;
            Send(patch, WM_KEYDOWN, (nint)Keys.Escape);
        }
        _levels.Add(new Level(new Door(exit.Node, exit.Definition, pin), exit.Definition.InnerCanvas, path));
        Enter();
    }

    /// <summary>A pin that fits and isn't connected. Going in through it saves a new one.</summary>
    string? PinUnderMouse(ActivePatch patch, Node node)
    {
        var place = patch.ToPatch(Mouse);
        var reach = SnapPixels / patch.View.ZoomFactor;
        return patch.Connectables.Where(c => c.DataHub is Pin { IsHidden: false } pin && pin.ParentNode?.Identity == node.Identity && pin.IsInput == IsInput && Fits(c))
            .Select(c => (Pin: (Pin)c.DataHub, Distance: SKPoint.Distance(ToPoint(c.Center), new SKPoint(place.X, place.Y))))
            .Where(c => c.Distance <= reach && (!IsInput || !IsTaken(c.Pin)) && Wiring.PointOf(node.GetDefiningCanvas()!.ParentDefinition, c.Pin.Name, IsInput) != null)
            .OrderBy(c => c.Distance).Select(c => c.Pin.Name.ToString()).FirstOrDefault();
    }

    static bool IsTaken(DataHub hub) => hub.IncomingLinks.Any(l => !l.IsReference);

    /// <summary>The same rule vvvv has for its own links.</summary>
    bool Fits(IConnectable place) => Fits(place, out _);

    bool Fits(IConnectable place, out bool isSameType)
    {
        isSameType = false;
        if (_startSymbol == null || place.DataHub?.DataHubSymbol() is not { } symbol) return false;
        var (source, sink) = IsInput ? (_startSymbol.SourceType, symbol.SinkType) : (symbol.SourceType, _startSymbol.SinkType);
        if (source == null || sink == null) return false;
        isSameType = source.Equals(sink);
        return isSameType || source.CanConnectToSink(sink, allowAdditionalConstraints: true, (_startSymbol.SymbolSource as DocSymbols)?.DefaultScope);
    }

    /// <summary>Shows the innermost patch of the journey.</summary>
    void Enter()
    {
        var level = _levels[^1];
        Hovered = Current = -1;
        _exits.Clear();
        _targets.Clear();
        _pressed = false;
        _traveler.GoTo(level.Canvas, level.Path);
        if (ActivePatch.Current is not { } patch || patch.Canvas.Identity != level.Canvas.Identity)
        {
            End(); // couldn't be opened
            return;
        }
        _overlay.Arrive();
        Attach(patch);
        Look(patch);
    }

    void Look(ActivePatch patch)
    {
        _compilation = VLSession.Instance?.LatestCompilation;
        var level = _levels[^1];
        Origin = level.Door.Pin is { } pin && Wiring.PointOf(level.Door.Definition, pin, IsInput) is { } point ? new SKPoint(point.Bounds.Position.X, point.Bounds.Position.Y) : null;
        _targets.Clear();
        foreach (var place in patch.Connectables)
        {
            if (place.DataHub is not { } hub || !(IsInput ? place.IsSink : place.IsSource)) continue;
            if (hub is not (Pad or Pin { IsHidden: false, ParentNode: { IsAnyDefinition: false } }) || !Fits(place, out var isSameType)) continue;
            _targets.Add(new Target(hub, ToPoint(place.GetLinkAnchorPosition(asSource: !IsInput)), !IsInput || !IsTaken(hub), isSameType));
        }
        var from = Origin ?? (_targets.Count > 0 ? new SKPoint(_targets.Average(t => t.Place.X), IsInput ? _targets.Min(t => t.Place.Y) : _targets.Max(t => t.Place.Y)) : default);
        _targets.Sort((a, b) => SKPoint.Distance(a.Place, from).CompareTo(SKPoint.Distance(b.Place, from)));
    }

    /// <summary>Each frame while the link is in a patch it didn't start in.</summary>
    void Carry()
    {
        if (ActivePatch.Current is not { } patch || patch.Canvas.Identity != _levels[^1].Canvas.Identity)
        {
            End(); // the user went somewhere else
            return;
        }
        // vvvv knows the types a moment after a patch opened
        if (!ReferenceEquals(VLSession.Instance?.LatestCompilation, _compilation)) Look(patch);
        Mouse = MouseIn(patch);
        Hover(patch);
        var place = patch.ToPatch(Mouse);
        var (best, reach) = (-1, SnapPixels / patch.View.ZoomFactor);
        for (var i = 0; i < _targets.Count && !IsHeld; i++)
            if (SKPoint.Distance(_targets[i].Place, new SKPoint(place.X, place.Y)) is var distance && distance < reach) (best, reach) = (i, distance);
        Current = best;
        _map.Update(TimeSpan.FromMilliseconds(2));
        if (_usesVersion != _map.Version)
        {
            _usesVersion = _map.Version;
            _uses = _levels.Where(l => l.Door.Pin == null).Select(l => _map.UsesOf(l.Door.Definition.UniqueId)).DefaultIfEmpty(1).Max();
        }
    }

    void Step(ActivePatch patch, int step)
    {
        if (_targets.Count == 0) return;
        var next = Current < 0 ? step > 0 ? 0 : _targets.Count - 1 : (Current + step + _targets.Count) % _targets.Count;
        var place = new PointF(_targets[next].Place.X, _targets[next].Place.Y);
        patch.BringIntoView(place);
        Current = next;
        MoveMouse(patch, patch.ToClient(place));
    }

    void MoveMouse(ActivePatch patch, Point place)
    {
        Mouse = place;
        Cursor.Position = patch.Control.PointToScreen(place);
    }

    void Out()
    {
        _levels.RemoveAt(_levels.Count - 1);
        _usesVersion = -1;
        if (_levels.Count > 0) Enter();
        else Cancel();
    }

    /// <summary>Back to where the link started. Nothing was changed.</summary>
    void Cancel()
    {
        var (canvas, path, node) = (_startCanvas, _startPath, (_start as Pin)?.ParentNode?.UniqueId);
        End();
        if (canvas != null && VLSession.Instance?.CurrentSolution?.GetNewElement(canvas) is { } current) _traveler.GoTo(current, path, node);
    }

    /// <summary>Connects to the pin the link is at. On an empty place it makes a new pin of this patch there, with Shift also a pad.</summary>
    void Drop(ActivePatch patch, bool withPad = false)
    {
        if (_start == null || VLSession.Instance is not { CurrentSolution: { } solution }) return;
        SKPoint place;
        DataHub? hub = null;
        if (Current >= 0) (hub, place) = (_targets[Current].Hub, _targets[Current].Place);
        else
        {
            var at = patch.ToPatch(Mouse);
            place = new SKPoint(at.X, at.Y);
            if (solution.GetNewElement(patch.Canvas) is { } canvas && PatchShapes.SourceOf(canvas).GetVisibleDescendents().OfType<Node>()
                .Any(n => !n.IsAnyDefinition && !n.IsAnyRegion && SKRect.Create(n.Bounds.Position.X, n.Bounds.Position.Y, Math.Max(20, n.Bounds.Size.Width), Math.Max(19, n.Bounds.Size.Height)).Contains(place)))
            {
                _overlay.Say($"No pin that fits here. Hold {HoldKey} to go into a node");
                return;
            }
        }
        try
        {
            var doors = _levels.Select(l => l.Door).ToList();
            var type = IsInput ? _startSymbol?.SourceType : _startSymbol?.SinkType;
            var wiring = hub != null ? Wiring.Connect(solution, _start, doors, hub, IsInput, type) : Wiring.ConnectNew(solution, _start, doors, new PointF(place.X, place.Y), withPad, IsInput, type);
            SharedUndo.Prepare(wiring.Made.Select(m => m.Canvas));
            wiring.Solution.MakeCurrent();
            _undo.Add(wiring);
            _overlay.Celebrate(place, _surface);
            End();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException)
        {
            // Nothing became current, so nothing is broken. The link stays in the hand.
            _overlay.Say($"vvvv doesn't allow this link: {e.Message}");
        }
    }

    /// <summary>Sees keys and clicks before vvvv does, but only while a link is drawn.</summary>
    public bool PreFilterMessage(ref System.Windows.Forms.Message m)
    {
        if (!_isFiltering || _surface is not { IsDisposed: false } || m.HWnd != _surface.Handle || ActivePatch.Current is not { } patch) return false;
        if (!IsCarrying && (_handler == null || PendingLink.Current?.Handler != _handler)) return false; // gone since the last frame
        var isHeld = HoldKey.IsHeld;
        if (isHeld != IsHeld) Hover(patch); // since the last frame
        if (MinimapShortcuts.KeyOf(m, out var isDown) is { } keys)
        {
            // For vvvv the keys of the tool mean other things. It would show these, and Alt opens a menu.
            if (isHeld && (keys & Keys.KeyCode) is Keys.ControlKey or Keys.Menu or Keys.ShiftKey) return isDown;
            if (!IsCarrying) return false;
            if (Is(OutKey)) { if (isDown) Out(); return true; }
            if (keys == Keys.Escape) { if (isDown) Cancel(); return true; }
            if (Is(MinimapShortcuts.NextPin)) { if (isDown) Step(patch, 1); return true; }
            if (Is(MinimapShortcuts.PreviousPin)) { if (isDown) Step(patch, -1); return true; }
            if (Is(MinimapShortcuts.Connect) || keys == Keys.Return) { if (isDown && Current >= 0) Drop(patch); return true; }
            // Other keys would edit the patch or open the node browser. Shortcuts with a modifier still work.
            return (keys & (Keys.Control | Keys.Alt)) == 0;
        }
        if (isHeld && m.Msg is WM_LBUTTONDOWN or WM_LBUTTONUP or WM_LBUTTONDBLCLK)
        {
            Mouse = _mouse ?? new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF));
            Hover(patch);
            // The end of a link that was dragged here with the button held counts too. An empty place belongs to vvvv, as long as the link does.
            if (!IsCarrying && Hovered < 0) return false;
            if (m.Msg != WM_LBUTTONUP) return true;
            if (IsAtOut) Out();
            else Dive(patch);
            return true;
        }
        if (!IsCarrying) return false;
        switch (m.Msg)
        {
            case WM_LBUTTONDOWN or WM_LBUTTONDBLCLK:
                _pressed = true;
                return true;
            case WM_LBUTTONUP:
                // Also the release of a link that was dragged here with the button held
                var wasPressed = _pressed;
                _pressed = false;
                Mouse = MouseIn(patch);
                if (wasPressed || Current >= 0) Drop(patch, withPad: Control.ModifierKeys == Keys.Shift);
                return true;
            case WM_RBUTTONDOWN: return true;
            case WM_RBUTTONUP: Cancel(); return true;
        }
        return false;

        bool Is(KeyShortcut shortcut) => shortcut.Is(keys);
    }

    const int WM_KEYDOWN = 0x100, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205;

    static void Send(ActivePatch patch, int message, nint key) => SendMessage(patch.Control.Handle, message, key, 1);

    static SKPoint ToPoint(PointF p) => new(p.X, p.Y);

    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint w, nint l);

    public void Dispose()
    {
        End();
        HasLink = false;
        _overlay.Dispose();
    }
}
