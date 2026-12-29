using System.Diagnostics;
using VL.Core;
using VL.Core.Import;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Combo;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Summon;

/// <summary>
/// A fast way to place nodes, IO boxes, pins and all the rest: a key, a few letters, Enter. It is drawn into the patch, so nothing has to open, and a link in the hand stays there.
/// It looks at what is under the mouse: a link gets the node into it, and a node gets another one in its place. What is chosen shows up in the patch before it is taken.
/// vvvv's own node browser stays as it is, and one key hands over to it. As long as this one is closed, it only looks at keys and double clicks that go to the patch.
/// </summary>
[ProcessNode(Name = "Summon")]
public sealed partial class SummonPowerUp : IMessageFilter, IDisposable
{
    const int MaxRows = 11, MaxTried = 1500, MaxFitting = 100, MaxAtOnce = 200;

    internal static readonly KeyShortcut OpenKey = KeyShortcut.Define("Summon.Open", "Summon", "Type a node", Keys.Tab);

    internal static SummonPowerUp? Instance { get; private set; }

    enum RowKind { Node, Thing, Filter, Library, All }
    readonly record struct Row(RowKind Kind, NodeEntry? Entry = null, Filter Filter = default, string? Note = null, Thing? Thing = null, string? Library = null);

    readonly PatchSelection _selection = new();
    readonly List<Filter> _filters = new(); // a library stays when it closes
    readonly Stack<Filter[]> _before = new(); // the filters one had, to go back
    Usage? _usage;

    SkiaControl? _surface; // null: closed
    object? _handler; // vvvv's link, if there is one
    Spot _spot = Spot.Free;
    Patch? _patch;
    Canvas? _canvas;
    PointF _place;
    string _text = "";
    Task<NodeIndex>? _reading;
    Task<Habits>? _learning;
    NodeIndex? _index;
    Search? _search;
    List<Thing> _things = [];
    List<string> _libraries = []; // installed, but not used by the document
    string? _above; // the node whose usual followers come first
    NodeName? _aboveName;
    List<NodeName> _following = [];
    List<NodeEntry> _found = [];
    readonly List<Row> _rows = new();
    int _current, _first;
    bool _isFiltering, _isReady;
    string? _message;

    public SummonPowerUp() => Instance = this;

    public void Update()
    {
        var isOn = PowerUpInfo.Summon.IsOn;
        if (isOn != _isFiltering)
        {
            if (isOn) Application.AddMessageFilter(this);
            else Application.RemoveMessageFilter(this);
            _isFiltering = isOn;
            Close();
        }
        if (_surface is not { } surface) return;
        if (surface.IsDisposed || !surface.Focused || ActivePatch.Current?.Control != surface || PendingLink.Current?.Handler != _handler) Close();
        else if (!_isReady) Prepare();
    }

    /// <summary>vvvv edits labels and values in the same window, then the key belongs to the text.</summary>
    static bool IsEditingText(Control surface) => surface.GetType().GetProperty("HasFocus")?.GetValue(surface) is not false;

    /// <param name="spot">Null: what is under the mouse.</param>
    bool Open(SkiaControl surface, Spot? spot, Point place)
    {
        if (ActivePatch.Current is not { } active || active.Control != surface || VLSession.Instance?.CurrentSolution is not { } solution) return false;
        var at = active.ToPatch(place);
        if (solution.GetNewElement(active.Canvas) is not { } canvas || ActivePatch.PatchAt(at) is not { } there || solution.GetNewElement(there) is not { } patch) return false;
        Close();
        (_surface, _patch, _canvas, _place) = (surface, patch, canvas, at);
        _handler = PendingLink.Current?.Handler;
        _text = "";
        _usage ??= new();
        _learning = Habits.Get();
        _libraries = Libraries.Missing(patch.Document);
        var node = Go(spot ?? (patch.IsDataflow ? Spot.At(active, canvas, at) : Spot.Free), solution);
        if (node == null && spot == null && patch.IsDataflow)
        {
            _selection.Update();
            if (_selection.Elements.Take(2).ToList() is [Node selected] && solution.GetNewElement(selected) is { IsAnyDefinition: false } current) SetAbove(current);
        }
        surface.OnRender += Render;
        surface.Invalidate();
        return true;
    }

