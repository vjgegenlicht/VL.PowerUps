using System.Collections.Immutable;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using VL.Core;
using VL.Core.Viewer.GraphicalEditor;
using VL.Lang.Platforms;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;
using ICanvas = VL.Core.Viewer.GraphicalEditor.ICanvas;

namespace VL.PowerUps.LiveView;

/// <summary>
/// Listens to the visible links and nodes of the active patch. vvvv sends one message per call of a node with all its values in it,
/// so it takes one listener per node, no matter how many links. vvvv only sends them while someone listens: after <see cref="Stop"/>
/// the patch runs at full speed again.
/// </summary>
sealed class PatchListener : IDisposable
{
    internal sealed record Wire(Link Link, IPolygon Line, Signal Signal, Probe? From, Probe? To, SKRect? ToArea);
    internal sealed record Box(SKRect Area, Probe Probe);

    readonly Dictionary<ElementId, Probe> _probes = new();
    readonly Dictionary<ElementId, Signal> _signals = new();
    readonly Dictionary<uint, PatchTracer> _tracers = new();
    readonly Queue<Probe> _waiting = new();
    readonly List<Wire> _wires = new();
    readonly List<Box> _boxes = new();
    readonly List<Wire> _allWires = new();
    readonly List<Box> _allBoxes = new();
    ElementId? _patch;
    PatchHandle? _handle;
    RuntimeHost? _host;
    // Where everything in the patch is. Kept, so that an edit doesn't make them all new.
    readonly List<Place> _places = new();
    readonly List<(Node Node, SKRect Area)> _nodes = new();
    (Solution? Solution, Canvas? Canvas, ICanvas? View) _layout;
    long _nextRefresh;
    int _round; // of Follow: what isn't from the latest one is out of sight
    bool _isPrepared;

    public IReadOnlyList<Wire> Wires => _wires;
    public IReadOnlyList<Box> Boxes => _boxes;
    /// <summary>Those outside of the view too. Empty if nobody wants to know.</summary>
    public IReadOnlyList<Wire> AllWires => _allWires;
    public IReadOnlyList<Box> AllBoxes => _allBoxes;
    /// <summary>Changes with each value that needs to be drawn on the map.</summary>
    public int MapNews { get; private set; }
    /// <summary>When any node of the patch was called the last time.</summary>
    public long LastCall { get; private set; }
    public int Listeners => _probes.Count;
    /// <summary>Changes with each value that needs to be drawn.</summary>
    public int News { get; private set; }

    /// <summary>Listens to what is in this area from now on, and to nothing else. Keeps what it knows already.</summary>
    /// <param name="isWhole">To what is outside of the area as well.</param>
    public void Follow(ActivePatch patch, RectangleF area, bool isWhole)
    {
        if (_patch is not { } id || id != patch.Canvas.Identity) Stop();
        _patch = patch.Canvas.Identity;
        _wires.Clear();
        _boxes.Clear();
        _allWires.Clear();
        _allBoxes.Clear();
        _waiting.Clear();
        _round++;
        UpdateLayout(patch);

        Take(true); // first, so it is connected first
        if (isWhole) Take(false);

        void Take(bool isVisible)
        {
            foreach (ref var place in CollectionsMarshal.AsSpan(_places))
            {
                if (place.IsIn(area) != isVisible) continue;
                if (!place.IsResolved) place.Resolve();
                if (place.Hub is not { } hub) continue;
                if (!_signals.TryGetValue(hub.Identity, out var signal)) _signals[hub.Identity] = signal = new Signal(hub.Identity);
                // regions, pads and the inputs of the patch: vvvv knows where their values pass
                var from = place.From is { } node ? ProbeOf(node, null) : ProbeOf(hub, hub);
                if (signal.Round != _round)
                {
                    signal.Round = _round;
                    signal.IsInView = isVisible;
                    from.Signals.Add(signal);
                }
                var wire = new Wire(place.Link, place.Line, signal, from, place.To is { } target ? ProbeOf(target, null) : null, place.ToArea);
                if (isVisible) _wires.Add(wire);
                if (isWhole) _allWires.Add(wire);
            }
            foreach (var (node, box) in _nodes)
            {
                if ((box.Left < area.Right && box.Right > area.Left && box.Top < area.Bottom && box.Bottom > area.Top) != isVisible) continue;
                var shown = new Box(box, ProbeOf(node, null));
                if (isVisible) _boxes.Add(shown);
                if (isWhole) _allBoxes.Add(shown);
            }
        }

        foreach (var (key, probe) in _probes)
        {
            if (probe.Round == _round) continue;
            probe.Dispose();
            _probes.Remove(key);
        }
        foreach (var (key, signal) in _signals)
            if (signal.Round != _round) _signals.Remove(key);

        _isPrepared = false;

        Probe ProbeOf(Element element, DataHub? hub)
        {
            if (!_probes.TryGetValue(element.Identity, out var probe)) _probes[element.Identity] = probe = new Probe(this, element, hub);
            if (probe.Round == _round) return probe;
            probe.Round = _round;
            probe.Signals.Clear();
            if (probe.Connection == null) _waiting.Enqueue(probe);
            return probe;
        }
    }

