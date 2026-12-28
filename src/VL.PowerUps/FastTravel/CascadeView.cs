using System.Diagnostics;
using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.FastTravel;

/// <summary>
/// The view of vvvv beta's Finder: the root on the left, each patch fans out to those inside it, level by level to the right.
/// Going somewhere zooms in there, so the next levels get space. While searching only the results and their ways are left.
/// </summary>
sealed class CascadeView(FastTravelWindow window) : TravelView(window)
{
    const double FlightSeconds = 0.25;
    const float LabelHeight = 20, MinColumn = 105;

    /// <summary>The share of the height a place has. The whole application is 0 to 1.</summary>
    readonly record struct Slot(double Top, double Height, int Depth);
    /// <param name="Middle">What is in the middle of the window.</param>
    /// <param name="Height">How much of the whole is visible.</param>
    /// <param name="Column">The level at the left edge.</param>
    readonly record struct Camera(double Middle, double Height, double Column);

    Camera _camera = new(0.5, 1, 0), _from, _to;
    long _takeOff; // 0 if it isn't flying
    bool _wasShown, _wasMoved;
    SKRect _area = new(0, 0, 100, 100);
    float _column = MinColumn;
    HashSet<Place> _here = new();
    readonly Dictionary<Place, int> _hits = new(PlaceComparer.Instance); // how many are in a place, itself included
    HashSet<Place> _results = new();
    object? _shownResults;

    public override string Name => "Cascade";
    public override string Hint => "Fans out from the root, like the Finder of vvvv beta. The mouse wheel zooms, dragging moves.";

    public override void Wheel(SKPoint at, float steps, bool isZoom)
    {
        (_takeOff, _wasMoved) = (0, true);
        var height = Math.Clamp(_camera.Height * Math.Pow(1.25, steps), 1e-12, 1);
        var y = at.Y / _area.Height - 0.5; // what is under the mouse stays there
        _camera = Limit(_camera with { Middle = _camera.Middle + y * (_camera.Height - height), Height = height });
    }

    public override void Drag(SKPoint distance)
    {
        (_takeOff, _wasMoved) = (0, true);
        _camera = Limit(_camera with { Middle = _camera.Middle - distance.Y / _area.Height * _camera.Height, Column = Math.Max(0, _camera.Column - distance.X / _column) });
        Window.Changed();
    }

    static Camera Limit(Camera camera) => camera with { Middle = Within(camera.Middle, camera.Height, 0, 1) };

    /// <summary>Moves something of this size so that it is within the limits. Its middle if it is as large as them: rounding can make it a bit larger.</summary>
    static double Within(double middle, double size, double from, double to) =>
        size >= to - from ? (from + to) / 2 : Math.Min(Math.Max(middle, from + size / 2), to - size / 2);

    public override bool Animate()
    {
        if (_takeOff == 0) return false;
        var t = Math.Min(1, Stopwatch.GetElapsedTime(_takeOff).TotalSeconds / FlightSeconds);
        if (t >= 1)
        {
            (_camera, _takeOff) = (_to, 0);
            return true;
        }
        t = t * t * (3 - 2 * t);
        var height = _from.Height * Math.Pow(_to.Height / _from.Height, t);
        var moved = Math.Abs(_to.Height / _from.Height - 1) > 0.001 ? (height - _from.Height) / (_to.Height - _from.Height) : t;
        _camera = new Camera(_from.Middle + (_to.Middle - _from.Middle) * moved, height, _from.Column + (_to.Column - _from.Column) * t);
        return true;
    }

    double Weight(Place place) => IsSearching ? _hits.GetValueOrDefault(place) : Map.Known(place.Node.Target)?.Leaves ?? 1;

    /// <summary>The places in a place, one below the other.</summary>
    IEnumerable<(Place Place, Slot Slot, string Number)> Inside(Place? parent, Slot outer)
    {
        var nodes = Window.FoundIn(parent);
        var total = 0.0;
        for (var i = 0; i < nodes.Count; i++) total += Weight(new Place(nodes[i], parent));
        if (total <= 0) yield break;
        var top = outer.Top;
        for (var i = 0; i < nodes.Count; i++)
        {
            var place = new Place(nodes[i], parent);
            var height = outer.Height * Weight(place) / total;
            if (height > 0) yield return (place, new Slot(top, height, outer.Depth + 1), FastTravelWindow.NumberOf(nodes, i));
            top += height;
        }
    }

    Slot? SlotOf(Place place)
    {
        var slot = new Slot(0, 1, -1);
        Place? parent = null;
        foreach (var step in place.Way)
        {
            var found = Inside(parent, slot).FirstOrDefault(p => p.Place.Node.Id == step.Node.Id);
            if (found.Place == null) return null;
            (parent, slot) = (found.Place, found.Slot);
        }
        return slot;
    }

