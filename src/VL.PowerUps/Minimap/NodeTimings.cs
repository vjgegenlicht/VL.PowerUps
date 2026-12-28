using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using VL.Core;
using VL.Lang.Platforms;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>
/// Measures how long the nodes of a patch take per frame, summed up over all instances of the patch.
/// It listens to the same trace that vvvv shows in the tooltip of a node. vvvv only writes that trace while
/// someone holds on to the tracer of the patch, so after <see cref="Stop"/> the patch runs at full speed again.
/// </summary>
sealed class NodeTimings : IDisposable
{
    readonly Dictionary<ElementId, Probe> _probes = new();
    readonly Dictionary<uint, PatchTracer> _tracers = new();
    readonly Queue<(ElementId Key, Node Node)> _waiting = new();
    readonly Dictionary<ElementId, int> _parts = new(); // how many definitions a group had
    readonly List<Node> _untraced = new();
    bool _isPrepared;
    ulong _userFrame, _editorFrame;
    RuntimeHost? _host; // that runs the patch, known as soon as a node was called

    /// <summary>Number of nodes that are measured.</summary>
    public int Count => _probes.Count;

    /// <summary>Average time per frame in milliseconds. Null if the node wasn't called yet.</summary>
    public double? Of(ElementId node) => _probes.TryGetValue(node, out var probe) ? probe.Average : null;

    /// <summary>Measures the nodes of this patch from now on, instead of the ones before.</summary>
    public void Follow(PatchShapes shapes)
    {
        foreach (var (id, probe) in _probes)
        {
            if (shapes.Elements.ContainsKey(id)) continue;
            probe.Dispose();
            _probes.Remove(id);
        }
        _waiting.Clear();
        _untraced.Clear();
        _host = null;
        foreach (var element in shapes.Elements.Values)
            if (element is Node { IsAnyDefinition: false } node && !_probes.ContainsKey(node.Identity)) _waiting.Enqueue((node.Identity, node));
        foreach (var definition in shapes.Definitions)
        {
            // The definitions of a group share one probe. It runs while any of them does, so what one calls of another doesn't count twice.
            var key = definition.Element.Identity;
            var nodes = DefinitionsIn(definition.Element);
            if (!shapes.IsPreCompiled) _untraced.AddRange(nodes.Where(n => n.SinglePatch is { IsDebug: false }));
            if (_probes.TryGetValue(key, out var probe))
            {
                if (_parts[key] == nodes.Count) continue;
                probe.Dispose();
                _probes.Remove(key);
            }
            _parts[key] = nodes.Count;
            foreach (var part in nodes) _waiting.Enqueue((key, part));
        }
        _isPrepared = false;
    }

    /// <summary>The definition itself, or all that are in a group.</summary>
    static List<Node> DefinitionsIn(Compound element)
    {
        var result = new List<Node>();
        var stack = new Stack<Compound>();
        if (element is not Node self) stack.Push(element);
        else if (self.SinglePatch is { } own)
        {
            result.Add(self);
            stack.Push(own);
        }
        while (stack.TryPop(out var compound))
            foreach (var child in compound.Children)
            {
                if (child is Canvas or Patch) stack.Push((Compound)child);
                else if (child is Node { IsAnyDefinition: true, IsProcessDefinition: false, SinglePatch: { } patch } node)
                {
                    result.Add(node);
                    stack.Push(patch);
                }
            }
        return result;
    }

    /// <summary>
    /// vvvv only builds the trace into patches that were opened once. This does for the definitions what opening them would do:
    /// it compiles them again, without a step in the undo history and without a change to the file.
    /// </summary>
    public void TraceDefinitions()
    {
        if (_untraced.Count == 0 || Control.MouseButtons != MouseButtons.None) return; // not in the middle of a drag
        var session = VLSession.Instance;
        if (session?.CurrentSolution is not { } solution) return;
        var before = solution;
        foreach (var definition in _untraced)
        {
            if (solution.GetNewElement(definition) is not { SinglePatch: { IsDebug: false } patch } current) continue;
            var isSaved = current.Document.IsSaved;
            solution = patch.WithIsDebug(true).Document.WithIsSaved(isSaved).Solution;
        }
        _untraced.Clear();
        if (solution != before) _ = session.UpdateAsync(solution, SolutionUpdateKind.TweakLast);
    }