    /// <summary>
    /// Finds out where everything is. That means to go through the whole patch, so it is only done after an edit. While the view moves,
    /// the places are only compared to what is visible.
    /// </summary>
    void UpdateLayout(ActivePatch patch)
    {
        var now = Stopwatch.GetTimestamp();
        var solution = VLSession.Instance?.CurrentSolution;
        if (ReferenceEquals(_layout.Solution, solution) && ReferenceEquals(_layout.Canvas, patch.Canvas) && ReferenceEquals(_layout.View, patch.View))
        {
            // vvvv may move its lines a moment after the edit
            if (now < _nextRefresh) return;
            _nextRefresh = now + 5 * Stopwatch.Frequency;
            foreach (ref var place in CollectionsMarshal.AsSpan(_places)) place.Refresh();
            return;
        }
        _layout = (solution, patch.Canvas, patch.View);
        _nextRefresh = now + Stopwatch.Frequency * 3 / 10;
        _places.Clear();
        _nodes.Clear();
        foreach (var (link, line) in patch.Links) _places.Add(new Place(link, line));
        if (solution?.GetNewElement(patch.Canvas) is not { } canvas) return;
        foreach (var element in Minimap.PatchShapes.SourceOf(canvas).GetVisibleDescendents())
        {
            if (element is not Node { IsAnyDefinition: false } node) continue;
            var bounds = node.Bounds;
            _nodes.Add((node, SKRect.Create(bounds.Position.X, bounds.Position.Y, bounds.Size.Width, bounds.Size.Height)));
        }
    }

    /// <summary>Where a link is, and between what. The latter is looked up when it gets visible for the first time.</summary>
    struct Place
    {
        public readonly Link Link;
        public readonly IPolygon Line;
        ImmutableArray<PointF> _points; // vvvv replaces them as a whole, so the same ones mean the same line
        float _left, _top, _right, _bottom;

        public Place(Link link, IPolygon line)
        {
            (Link, Line) = (link, line);
            Refresh();
        }

        public void Refresh()
        {
            var points = Line.Points is ImmutableArray<PointF> { IsDefault: false } own ? own : Line.Points.ToImmutableArray();
            if (points == _points) return;
            _points = points;
            (_left, _top, _right, _bottom) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            foreach (var p in points) (_left, _top, _right, _bottom) = (Math.Min(_left, p.X), Math.Min(_top, p.Y), Math.Max(_right, p.X), Math.Max(_bottom, p.Y));
        }

        public bool IsResolved { get; private set; }
        /// <summary>Where the value comes from. Null if one of the ends is missing.</summary>
        public DataHub? Hub { get; private set; }
        /// <summary>The nodes at the ends. Null if it is something else.</summary>
        public Node? From { get; private set; }
        public Node? To { get; private set; }
        public readonly SKRect? ToArea => To is { Bounds: var b } ? SKRect.Create(b.Position.X, b.Position.Y, b.Size.Width, b.Size.Height) : null;

        public readonly bool IsIn(RectangleF area) => _left <= area.Right && _right >= area.Left && _top <= area.Bottom && _bottom >= area.Top;

        public void Resolve()
        {
            IsResolved = true;
            if (Link.Source is not { } source || Link.Sink is not { } sink) return;
            Hub = (source as ControlPoint)?.ReferencedHub ?? source;
            From = Hub is Pin { IsPinInPatch: false, ParentNode: { } node } ? node : null;
            To = sink is Pin { IsPinInPatch: false, ParentNode: { } target } ? target : null;
        }
    }

    /// <summary>Connects to new nodes, but not to all at once: in a large patch that would take too long for one frame.</summary>
    public void Connect(TimeSpan budget)
    {
        _handle = ActivePatch.Handle;
        if (_waiting.Count == 0) return;
        if (!_isPrepared)
        {
            _isPrepared = true;
            Tracers.Prepare(_waiting.Where(p => p.Hub is null or Pad).Select(p => p.Element));
        }
        var start = Stopwatch.GetTimestamp();
        while (_waiting.TryPeek(out var probe) && Stopwatch.GetElapsedTime(start) < budget)
        {
            _waiting.Dequeue();
            probe.Connected = Stopwatch.GetTimestamp();
            if (probe.Hub != null) probe.Connection = PatchTracer.ListenTo(probe.Hub, null, SymbolRendering.ElementPart.OutgoingPart).Subscribe(probe);
            else if (probe.Element.SelfOrDefinitionOrDocumentPatch is { } patch)
            {
                uint id = patch.Identity;
                if (!_tracers.TryGetValue(id, out var tracer)) _tracers[id] = tracer = PatchTracer.GetOrAdd(id);
                probe.Connection = tracer.Observe(probe.Element.Identity).Subscribe(probe);
            }
        }
    }

