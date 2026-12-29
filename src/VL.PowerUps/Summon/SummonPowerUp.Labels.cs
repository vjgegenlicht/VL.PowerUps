using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

public sealed partial class SummonPowerUp
{
    Shelf? _shelf;
    readonly List<Filter> _filters = new(); // of the labels that are on. Several of them add up.
    readonly List<Shelf.Label> _labels = new(); // those with nodes in this document
    readonly List<Shelf.Label> _resting = new(); // were on, until Alt+0 switched them off

    /// <summary>The one folder one is in. Null if there are several, or none.</summary>
    Shelf.Label? Inside => _filters.Count == 1 ? _labels.Find(l => l.IsOn) : null;

    void ReadLabels()
    {
        _labels.Clear();
        _filters.Clear();
        if (_index == null || _shelf == null) return;
        _labels.AddRange(_shelf.Labels.Where(l => l.CountIn(_index) > 0));
        _filters.AddRange(_labels.Where(l => l.IsOn).Select(l => l.Filter));
    }

    void Enter(Filter filter)
    {
        _shelf!.Enter(filter);
        if (filter.Library.Length > 0) _shelf.Know([filter.Library]);
        _text = "";
        LabelsChanged();
        // Maybe there is none of that kind in it
        if (_kind != NodeKind.All && _found.Count == 0) Show(NodeKind.All);
    }

    void SwitchLabel(Shelf.Label label)
    {
        _shelf!.Switch(label, !label.IsOn);
        LabelsChanged();
    }

    /// <summary>All nodes, or back to where one was.</summary>
    void SwitchLabels()
    {
        if (_filters.Count > 0)
        {
            _resting.Clear();
            _resting.AddRange(_labels.Where(l => l.IsOn));
        }
        var isOn = _filters.Count == 0;
        if (isOn && !_resting.Exists(_labels.Contains) && _labels.MaxBy(l => l.Last) is { } last) _resting.Add(last);
        foreach (var label in _resting.Intersect(_labels)) _shelf!.Switch(label, isOn);
        LabelsChanged();
    }

    void RemoveLabel(Shelf.Label label)
    {
        _shelf!.Remove(label);
        LabelsChanged();
    }

    void LabelsChanged()
    {
        ReadLabels();
        SetText(_text);
    }

    /// <summary>One step back: out of the folder, out of the library, then away from the link or node.</summary>
    void GoBack()
    {
        if (Inside is { } label)
        {
            if (_search?.Up(label.Filter) is { } up) _shelf!.MoveTo(label, up);
            else _shelf!.Switch(label, false);
            LabelsChanged();
        }
        else if (_filters.Count > 0) SwitchLabels();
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
        if (_kind != NodeKind.Starred)
        {
            _surface?.Invalidate();
            return;
        }
        var current = _current;
        Refresh();
        Select(current);
    }

    void SwitchAspect(Aspect aspect)
    {
        _shelf!.SwitchShown(aspect);
        Refresh();
    }
}
