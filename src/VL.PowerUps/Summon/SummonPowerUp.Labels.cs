using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

public sealed partial class SummonPowerUp
{
    Shelf? _shelf;
    readonly List<Filter> _filters = new(); // those that count right now: on, and with nodes in this document
    readonly List<Shelf.Label> _labels = new(); // all of the bank that is on
    Filter? _inside; // a folder one only looks into. The bank stays as it is, and starts at its labels the next time.
    int _resting; // the bank that was on, until Alt+0 switched it off
    bool _isRemoving; // the next digit says which label goes

    /// <summary>The one folder one is in. Null if there are several, or none.</summary>
    Filter? Inside => _inside ?? (_filters.Where(f => f.IsPlace).Take(2).ToList() is [var only] ? only : null);

    /// <summary>The line with the banks. Whoever has none doesn't see it.</summary>
    bool HasShelf => _shelf != null && _patch is { IsDataflow: true } && (_inside != null || _shelf.Bank > 0 || _shelf.IsUsed);

    void ReadLabels()
    {
        _labels.Clear();
        _filters.Clear();
        if (_shelf == null) return;
        _labels.AddRange(_shelf.Labels);
        if (_index == null) return;
        _filters.AddRange(_labels.Where(l => l.IsOn && IsHere(l)).Select(l => l.Filter));
        if (_inside is not { } inside) return;
        if (_filters.Where(f => f.IsPlace).ToList() is [var only] && only == inside || !_index.Entries.Any(inside.Has))
        {
            _inside = null;
            return;
        }
        _filters.RemoveAll(f => f.IsPlace);
        _filters.Insert(0, inside);
    }

    /// <summary>Whether this document has nodes for it. If not it doesn't count, so that a bank with a missing library still shows the rest.</summary>
    bool IsHere(Shelf.Label label) => _index == null || (label.Filter.Sort == FilterSort.Star ? _shelf!.Stars.Any(s => _index.Find(s) != null) : label.CountIn(_index) > 0);

    /// <summary>Only for now. Nothing is kept.</summary>
    void LookInto(Filter filter)
    {
        if (!filter.IsPlace)
        {
            Keep(filter);
            return;
        }
        _inside = filter with { Count = 0 };
        if (filter.Library.Length > 0) _shelf!.Know([filter.Library]);
        LabelsChanged(keepsText: false);
    }

    /// <summary>Puts it into the bank, where it stays.</summary>
    void Keep(Filter filter)
    {
        if (_shelf == null) return;
        var message = _shelf.Add(filter with { Count = 0 });
        if (filter.IsPlace)
        {
            _inside = null;
            if (filter.Library.Length > 0) _shelf.Know([filter.Library]);
        }
        // What was typed is the filter now. For a type, the other words stay: "blur >texture"
        _text = filter.Sort is FilterSort.Takes or FilterSort.Gives ? _search?.Words ?? "" : "";
        LabelsChanged();
        _message = message;
    }

    /// <summary>The folder one looks into becomes a label.</summary>
    void KeepInside()
    {
        if (_inside is { } inside) Keep(inside);
    }

    /// <summary>The same one again: all nodes.</summary>
    void SwitchBank(int bank)
    {
        if (_shelf == null) return;
        if (_shelf.Bank == bank) bank = 0;
        if (_shelf.Bank > 0) _resting = _shelf.Bank;
        _inside = null;
        _shelf.Bank = bank;
        LabelsChanged();
    }

    /// <summary>All nodes, or back to where one was.</summary>
    void SwitchLabels()
    {
        if (_shelf == null) return;
        if (_shelf.Bank > 0 || _inside != null || _labels.Count > 0) SwitchBank(_shelf.Bank); // to none
        else if (_resting > 0 || _shelf.FirstUsed > 0) SwitchBank(_resting > 0 ? _resting : _shelf.FirstUsed);
    }

    void SwitchLabel(Shelf.Label label)
    {
        _inside = null;
        _shelf!.Switch(label);
        LabelsChanged();
    }

    void RemoveLabel(Shelf.Label label)
    {
        _shelf!.Remove(label);
        LabelsChanged();
        _message = "removed, Alt+Z undoes it";
    }

    /// <summary>With several of them, a digit has to follow.</summary>
    void AskWhichToRemove()
    {
        if (_labels.Count == 1) RemoveLabel(_labels[0]);
        if (_labels.Count < 2) return;
        _isRemoving = true;
        _message = $"remove which one? 1\u2013{_labels.Count}";
        _surface?.Invalidate();
    }

    void UndoLabels()
    {
        if (_shelf?.Undo() != true) return;
        _inside = null;
        LabelsChanged();
    }

    void LabelsChanged(bool keepsText = true)
    {
        ReadLabels();
        SetText(keepsText ? _text : "");
        // Maybe there is none of that kind in it
        if (_kind is not (NodeKind.All or NodeKind.New) && _text.Length == 0 && _filters.Count > 0 && _found.Count == 0) Show(NodeKind.All);
    }

    /// <summary>One step out of the folder. Null: back to all that is in the bank.</summary>
    Filter? Above(Filter inside)
    {
        if (_search?.Up(inside) is not { } up || up.Name.Length == 0) return null;
        var places = _labels.Where(l => l.IsOn && l.Filter.IsPlace && IsHere(l)).Select(l => l.Filter).ToList();
        return places.Count > 0 && !places.Exists(p => p != up && p.Contains(up)) ? null : up;
    }

    /// <summary>One step back: out of the folder, out of the bank, then away from the link or node.</summary>
    void GoBack()
    {
        if (_inside is { } inside)
        {
            _inside = Above(inside);
            LabelsChanged();
        }
        else if (_shelf is { Bank: > 0 } || _labels.Count > 0) SwitchLabels();
        else Leave();
    }

    /// <summary>Forgets about the link or node, and just places.</summary>
    void Leave()
    {
        if (_spot.Kind == SpotKind.Free || _handler != null || VL.Model.VLSession.Instance?.CurrentSolution is not { } solution) return;
        _place = _free;
        Go(Spot.Free, solution);
        _surface?.Invalidate();
    }

    void SwitchStar(NodeEntry? entry)
    {
        if (entry == null || _shelf == null) return;
        _shelf.SwitchStar(entry.Id);
        if (_kind != NodeKind.Starred && !_labels.Exists(l => l.Filter.Sort == FilterSort.Star))
        {
            _surface?.Invalidate();
            return;
        }
        var current = _current;
        ReadLabels();
        Refresh();
        Select(current);
    }

    void SwitchAspect(Aspect aspect)
    {
        _shelf!.SwitchShown(aspect);
        Refresh();
    }
}
