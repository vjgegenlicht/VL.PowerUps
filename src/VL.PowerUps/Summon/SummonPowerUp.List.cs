using System.Diagnostics;
using VL.Model;

namespace VL.PowerUps.Summon;

public sealed partial class SummonPowerUp
{
    const int MaxTried = 1500, MaxFitting = 100, FewFound = 5, Usual = 6;

    enum RowKind { Node, Thing, Filter, Library, All, Up, Aspect, Title }

    /// <param name="Filter">A library or folder to step into.</param>
    /// <param name="Aspect">Lists the nodes that are marked like this. The note says how many.</param>
    readonly record struct Row(RowKind Kind, NodeEntry? Entry = null, Filter Filter = default, string? Note = null, Thing? Thing = null, Library? Library = null, Aspect Aspect = default);

    readonly List<Row> _rows = new();
    List<NodeEntry> _found = [];
    int _current, _first;
    NodeKind _kind;
    static readonly NodeKind[] s_kinds = Enum.GetValues<NodeKind>();

    void Refresh()
    {
        if (!_isReady) return;
        (_current, _first, _asked) = (0, 0, null);
        _rows.Clear();
        _found = [];
        var text = _text.Trim();
        if (text.Length > 0) Search(text);
        else if (_kind == NodeKind.New) _rows.AddRange(_things.Select(t => new Row(RowKind.Thing, Thing: t)));
        else if (_kind == NodeKind.Starred || _filters.Count > 0 && (_spot.Kind != SpotKind.Instead || _filters.Exists(f => !f.IsLibrary))) Browse(); // the other versions of a node are what one looks for first
        else Suggest();
        Select(_rows.FindIndex(r => r.Kind is not (RowKind.Title or RowKind.Up or RowKind.All))); // those are seen, but not what Enter takes
        _surface?.Invalidate();
    }

    void Title(string text) => _rows.Add(new Row(RowKind.Title, Note: text));

    /// <summary>Nodes with a title above, if any of them can be used here.</summary>
    /// <returns>How many.</returns>
    int AddNodes(string title, IEnumerable<NodeName> names, int max)
    {
        var count = 0;
        foreach (var name in names)
        {
            if (count == max) break;
            if (_index!.Find(name) is not { } entry || !_search!.IsIn(entry) || _rows.Exists(r => r.Entry == entry) || _spot.PinsFor(entry) == null) continue;
            if (count++ == 0) Title(title);
            _rows.Add(new Row(RowKind.Node, entry));
        }
        return count;
    }

    IEnumerable<NodeName> Stars => _shelf!.Stars.OrderByDescending(_usage!.Count).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Nothing typed yet.</summary>
    void Suggest()
    {
        if (_search == null) return;
        if (_spot.Node is { } old)
        {
            // Its other versions first, then what else there is of its kind
            var name = NodeName.Of(old);
            foreach (var entry in _search.Relatives(name).Take(40)) _rows.Add(new Row(RowKind.Node, entry));
            return;
        }
        var known = AddNodes($"Usually after {_above}", _following, Usual);
        if (known < Usual) AddNodes($"Often after {_spot.Source?.Name} of other nodes", _guessed, Usual - known);
        AddNodes("Starred", Stars, 6);
        AddNodes("Lately", _usage!.Recent, 5);
        if (_kind != NodeKind.All) return;
        if (_spot.Kind != SpotKind.Free && _things.Count > 0) _rows.Add(new Row(RowKind.Thing, Thing: _things[0]));
        // The new ones first, that's what one is curious about. Then those of the user.
        Title("Libraries");
        _rows.AddRange(_index!.Filters.Where(f => f.IsLibrary && f.Count > 1).OrderByDescending(f => _shelf!.IsNew(f.Library)).ThenByDescending(f => f.Library == _own).Select(f => new Row(RowKind.Filter, Filter: f)));
        if (_libraries.Exists(l => l.IsInstalled)) Title("Installed, not in this document");
        _rows.AddRange(_libraries.Where(l => l.IsInstalled).OrderByDescending(l => _shelf!.IsNew(l.Id)).Select(l => new Row(RowKind.Library, Library: l)));
    }

