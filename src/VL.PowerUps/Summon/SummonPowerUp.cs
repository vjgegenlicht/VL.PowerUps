using System.Diagnostics;
using VL.Core;
using VL.Core.Import;
using VL.Lang.Symbols;
using VL.Model;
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
    const int MaxRows = 12, MaxAtOnce = 200;

    internal static readonly KeyShortcut OpenKey = KeyShortcut.Define("Summon.Open", "Summon", "Type a node", Keys.Tab);

    internal static SummonPowerUp? Instance { get; private set; }

    readonly PatchSelection _selection = new();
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
    List<Library> _libraries = []; // not used by the document
    string _own = ""; // the document itself, as a library
    string _last = ""; // what was typed the last time
    readonly List<NodeEntry> _chosen = new(); // to be placed together
    string? _above; // the node whose usual followers come first
    NodeName? _aboveName;
    List<NodeName> _following = [];
    List<NodeName> _guessed = []; // what follows other nodes, if this one is hardly known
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
            if (!isOn) Forget();
        }
        if (_surface is not { } surface) return;
        if (surface.IsDisposed || !surface.Focused || ActivePatch.Current?.Control != surface || PendingLink.Current?.Handler != _handler) Close();
        else if (!_isReady) Prepare();
        else if (++_frames % 30 == 0) LookForChanges();
    }

    /// <summary>Switched off, nothing of it stays in memory.</summary>
    void Forget()
    {
        (_learning, _usage, _shelf, _look) = (null, null, null, null);
        (_libraries, _following, _guessed) = ([], [], []);
        Habits.Forget();
        NodeIndex.Forget();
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
        (_surface, _patch, _canvas, _place, _free) = (surface, patch, canvas, at, at);
        (_subject, _isByKeys, _swallowed, _turn) = (null, false, Keys.None, default);
        _handler = PendingLink.Current?.Handler;
        _mouse = place;
        _text = "";
        _usage ??= new();
        if (_shelf is not { IsCurrent: true }) _shelf = new();
        if (Options.StartsOver.Value == "all")
        {
            if (_shelf.Bank > 0) _resting = _shelf.Bank;
            _shelf.Rest();
        }
        ReadLabels();
        _learning = Habits.Get();
        _own = Path.GetFileNameWithoutExtension(patch.Document.FilePath ?? "");
        ReadLibraries(patch.Document);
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
        _seen = solution;
        (_above, _aboveName) = (null, null);
        var node = spot.Kind is SpotKind.After or SpotKind.Between && spot.Source is Pin { ParentNode: { IsAnyDefinition: false } before } ? before : null;
        if (node != null) SetAbove(node);
        return node;
    }

    void SetAbove(Node node)
    {
        if (node.NodeReference == null) return;
        _aboveName = NodeName.Of(node);
        _above = _aboveName.Value.Name;
    }

    /// <summary>With the link in the hand, whichever end it hangs on.</summary>
    internal bool OpenWithLink()
    {
        if (!_isFiltering || PendingLink.Current is not { } link || ActivePatch.Current?.Control is not SkiaControl surface) return false;
        if (VLSession.Instance?.CurrentSolution?.GetNewElement(link.Start.DataHub) is not { } hub) return false;
        return Open(surface, link.IsUpwards ? Spot.Before(hub) : Spot.After(hub), surface.PointToClient(Cursor.Position));
    }

    /// <summary>Someone starts to type with a link in the hand.</summary>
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
        if (_text.Length > 0) _last = _text;
        if (!surface.IsDisposed) surface.Invalidate();
        (_surface, _patch, _canvas, _handler, _search, _index, _reading, _spot, _isPressed, _isReady) = (null, null, null, null, null, null, null, Spot.Free, false, false);
        _shelf?.Close();
        (_inside, _isRemoving) = (null, false);
        _labels.Clear();
        _chosen.Clear();
        _areas.Clear();
        _hovered = null;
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
            _guessed = [];
            if (habits != null && _aboveName is { } known && _spot.Source is Pin { IsInput: false } output)
            {
                var others = habits.AfterAny(output.Name);
                _guessed = others.Select(m => m.Node).Where(n => !after.ContainsKey(n)).Distinct().ToList();
                if (_spot.Kind == SpotKind.After) _spot.Expect(habits.After(known).Where(m => m.Output == output.Name).Concat(others));
            }
            ReadLabels();
            _search = new Search(_index, habits, _usage!, after, _filters, _shelf!) { Kind = _kind };
            if (!_shelf!.KnowsLibraries) _shelf.Know(_index.Filters.Where(f => f.IsLibrary).Select(f => f.Library).Concat(_libraries.Where(l => l.IsInstalled).Select(l => l.Id)));
        }
        Refresh();
        Arrive();
        if (_takesSoon is { } goesOn) Take(goesOn);
        _takesSoon = null;
    }

    // ---- While it is open, a library can arrive, or vvvv is done with compiling one

    Solution? _seen;
    int _installed, _frames;

    void ReadLibraries(Document document)
    {
        _libraries = Libraries.Missing(document);
        _installed = Libraries.InstalledCount;
    }

    void LookForChanges()
    {
        if (_isAdding || VLSession.Instance?.CurrentSolution is not { } solution) return;
        if (_look is { IsCompleted: true } look)
        {
            _look = null;
            if (look.IsCompletedSuccessfully && look.Result != _index && _patch is { IsDataflow: true })
            {
                // Like opening it again, but the text and the place in the list stay
                var current = _current;
                (_reading, _isReady) = (look, false);
                Prepare();
                Select(current);
            }
            return;
        }
        var isOther = Libraries.InstalledCount != _installed;
        if (!isOther && ReferenceEquals(solution, _seen) || _look != null) return;
        _seen = solution;
        if (solution.GetNewElement(_patch!) is not { } patch) return;
        ReadLibraries(patch.Document);
        var scope = patch.GetResolver().Scope;
        if (patch.IsDataflow) _look = Task.Run(() => NodeIndex.Of(scope));
        if (isOther && _text.Length == 0 && _current == 0) Refresh();
    }

    Task<NodeIndex>? _look;

    public void Dispose()
    {
        Close();
        if (_isFiltering) Application.RemoveMessageFilter(this);
        _isFiltering = false;
        if (Instance == this) Instance = null;
    }
}