    /// <summary>Connects to new nodes, but not to all at once: in a large patch that would take too long for one frame.</summary>
    public void Connect(TimeSpan budget)
    {
        if (_waiting.Count == 0) return;
        if (!_isPrepared)
        {
            _isPrepared = true;
            Tracers.Prepare(_waiting.Select(w => Traced(w.Node)).OfType<Element>());
        }
        var start = Stopwatch.GetTimestamp();
        while (_waiting.TryPeek(out var next) && Stopwatch.GetElapsedTime(start) < budget)
        {
            _waiting.Dequeue();
            var element = Traced(next.Node);
            if (element?.SelfOrDefinitionOrDocumentPatch is not { } patch) continue;
            uint patchId = patch.Identity;
            if (!_tracers.TryGetValue(patchId, out var tracer)) _tracers[patchId] = tracer = PatchTracer.GetOrAdd(patchId);
            if (!_probes.TryGetValue(next.Key, out var probe)) _probes[next.Key] = probe = new Probe(this);
            probe.Connections.Add(tracer.Observe(element.Identity).Subscribe(probe));
        }
    }

    /// <summary>vvvv traces a call of a definition as its patch.</summary>
    static Element? Traced(Node node) => node.IsAnyDefinition ? node.SinglePatch : node;

    /// <summary>Updates the averages. Returns false if the patch didn't run since the last time.</summary>
    public bool Sample()
    {
        var session = VLSession.Instance;
        var userFrame = session?.UserRuntime?.Frame ?? 0;
        var editorFrame = session?.EditorRuntime?.Frame ?? 0;
        var isEditor = _host != null && _host == session?.EditorRuntime;
        var (now, before) = isEditor ? (editorFrame, _editorFrame) : (userFrame, _userFrame);
        (_userFrame, _editorFrame) = (userFrame, editorFrame);
        // Starts at 0 again when the runtime gets restarted
        var frames = now > before ? now - before : 0;
        var hasRun = false;
        foreach (var probe in _probes.Values) hasRun |= probe.Sample(frames);
        return hasRun;
    }

    /// <summary>Lets go of everything. From here on nothing is measured.</summary>
    public void Stop()
    {
        foreach (var probe in _probes.Values) probe.Dispose();
        foreach (var tracer in _tracers.Values) tracer.Dispose();
        _probes.Clear();
        _tracers.Clear();
        _waiting.Clear();
        _parts.Clear();
        _untraced.Clear();
        _host = null;
    }

    public void Dispose() => Stop();

    /// <summary>Takes the time of one node. Runs in the middle of the user's patch, so it does as little as possible.</summary>
    sealed class Probe(NodeTimings owner) : IObserver<PatchNotification>, IDisposable
    {
        int _depth;
        long _start, _time;
        bool _called;

        public List<IDisposable> Connections { get; } = new(1);
        public double? Average { get; private set; }

        public void OnNext(PatchNotification notification)
        {
            var now = Stopwatch.GetTimestamp();
            if (notification.Enter)
            {
                if (!notification.IsFinal) return; // comes twice, the second one is closer to the node
                owner._host ??= AppHost.Current.Services.GetService<RuntimeHost>();
                if (_depth++ == 0) _start = Stopwatch.GetTimestamp();
            }
            else if (_depth > 0 && --_depth == 0) // recursive calls are part of the outermost one
            {
                _time += now - _start;
                _called = true;
            }
        }

        public bool Sample(ulong frames)
        {
            var (time, called) = (_time, _called);
            (_time, _called) = (0, false);
            _depth = 0; // we are between two frames, so an open call was ended by an exception
            if (frames == 0) return false;
            if (!called && Average == null) return false;
            var latest = time * 1000.0 / Stopwatch.Frequency / frames;
            Average = Average is { } average ? average + (latest - average) * 0.4 : latest;
            return called;
        }

        public void OnError(Exception error) { }
        public void OnCompleted() { }
        public void Dispose() => Connections.ForEach(c => c.Dispose());
    }
}