    /// <summary>What is in the libraries and folders: the next folders, then the nodes that are right there.</summary>
    void Browse()
    {
        if (_search == null) return;
        _found = _search.Find("").ConvertAll(f => f.Entry);
        if (_kind == NodeKind.Starred)
        {
            foreach (var entry in _found.Where(e => _spot.PinsFor(e) != null).OrderByDescending(e => _usage!.Count(e.Id))) _rows.Add(new Row(RowKind.Node, entry));
            return;
        }
        if (Inside is { } label)
        {
            _rows.Add(new Row(RowKind.Up, Note: _search.Up(label.Filter)?.Name ?? "All nodes"));
            if (!label.Filter.IsLibrary && _spot.Kind == SpotKind.Free && Together.Count() is > 1 and <= MaxAtOnce) _rows.Add(new Row(RowKind.All));
            if (label.Filter.IsLibrary)
            {
                AddNodes($"Usually after {_above}", _following, 3);
                AddNodes("Starred", Stars, 5);
                if (_rows.Exists(r => r.Kind == RowKind.Title)) Title("All of it");
            }
        }
        foreach (var filter in _filters)
        {
            var (folders, own, category) = Summon.Search.Level(_filters.Count == 1 ? _found : _found.FindAll(filter.Has), filter.Library, filter.Category);
            if (_filters.Count > 1) Title(filter.Name);
            _rows.AddRange(folders.Select(f => new Row(RowKind.Filter, Filter: f, Note: category.Length > 0 && f.Category.Length > category.Length ? f.Category[(category.Length + 1)..] : f.Category)));
            _rows.AddRange(own.Where(e => _spot.PinsFor(e) != null).Select(e => new Row(RowKind.Node, e, Note: "")));
        }
        AddAside(_found.Count == 0);
    }

    void Search(string text)
    {
        var isFree = _spot.Kind is SpotKind.Free or SpotKind.Instead;
        var found = _search?.Find(text) ?? [];
        if (!isFree) found = Fitting(found);
        _found = found.ConvertAll(f => f.Entry);
        var words = _search?.Words ?? text;
        var hasTypes = words.Length != text.Length;
        var things = _kind is NodeKind.All or NodeKind.New && !hasTypes ? Things.Find(_things, text).OrderByDescending(t => t.Score).ToList() : [];
        // Two lists, both with the best one first
        var next = 0;
        foreach (var (entry, score) in found)
        {
            while (next < things.Count && things[next].Score > score) Add(things[next++].Thing);
            if (things is not [{ Score: > 300 }, ..] || entry.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)) _rows.Add(new Row(RowKind.Node, entry)); // a value isn't part of a name
        }
        while (next < things.Count) Add(things[next++].Thing);

        var isExact = _rows is [{ Kind: RowKind.Node, Entry.Name: var name }, ..] && name.Equals(text, StringComparison.OrdinalIgnoreCase) || things is [{ Score: > 100 }, ..];
        List<Library> missing = _kind != NodeKind.All || _spot.Kind == SpotKind.Instead || hasTypes || text.Length < 3 ? []
            : _libraries.Where(l => l.Id.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderByDescending(l => IsNameOf(l.Id, text)).ThenBy(l => l.Id.Length).ToList();
        if (_kind != NodeKind.New && !hasTypes) AddPlaces(text, isExact, missing.FindAll(l => l.IsInstalled));
        if (_kind != NodeKind.New && things is not [{ Score: > 300 }, ..]) // not for a value
        {
            AddAside(_found.Count < FewFound);
            // A label that is still on must not hide what one looks for
            if (_filters.Count > 0 && _search!.Find(text, isElsewhere: true) is { Count: > 0 } others)
            {
                if (!isFree) others = Fitting(others);
                if (others.Count > 0) Title("Elsewhere");
                foreach (var (entry, _) in others.Take(_found.Count < FewFound ? 8 : 4)) _rows.Add(new Row(RowKind.Node, entry));
            }
        }
        // No node is called like this, so maybe something should be
        if (_spot.Kind != SpotKind.Instead && !isExact && !hasTypes && !things.Exists(t => t.Thing.Text != null) && (_kind is NodeKind.All or NodeKind.New) && (_kind == NodeKind.New || _patch!.IsDataflow))
        {
            var isFirst = _kind != NodeKind.New;
            foreach (var thing in Things.Named(_things, text))
            {
                if (_kind != NodeKind.New && thing.Kind is not (ThingKind.NewNode or ThingKind.Input or ThingKind.Output or ThingKind.Comment)) continue;
                if (isFirst) Title("Make something new");
                isFirst = false;
                Add(thing);
            }
        }
        // Those that would have to be downloaded are the last resort
        if (missing.Exists(l => !l.IsInstalled)) Title("On nuget.org");
        _rows.AddRange(missing.Where(l => !l.IsInstalled).Take(3).Select(l => new Row(RowKind.Library, Library: l)));

        void Add(Thing thing) => _rows.Add(new Row(RowKind.Thing, Thing: thing));
    }

