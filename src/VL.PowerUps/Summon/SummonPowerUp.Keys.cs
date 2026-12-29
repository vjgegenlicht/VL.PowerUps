using VL.Model;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Summon;

/// <summary>Everything without the mouse: it opens at what is selected, and one key goes through the places where the new node can go.</summary>
public sealed partial class SummonPowerUp
{
    internal static readonly KeyShortcut SelectionKey = KeyShortcut.Define("Summon.AtSelection", "Summon", "Type a node, at what is selected", Keys.Shift | Keys.Tab);

    /// <summary>The keys belong to it then, also those that mean something else in another power-up.</summary>
    internal static bool IsOpen => Instance?._surface != null;

    Element? _subject; // what the places are about: a node, an IO box or pad, a link
    PointF _free; // where it goes on its own
    (int By, int Left) _turn; // on the way to the next place
    bool _isByKeys; // what is placed gets selected, so that one can go on from there

    bool OpenAtSelection(SkiaControl surface)
    {
        if (ActivePatch.Current is not { } active || VLSession.Instance?.CurrentSolution is not { } solution) return false;
        _selection.Update();
        var subject = _selection.Elements.Take(2).ToList() is [{ } only] ? solution.GetNewElement(only) : null;
        if (subject is not (Node { IsAnyDefinition: false } or Pad or Link) || subject.ParentCanvas?.Identity != active.Canvas.Identity && subject is not Link) subject = null;
        var area = active.VisibleArea;
        var spot = Spot.Free;
        var place = new PointF(area.X + area.Width / 2, area.Y + area.Height / 3);
        if (subject != null && PlacesOf(subject, active) is [var first, ..]) (spot, place) = (first, PlaceFor(first, active) ?? place);
        place = Clear(active, place);
        if (!area.Contains(place)) active.CenterOn(place);
        if (!Open(surface, spot, active.ToClient(place))) return false;
        (_place, _free, _subject, _isByKeys) = (place, place, subject, true);
        return true;
    }

    /// <summary>After each output, in its place, before each input, on its own.</summary>
    static List<Spot> PlacesOf(Element subject, ActivePatch active)
    {
        if (subject is Link link) return [Spot.Between(link), Spot.Free];
        if (subject is Pad pad) return [Spot.After(pad), Spot.Before(pad), Spot.Free];
        if (subject is not Node node) return [Spot.Free];
        var shown = active.Connectables.Select(c => c.DataHub.Identity).ToHashSet();
        var pins = node.Pins.Where(p => shown.Contains(p.Identity)).ToList();
        return [.. pins.Where(p => !p.IsInput).Select(Spot.After), Spot.Instead(node), .. pins.Where(p => p.IsInput).Select(Spot.Before), Spot.Free];
    }

    /// <summary>So that the link is straight. Null: where it is now.</summary>
    static PointF? PlaceFor(Spot spot, ActivePatch active)
    {
        const float Below = 50, Above = 45;
        PointF? On(DataHub hub)
        {
            foreach (var shown in active.Connectables)
                if (shown.DataHub.Identity == hub.Identity) return shown.Center;
            return null;
        }
        switch (spot.Kind)
        {
            case SpotKind.After: return On(spot.Source!) is { } source ? new(source.X, source.Y + Below) : null;
            case SpotKind.Before: return On(spot.Sink!) is { } sink ? new(sink.X, sink.Y - Above) : null;
            case SpotKind.Between: return On(spot.Source!) is { } from && On(spot.Sink!) is { } to ? new((from.X + to.X) / 2, (from.Y + to.Y) / 2) : null;
            case SpotKind.Instead: return ((IPositionAndSizeable)spot.Node!).Position;
            default: return null;
        }
    }

    /// <summary>Further down, until nothing is there.</summary>
    static PointF Clear(ActivePatch active, PointF place)
    {
        if (VLSession.Instance?.CurrentSolution?.GetNewElement(active.Canvas) is not { } canvas) return place;
        for (var i = 0; i < 24 && IsTaken(); i++) place.Y += 20;
        return place;

        // As large as a small node
        bool IsTaken()
        {
            for (var y = 0; y <= 20; y += 10)
                if ((Spot.ElementAt(canvas, new(place.X, place.Y + y)) ?? Spot.ElementAt(canvas, new(place.X + 40, place.Y + y))) != null) return true;
            return false;
        }
    }

    /// <summary>The next place. What is typed stays.</summary>
    /// <param name="left">How many places are still to be tried, if nothing fits. 0: all.</param>
    void Turn(int by, int left = 0)
    {
        if (_handler != null || !_isReady || ActivePatch.Current is not { } active || VLSession.Instance?.CurrentSolution is not { } solution) return;
        _subject ??= (Element?)_spot.Node ?? _spot.Link ?? (_spot.Source is Pin source ? source.ParentNode : (Element?)_spot.Source) ?? (_spot.Sink is Pin sink ? sink.ParentNode : (Element?)_spot.Sink);
        if (_subject == null || solution.GetNewElement(_subject) is not { } subject) return;
        var places = PlacesOf(subject, active);
        var now = places.FindIndex(p => p.Kind == _spot.Kind && p.Source?.Identity == _spot.Source?.Identity && p.Sink?.Identity == _spot.Sink?.Identity);
        var next = places[(now + by + places.Count) % places.Count];
        _place = PlaceFor(next, active) ?? _free;
        if (next.Kind is SpotKind.After) _place = Clear(active, _place);
        Go(next, solution);
        _turn = (by, left > 0 ? left - 1 : places.Count - 1);
        if (!active.VisibleArea.Contains(_place)) active.CenterOn(_place);
        _surface?.Invalidate();
    }