    /// <summary>Notices what stopped to change. Returns true if anything did.</summary>
    public bool Settle(long now)
    {
        var any = false;
        foreach (var signal in _signals.Values)
            if (signal.Settle(now)) any |= signal.IsInView; // the map looks for itself
        return any;
    }

    /// <summary>Lets go of everything. From here on nothing is listened to.</summary>
    public void Stop()
    {
        foreach (var probe in _probes.Values) probe.Dispose();
        foreach (var tracer in _tracers.Values) tracer.Dispose();
        _probes.Clear();
        _tracers.Clear();
        _signals.Clear();
        _waiting.Clear();
        _wires.Clear();
        _boxes.Clear();
        _allWires.Clear();
        _allBoxes.Clear();
        // Hold on to nothing of the patch
        _layout = default;
        _places.Clear();
        _places.TrimExcess();
        _nodes.Clear();
        _nodes.TrimExcess();
        _patch = null;
        _handle = null;
        _host = null;
        LastCall = 0;
    }

    public void Dispose() => Stop();

    /// <summary>Whether this call belongs to the instance vvvv shows in the patch.</summary>
    bool IsShown(IVLObject? instance)
    {
        if (instance == null || _handle is not { IsCodePathOrInstanceHandle: true } handle) return true;
        return handle.ObjectIdentity is { } id ? id == instance.Identity : handle.NodePath == instance.Context.Path;
    }

    /// <summary>Hears each call of one node. Runs in the middle of the user's patch, so it does as little as possible.</summary>
    internal sealed class Probe(PatchListener owner, Element element, DataHub? hub) : IObserver<PatchNotification>, IDisposable
    {
        public Element Element => element;
        public DataHub? Hub => hub;
        public List<Signal> Signals { get; } = new(1);
        /// <summary>When it was visible the last time.</summary>
        public int Round { get; set; }
        public IDisposable? Connection { get; set; }
        /// <summary>Since when it is listened to. 0 if not yet.</summary>
        public long Connected { get; set; }
        /// <summary>When it was called the last time. 0 if never.</summary>
        public long LastCall { get; private set; }

        public void OnNext(PatchNotification call)
        {
            if (!call.IsFinal || !owner.IsShown(call.Instance)) return;
            var now = Stopwatch.GetTimestamp();
            owner.LastCall = LastCall = now;
            if (Signals.Count == 0 || hub == null && call.Enter) return; // outputs are known when it leaves
            var host = owner._host ??= AppHost.Current.Services.GetService<RuntimeHost>();
            var frame = host?.Frame ?? 0;
            try
            {
                foreach (var signal in Signals)
                {
                    if (!TryFind(call, signal.Source, out var value)) continue;
                    var (pulsed, isNull, count, isSteady) = (signal.Pulsed, signal.IsNull, signal.Count, signal.IsSteady);
                    signal.Take(value, frame, now);
                    if (pulsed != signal.Pulsed || isNull != signal.IsNull || count != signal.Count && Math.Max(count, signal.Count) >= LiveOverlay.LargeCount || isSteady != signal.IsSteady)
                    {
                        owner.MapNews++;
                        if (signal.IsInView) owner.News++; // drawing the patch again costs much more than the map
                    }
                }
            }
            catch (Exception)
            {
                // A type of the user that can't be compared. Not the patch's problem.
            }
        }

        public void OnError(Exception error) { }
        public void OnCompleted() { }

        public void Dispose()
        {
            Connection?.Dispose();
            Connection = null;
        }
    }

    static bool s_isRaw = true;

    static bool TryFind(PatchNotification call, uint id, out object? value)
    {
        if (s_isRaw && !call.WasModified) // while an IOBox is dragged, vvvv replaces the value on the way
        {
            try
            {
                foreach (var (key, found) in RawValues(call))
                {
                    if (key != id) continue;
                    value = found;
                    return true;
                }
                value = null;
                return false;
            }
            catch (MissingFieldException)
            {
                s_isRaw = false; // another vvvv version: the slower way
            }
        }
        return call.Values.TryGetValue(id, out value);
    }

    /// <summary>The values as vvvv collected them. The public property builds a dictionary for each call of each node.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "FRawValues")]
    static extern ref KeyValuePair<uint, object>[] RawValues(PatchNotification call);
}