    void FlyTo(Place place)
    {
        if (SlotOf(place) is not { } slot) return;
        // As large as it takes to read every line inside, not larger: the neighbors show where it is
        var lines = Weight(place);
        var outer = place.Parent != null ? SlotOf(place.Parent) ?? slot : slot;
        var height = lines * LabelHeight * 1.3 < _area.Height
            ? Math.Min(1, slot.Height * _area.Height / (lines * LabelHeight * 1.3))
            : Math.Min(outer.Height, slot.Height * _area.Height / LabelHeight);
        var middle = height >= outer.Height ? outer.Top + outer.Height / 2 : Within(slot.Top + slot.Height / 2, height, outer.Top, outer.Top + outer.Height);
        var columns = _area.Width / _column;
        (_from, _to) = (_camera, Limit(new Camera(middle, height, Math.Max(0, slot.Depth - Math.Min(1.4, columns - 1.5)))));
        (_takeOff, _wasMoved) = (Stopwatch.GetTimestamp(), false);
        if (_wasShown) return;
        (_camera, _takeOff, _wasShown) = (_to, 0, true); // nothing to fly from yet
    }

    void CountHits()
    {
        if (ReferenceEquals(_shownResults, Window.Results)) return;
        _shownResults = Window.Results;
        _results = new HashSet<Place>(Window.Results, PlaceComparer.Instance);
        _hits.Clear();
        foreach (var hit in _results)
            for (var p = hit; p != null; p = p.Parent) _hits[p] = _hits.GetValueOrDefault(p) + 1;
    }

    public override void Draw(Painter painter, SKCanvas canvas, SKRect area)
    {
        var isResized = _area.Size != area.Size;
        _area = area;
        _column = area.Width / Math.Max(2, MathF.Floor(area.Width / MinColumn));
        if (IsSearching) CountHits();
        if ((Reveal || isResized && !_wasMoved) && Window.Destination is { } destination) FlyTo(destination);
        Reveal = false;
        _here = new HashSet<Place>(Here?.Way ?? [], PlaceComparer.Instance);
        var text = painter.Color;
        var scale = area.Height / _camera.Height;
        using var path = new SKPath();
        DrawInside(null, new Slot(0, 1, -1));

        void DrawInside(Place? parent, Slot outer)
        {
            foreach (var (place, slot, number) in Inside(parent, outer))
            {
                var top = area.MidY + (slot.Top - _camera.Middle) * scale;
                var bottom = top + slot.Height * scale;
                if (bottom < area.Top || top > area.Bottom) continue;
                var left = area.Left + (float)(slot.Depth - _camera.Column) * _column;
                if (left > area.Right) return;
                var hasInner = Map.Known(place.Node.Target)?.Nodes.Count > 0 && (!IsSearching || _hits.GetValueOrDefault(place) > (_results.Contains(place) ? 1 : 0));
                if (left + _column > area.Left) DrawPlace(place, number, left, top, bottom, hasInner);
                // Of what is too thin to see, one more level shows that there is something
                if (hasInner && bottom - top > 1.5) DrawInside(place, slot);
            }
        }

        void DrawPlace(Place place, string number, float left, double realTop, double realBottom, bool hasInner)
        {
            // Only the visible part: its name stays visible while it is
            var top = (float)Math.Max(realTop, area.Top - 1);
            var bottom = (float)Math.Min(realBottom, area.Bottom + 1);
            var height = bottom - top;
            var patch = Map.Known(place.Node.Target);
            var isFocused = Window.Destination?.IsSame(place) == true;
            var isHit = IsSearching && _results.Contains(place);
            var isHere = _here.Contains(place);
            var fill = isFocused ? text
                : isHit ? Painter.Mix(painter.Back, EditorTheme.Match, 0.55f)
                : isHere ? Painter.Mix(painter.Back, EditorTheme.Match, 0.3f)
                : Painter.Mix(painter.Back, text, Window.IsHovered(place) ? 0.36f : 0.22f);
            var right = left + _column - 1;
            var gap = height > 5 ? 1 : 0;
            var middle = (top + bottom) / 2;
            if (hasInner && height > LabelHeight + 4)
            {
                // As high as the name on the left, as high as everything inside on the right
                var bend = left + _column * 0.5f;
                path.Rewind();
                path.MoveTo(left, middle - LabelHeight / 2);
                path.LineTo(bend, top);
                path.LineTo(right, top);
                path.LineTo(right, bottom - gap);
                path.LineTo(bend, bottom - gap);
                path.LineTo(left, middle + LabelHeight / 2);
                path.Close();
                painter.Fill(path, fill);
            }
            else painter.Fill(new SKRect(left, top, right, bottom - gap), fill);
            if (height >= 4) Window.AddTarget(new SKRect(Math.Max(left, area.Left), top, right, bottom), place);

            var color = isFocused ? painter.Back : text;
            var size = Math.Min(11, height * 0.75f);
            if (size < 5) return;
            var x = Math.Max(left, area.Left) + 5;
            if (patch?.HasError == true)
            {
                painter.Dot(x + 2, middle, Math.Min(3, size / 3), EditorTheme.Error);
                x += 9;
            }
            x += painter.Text(place.Node.Name, x, middle + size * 0.36f, right - x - 3, size, isHere || isHit || isFocused, color: color);
            if (number.Length > 0) painter.Text(number, x + 3, middle + size * 0.36f, right - x - 5, size * 0.86f, alpha: 150, color: color);
        }
    }
}