    /// <summary>The next node goes there. Returns the node before it.</summary>
    Node? Go(Spot spot, Solution solution)
    {
        var patch = solution.GetNewElement(_patch!)!;
        (_spot, _patch) = (spot, patch);
        (_current, _first, _message, _search, _index, _isReady, _takesSoon) = (0, 0, null, null, null, false, null);
        _rows.Clear();
        _found = [];
        _things = Things.For(patch, spot);
        // Only definitions there, so no nodes
        _kind = patch.IsDataflow ? NodeKind.All : NodeKind.New;
        var scope = patch.GetResolver().Scope;
        _reading = patch.IsDataflow ? Task.Run(() => NodeIndex.Of(scope)) : null;
        (_above, _aboveName) = (null, null);
        var node = spot.Kind is SpotKind.After or SpotKind.Between && spot.Source is Pin { ParentNode: { IsAnyDefinition: false } before } ? before : null;
        if (node != null) SetAbove(node);
        return node;
    }

    void SetAbove(Node node)
    {
        if (node.NodeReference == null) return;
        _aboveName = ComboPowerUp.NameOf(node);
        _above = _aboveName.Value.Name;
    }

    /// <summary>With the link in the hand, whichever end it hangs on.</summary>
    internal bool OpenWithLink()
    {
        if (!_isFiltering || PendingLink.Current is not { } link || ActivePatch.Current?.Control is not SkiaControl surface) return false;
        if (VLSession.Instance?.CurrentSolution?.GetNewElement(link.Start.DataHub) is not { } hub) return false;
        return Open(surface, link.IsUpwards ? Spot.Before(hub) : Spot.After(hub), surface.PointToClient(Cursor.Position));
    }

    /// <summary>Someone starts to type while the ring of <see cref="ComboPowerUp"/> is open.</summary>
    internal bool Continue(ref Message m)
    {
        if (!IsText(m) || !OpenWithLink()) return false;
        Translate(m);
        return true;
    }

    void Close()
    {
        if (_surface is not { } surface) return;
        surface.OnRender -= Render;
        if (!surface.IsDisposed) surface.Invalidate();
        (_surface, _patch, _canvas, _handler, _search, _index, _reading, _spot, _isPressed, _isReady) = (null, null, null, null, null, null, null, Spot.Free, false, false);
        // To stay in a library is a way to work. A category was meant for this time.
        _filters.RemoveAll(f => !f.IsLibrary);
        _before.Clear();
        if (_filters.Count > 0) _before.Push([]);
        _rows.Clear();
        _found = [];
        _things = [];
    }

    /// <summary>The nodes are read in the background. Nearly always that's done in the next frame.</summary>
    void Prepare()
    {
        if (_isAdding || _reading is { IsCompleted: false } || _learning is not { IsCompleted: true } learning) return;
        if (_reading is { IsCompletedSuccessfully: false } failed)
        {
            Trace.TraceError($"VL.PowerUps, Summon: {failed.Exception}");
            Close();
            return;
        }
        _isReady = true;
        if (_reading != null)
        {
            _index = _reading.Result;
            var habits = learning.IsCompletedSuccessfully ? learning.Result : null;
            var after = new Dictionary<NodeName, int>();
            if (habits != null && _aboveName is { } above)
                foreach (var move in habits.After(above).OrderByDescending(m => _spot.Source != null && m.Output == _spot.Source.Name)) after.TryAdd(move.Node, after.Count);
            _following = after.OrderBy(a => a.Value).Select(a => a.Key).ToList();
            _search = new Search(_index, habits, _usage!, after, _filters) { Kind = _kind };
        }
        Refresh();
        if (_takesSoon is { } goesOn) Take(goesOn);
        _takesSoon = null;
    }

    // ---- The list