    /// <summary>Everything that "Place all" would place, or nothing.</summary>
    void ChooseAll()
    {
        if (_spot.Kind != SpotKind.Free) return;
        if (_chosen.Count > 0) _chosen.Clear();
        else _chosen.AddRange((_found.Count > 0 ? Together : _rows.Where(r => r.Entry != null).Select(r => r.Entry!)).Take(MaxAtOnce));
        _surface?.Invalidate();
    }

    /// <summary>To the next title, or to the start and end if there is none.</summary>
    void Jump(int by)
    {
        if (_rows.Count == 0) return;
        for (var row = _current + by; row > 0 && row < _rows.Count; row += by)
        {
            if (_rows[row].Kind != RowKind.Title || row + 1 == _current) continue;
            _asked = null;
            Select(row + 1);
            _surface?.Invalidate();
            return;
        }
        Move(by * _rows.Count);
    }

    /// <summary>The nodes for the new place are there. If none of them is what was typed, it goes on to the one after it.</summary>
    void Arrive()
    {
        var (by, left) = _turn;
        _turn = default;
        if (left > 0 && _rows.Count == 0) Turn(by, left);
    }

    void Recall()
    {
        if (_last.Length > 0) SetText(_last);
    }

    /// <summary>The left hand does it all. Returns false if the key isn't one of these.</summary>
    bool PressWithAlt(Keys keys, bool isRepeated)
    {
        var isShift = (keys & Keys.Shift) != 0;
        if ((keys & ~(Keys.KeyCode | Keys.Shift)) != Keys.Alt) return false;
        var key = keys & Keys.KeyCode;
        // These may be held
        switch (key)
        {
            case Keys.W: if (isShift) Jump(-1); else Move(-1); return true;
            case Keys.S: if (isShift) Jump(1); else Move(1); return true;
        }
        if (isRepeated) return true;
        switch (key)
        {
            case Keys.A: Step(-1); return true;
            case Keys.D: Step(1); return true;
            case Keys.E:
                _swallowed = key;
                Take(isShift);
                return true;
            case Keys.Q: GoBack(); return true;
            case Keys.C: Turn(isShift ? -1 : 1); return true;
            case Keys.R: Recall(); return true;
            case Keys.D0: SwitchLabels(); return true;
            case >= Keys.D1 and <= Keys.D9:
                var number = key - Keys.D0;
                if (!isShift && number <= Shelf.Banks) SwitchBank(number);
                else if (isShift && number <= _labels.Count) SwitchLabel(_labels[number - 1]);
                return true;
            case Keys.X: AskWhichToRemove(); return true;
            case Keys.Z: UndoLabels(); return true;
            case Keys.F: KeepInside(); return true;
        }
        return false;
    }

    Keys _swallowed; // it closed this, and is still held. What it repeats must not reach vvvv.

    const int BesideOne = 0x29; // the key left of the 1, wherever it is called ^ or ` or something else

    static string NameOfBesideOne()
    {
        var letter = (char)(MapVirtualKey(MapVirtualKey(BesideOne, 1), 2) & 0x7FFF); // the highest bit: it waits for a second letter
        return letter > ' ' ? letter.ToString() : "0";
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    static extern uint MapVirtualKey(uint code, uint kind);

    static readonly (string Key, string What)[] s_withCtrl =
        [("1\u20139", "takes that line"), ("Space", "chooses several"), ("A", "chooses all"), ("D", "star"), ("F", "more filters"), ("F2 F3 F4", "advanced, ..."), ("\u2191 \u2193", "next section"), ("Backspace", "empties"), ("Enter", "vvvv's browser")];
    static readonly (string Key, string What)[] s_withAlt =
        [("W S", "up, down"), ("A D", "kind of node"), ("E  Shift+E", "takes it, goes on"), ("Q  C", "back, other place"), ($"1\u20134  {NameOfBesideOne()}", "bank, all nodes"), ("Shift+1\u20136", "label on, off"),
         ("X  Z", "label away, undo"), ("F", "keeps this folder"), ("R", "last text")];

    /// <summary>What one can press with the key that is held. Null if it is none of the two.</summary>
    static (string Key, string What)[]? HeldKeys => Control.ModifierKeys switch
    {
        Keys.Control => s_withCtrl,
        Keys.Alt or (Keys.Alt | Keys.Shift) => s_withAlt,
        _ => null
    };
}