    /// <summary>Libraries and folders with that name, one place below the best node, so that Enter still takes that. But whoever types the name of a library means it.</summary>
    void AddPlaces(string text, bool isExact, List<Library> installed)
    {
        var filters = _search?.FiltersFor(text).Where(f => f.Count > 1).ToList() ?? [];
        var isMeant = !isExact && filters is [{ IsLibrary: true, Name: var library }, ..] && IsNameOf(library, text);
        _rows.InsertRange(isMeant ? 0 : Math.Min(1, _rows.Count), filters.Select(f => new Row(RowKind.Filter, Filter: f)));
        var isWanted = installed.Count > 0 && !isExact && IsNameOf(installed[0].Id, text) && !filters.Exists(f => IsNameOf(f.Name, text));
        _rows.InsertRange(isWanted ? 0 : Math.Min(3, _rows.Count), installed.Take(3).Select(l => new Row(RowKind.Library, Library: l)));
    }

    static bool IsNameOf(string library, string text) => library.Equals(text, StringComparison.OrdinalIgnoreCase) || library.EndsWith("." + text, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tells about the nodes that are marked as advanced and so on. If there is little else, the best ones are listed.</summary>
    void AddAside(bool isListed)
    {
        if (_search is not { Aside: { Count: > 0 } aside }) return;
        if (isListed)
        {
            var best = _spot.Kind is SpotKind.Free or SpotKind.Instead ? aside : Fitting(aside);
            if (best.Count > 0) Title("Advanced and the like");
            foreach (var (entry, _) in best.Take(8)) _rows.Add(new Row(RowKind.Node, entry));
            if (best.Count <= 8) return;
        }
        foreach (var group in aside.GroupBy(a => a.Entry.Aspect).OrderBy(g => g.Key)) _rows.Add(new Row(RowKind.Aspect, Note: _spot.Kind is SpotKind.Free or SpotKind.Instead ? $"{group.Count():N0} {NameOf(group.Key)}" : $"{NameOf(group.Key)} ones", Aspect: group.Key));
    }

    static string NameOf(Aspect aspect) => aspect.ToString().ToLowerInvariant();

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

    void Select(int row)
    {
        _current = Math.Clamp(row, 0, Math.Max(0, _rows.Count - 1));
        if (_current < _rows.Count && _rows[_current].Kind == RowKind.Title) Move(1);
    }

    /// <summary>One line goes around, titles are left out.</summary>
    void Move(int by)
    {
        if (!_rows.Exists(r => r.Kind != RowKind.Title)) return;
        _asked = null;
        _current = Math.Abs(by) == 1 ? (_current + by + _rows.Count) % _rows.Count : Math.Clamp(_current + by, 0, _rows.Count - 1);
        for (var step = by < 0 && _current > 0 ? -1 : 1; _rows[_current].Kind == RowKind.Title;) _current = (_current + step + _rows.Count) % _rows.Count;
        _surface?.Invalidate();
    }

    void SetText(string text)
    {
        (_text, _message) = (text, null);
        Refresh();
        _surface?.Invalidate();
    }

    void Show(NodeKind kind)
    {
        if (_patch is { IsDataflow: false }) kind = NodeKind.New;
        _kind = kind;
        if (_search != null) _search.Kind = kind;
        Refresh();
        _surface?.Invalidate();
    }

    void Step(int by) => Show(s_kinds[((int)_kind + by + s_kinds.Length) % s_kinds.Length]);
}