    void Refresh()
    {
        if (!_isReady) return;
        (_current, _first) = (0, 0);
        _rows.Clear();
        _found = [];
        var text = _text.Trim();
        if (text.Length > 0) Search(text);
        else if (_kind == NodeKind.New) _rows.AddRange(_things.Select(t => new Row(RowKind.Thing, Thing: t)));
        else if (_filters.Count > 0 && (_spot.Kind != SpotKind.Instead || _filters.Exists(f => !f.IsLibrary))) Browse(); // the other versions of a node are what one looks for first
        else Suggest();
        if (_spot.Kind == SpotKind.Free && _filters.Exists(f => !f.IsLibrary) && Together.Count() is > 1 and <= MaxAtOnce)
        {
            _rows.Insert(0, new Row(RowKind.All));
            _current = _rows.Count > 1 ? 1 : 0; // seen, but not what Enter takes
        }
        _surface?.Invalidate();
    }

    /// <summary>Nothing typed yet.</summary>
    void Suggest()
    {
        if (_search == null) return;
        if (_spot.Node is { } old)
        {
            // Its other versions first, then what else there is of its kind
            var name = ComboPowerUp.NameOf(old);
            foreach (var entry in _search.Relatives(name).Take(40)) _rows.Add(new Row(RowKind.Node, entry, Note: entry.Category == name.Category ? "" : null));
            return;
        }
        foreach (var (names, note) in new[] { (_following, $"often after {_above}"), (_usage!.Recent.ToList(), "recent") })
        {
            var count = 0;
            foreach (var name in names)
            {
                if (count == 5) break;
                if (_index!.Find(name) is not { } entry || _rows.Exists(r => r.Entry == entry) || _kind != NodeKind.All && entry.Kind != _kind || _spot.PinsFor(entry) == null) continue;
                _rows.Add(new Row(RowKind.Node, entry, Note: note));
                count++;
            }
        }
        if (_kind != NodeKind.All) return;
        if (_spot.Kind != SpotKind.Free && _things.Count > 0) _rows.Add(new Row(RowKind.Thing, Thing: _things[0]));
        _rows.AddRange(_index!.Filters.Where(f => f.IsLibrary && f.Count > 1).Select(f => new Row(RowKind.Filter, Filter: f)));
    }

    /// <summary>What is in the library or category: the next categories, then its own nodes.</summary>
    void Browse()
    {
        if (_search == null) return;
        _found = _search.Find("").ConvertAll(f => f.Entry);
        var (folders, own, category) = Summon.Search.Level(_found, _filters.Find(f => !f.IsLibrary).Name ?? "");
        _rows.AddRange(folders.Select(f => new Row(RowKind.Filter, Filter: f, Note: category.Length > 0 && f.Name.Length > category.Length ? f.Name[(category.Length + 1)..] : f.Name)));
        _rows.AddRange(own.Where(e => _spot.PinsFor(e) != null).Select(e => new Row(RowKind.Node, e, Note: "")));
    }

    void Search(string text)
    {
        var found = _search?.Find(text) ?? [];
        if (_spot.Kind is not (SpotKind.Free or SpotKind.Instead)) found = Fitting(found);
        _found = found.ConvertAll(f => f.Entry);
        var things = _kind is NodeKind.All or NodeKind.New && _filters.Count == 0 ? Things.Find(_things, text).OrderByDescending(t => t.Score).ToList() : [];
        // Two lists, both with the best one first
        var next = 0;
        foreach (var (entry, score) in found)
        {
            while (next < things.Count && things[next].Score > score) Add(things[next++].Thing);
            if (things is not [{ Score: > 300 }, ..] || entry.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)) _rows.Add(new Row(RowKind.Node, entry)); // a value isn't part of a name
        }
        while (next < things.Count) Add(things[next++].Thing);

        // One place below the best one, so that Enter still takes that. But whoever types the name of a library means it.
        var isExact = _rows is [{ Kind: RowKind.Node, Entry.Name: var name }, ..] && name.Equals(text, StringComparison.OrdinalIgnoreCase) || things is [{ Score: > 100 }, ..];
        var filters = new List<Filter>();
        if (_kind != NodeKind.New && _search != null)
        {
            filters = _search.FiltersFor(text).Where(f => f.Count > 1).ToList();
            var isMeant = !isExact && filters is [{ IsLibrary: true, Name: var library }, ..] && IsNameOf(library, text);
            _rows.InsertRange(isMeant ? 0 : Math.Min(1, _rows.Count), filters.Select(f => new Row(RowKind.Filter, Filter: f)));
        }
        if (_filters.Count > 0 || _spot.Kind == SpotKind.Instead) return;
        if (text.Length > 2 && _kind == NodeKind.All)
        {
            var missing = _libraries.Where(l => l.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderByDescending(l => IsNameOf(l, text)).ThenBy(l => l.Length).Take(3).Select(l => new Row(RowKind.Library, Library: l)).ToList();
            _rows.InsertRange(missing.Count > 0 && !isExact && IsNameOf(missing[0].Library!, text) && !filters.Exists(f => IsNameOf(f.Name, text)) ? 0 : Math.Min(3, _rows.Count), missing);
        }
        // No node is called like this, so maybe something should be
        if (!isExact && !things.Exists(t => t.Thing.Text != null) && (_kind == NodeKind.New || _patch!.IsDataflow))
            foreach (var thing in Things.Named(_things, text))
                if (_kind == NodeKind.New || thing.Kind is ThingKind.NewNode or ThingKind.Input or ThingKind.Output or ThingKind.Comment) Add(thing);

        void Add(Thing thing) => _rows.Add(new Row(RowKind.Thing, Thing: thing));
        static bool IsNameOf(string library, string text) => library.Equals(text, StringComparison.OrdinalIgnoreCase) || library.EndsWith("." + text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Only as many as can be looked at. Whether types fit takes longer than all the rest, so it stops in time.</summary>
    List<(NodeEntry Entry, float Score)> Fitting(List<(NodeEntry Entry, float Score)> found)
    {
        var fitting = new List<(NodeEntry, float)>();
        var start = Stopwatch.GetTimestamp();
        foreach (var candidate in found.Take(MaxTried))
        {
            if (_spot.PinsFor(candidate.Entry) != null) fitting.Add(candidate);
            if (fitting.Count == MaxFitting || Stopwatch.GetElapsedTime(start).TotalMilliseconds > (fitting.Count < MaxRows ? 40 : 10)) break;
        }
        return fitting;
    }

    void Move(int by)
    {
        if (_rows.Count == 0) return;
        _current = Math.Abs(by) == 1 ? (_current + by + _rows.Count) % _rows.Count : Math.Clamp(_current + by, 0, _rows.Count - 1);
        _surface?.Invalidate();
    }

    void SetText(string text)
    {
        (_text, _message) = (text, null);
        Refresh();
        _surface?.Invalidate();
    }

    void AddFilter(Filter filter)
    {
        _before.Push(_filters.ToArray());
        // A category replaces another one: only one of them can be meant
        _filters.RemoveAll(f => f.IsLibrary == filter.IsLibrary);
        _filters.Add(filter);
        _text = "";
        Show(NodeKind.All); // maybe there is none of that kind in it
    }

    /// <summary>One step back: the last filter, then the place.</summary>
    void GoBack()
    {
        if (_filters.Count > 0)
        {
            var before = _before.Count > 0 ? _before.Pop() : [];
            _filters.Clear();
            _filters.AddRange(before);
            SetText("");
        }
        else if (_spot.Kind != SpotKind.Free && _handler == null && VLSession.Instance?.CurrentSolution is { } solution) Go(Spot.Free, solution);
        _surface?.Invalidate();
    }

    static readonly NodeKind[] s_kinds = Enum.GetValues<NodeKind>();
    NodeKind _kind;

    void Show(NodeKind kind)
    {
        if (_patch is { IsDataflow: false }) kind = NodeKind.New;
        _kind = kind;
        if (_search != null) _search.Kind = kind;
        Refresh();
        _surface?.Invalidate();
    }

    void Step(int by) => Show(s_kinds[((int)_kind + by + s_kinds.Length) % s_kinds.Length]);

    public void Dispose()
    {
        Close();
        if (_isFiltering) Application.RemoveMessageFilter(this);
        _isFiltering = false;
        if (Instance == this) Instance = null;
    }
}
