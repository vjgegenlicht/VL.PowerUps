using System.Diagnostics;
using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.FastTravel;

/// <summary>
/// The whole application at once: each patch is a box with the patches inside it. The mouse wheel dives in, at any depth.
/// Boxes too small to see aren't looked at, so the size of the project doesn't matter here either.
/// </summary>
sealed class MapView(FastTravelWindow window) : TravelView(window)
{
    const double Header = 0.09, Gap = 0.012, FlightSeconds = 0.3;

    // Twelve levels down, a float would be too coarse
    readonly record struct Box(double X, double Y, double Width, double Height)
    {
        public double MidX => X + Width / 2;
        public double MidY => Y + Height / 2;
    }
    readonly record struct Camera(double X, double Y, double Width); // its middle and how much of the world is visible

    static readonly Box s_world = new(0, 0, 1.6, 1);
    Camera _camera = new(0.8, 0.5, 1.7), _from, _to;
    long _takeOff; // 0 if it isn't flying
    bool _wasShown, _wasMoved;
    SKRect _area = new(0, 0, 100, 100);
    HashSet<Place>? _ways, _hits;
    HashSet<Place> _here = new();
    object? _shownResults;

    public override string Name => "Map";
    public override string Hint => "Boxes in boxes. The mouse wheel zooms, dragging moves.";
    public override bool HasPreview => false;

    double Scale => _area.Width / _camera.Width;

    public override void Wheel(SKPoint at, float steps, bool isZoom)
    {
        (_takeOff, _wasMoved) = (0, true);
        var before = _camera;
        var width = Math.Clamp(before.Width * Math.Pow(1.25, steps), 1e-13, 3);
        // What is under the mouse stays there
        var (dx, dy) = ((at.X - _area.Width / 2) / _area.Width, (at.Y - _area.Height / 2) / _area.Width);
        _camera = new Camera(before.X + dx * (before.Width - width), before.Y + dy * (before.Width - width), width);
        Window.Changed();
    }

    public override void Drag(SKPoint distance)
    {
        (_takeOff, _wasMoved) = (0, true);
        _camera = _camera with { X = _camera.X - distance.X / Scale, Y = _camera.Y - distance.Y / Scale };
        Window.Changed();
    }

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
        // Zoom evenly, and move so that one flies straight at it
        var width = _from.Width * Math.Pow(_to.Width / _from.Width, t);
        var moved = Math.Abs(_to.Width / _from.Width - 1) > 0.001 ? (width - _from.Width) / (_to.Width - _from.Width) : t;
        _camera = new Camera(_from.X + (_to.X - _from.X) * moved, _from.Y + (_to.Y - _from.Y) * moved, width);
        return true;
    }

    void FlyTo(Box box)
    {
        var width = Math.Max(box.Width, box.Height * _area.Width / Math.Max(1, _area.Height)) * 1.04;
        (_from, _to) = (_camera, new Camera(box.MidX, box.MidY, width));
        (_takeOff, _wasMoved) = (Stopwatch.GetTimestamp(), false);
        if (_wasShown) return;
        (_camera, _takeOff, _wasShown) = (_to, 0, true); // nothing to fly from yet
    }

    /// <summary>Where a place is. Doesn't depend on what is visible.</summary>
    Box? BoxOf(Place place)
    {
        var box = s_world;
        Place? parent = null;
        foreach (var step in place.Way)
        {
            var nodes = Window.NodesIn(parent);
            var index = nodes.FindIndex(n => n.Id == step.Node.Id);
            if (index < 0) return null;
            box = Arrange(nodes, parent == null ? box : Inside(box))[index];
            parent = step;
        }
        return box;
    }

    static Box Inside(Box box)
    {
        var gap = Math.Min(box.Width, box.Height) * Gap * 2;
        var header = box.Height * Header;
        return new Box(box.X + gap, box.Y + header, box.Width - 2 * gap, box.Height - header - gap);
    }

    /// <summary>
    /// Fills the space with one box for each node, rather square than long. Those with more inside get more space, but not so much more
    /// that the small ones vanish.
    /// </summary>
    Box[] Arrange(List<PlacedNode> nodes, Box space)
    {
        var boxes = new Box[nodes.Count];
        if (nodes.Count == 0) return boxes;
        var weights = new double[nodes.Count];
        var order = new int[nodes.Count];
        var total = 0.0;
        for (var i = 0; i < nodes.Count; i++)
        {
            total += weights[i] = 1 + Math.Log2(1 + (Map.Known(nodes[i].Target)?.CountBelow ?? 0));
            order[i] = i;
        }
        Array.Sort(order, (a, b) => weights[b].CompareTo(weights[a]) is not 0 and var c ? c : a.CompareTo(b));
        var perWeight = space.Width * space.Height / total;
        for (var start = 0; start < order.Length;)
        {
            // Add to the row along the shorter side as long as that makes its boxes more square
            var side = Math.Min(space.Width, space.Height);
            var (sum, end, best) = (0.0, start, double.MaxValue);
            while (end < order.Length)
            {
                var next = sum + weights[order[end]] * perWeight;
                var thickness = next / side;
                var (largest, smallest) = (weights[order[start]] * perWeight / thickness, weights[order[end]] * perWeight / thickness);
                var worst = Math.Max(Math.Max(largest / thickness, thickness / largest), Math.Max(smallest / thickness, thickness / smallest));
                if (worst > best) break;
                (sum, best) = (next, worst);
                end++;
            }
            var depth = sum / side;
            var isWide = space.Width >= space.Height;
            var at = isWide ? space.Y : space.X;
            var gap = Math.Min(depth, side / (end - start)) * Gap;
            for (; start < end; start++)
            {
                var length = weights[order[start]] * perWeight / depth;
                var box = isWide ? new Box(space.X, at, depth, length) : new Box(at, space.Y, length, depth);
                boxes[order[start]] = new Box(box.X + gap, box.Y + gap, box.Width - 2 * gap, box.Height - 2 * gap);
                at += length;
            }
            space = isWide ? space with { X = space.X + depth, Width = space.Width - depth } : space with { Y = space.Y + depth, Height = space.Height - depth };
        }
        return boxes;
    }

    public override void Draw(Painter painter, SKCanvas canvas, SKRect area)
    {
        var isResized = _area.Size != area.Size;
        _area = area;
        if (IsSearching && !ReferenceEquals(_shownResults, Window.Results))
        {
            _shownResults = Window.Results;
            _hits = new HashSet<Place>(Window.Results, PlaceComparer.Instance);
            _ways = new HashSet<Place>(PlaceComparer.Instance);
            foreach (var hit in Window.Results)
                for (var p = hit; p != null && _ways.Add(p); p = p.Parent) { }
        }
        if ((Reveal || isResized && !_wasMoved) && Window.Destination is { } destination)
        {
            // Among its neighbors, one sees best where it is
            if ((destination.Parent == null ? s_world : BoxOf(destination.Parent)) is { } goal)
            {
                FlyTo(goal);
                if (!Reveal) (_camera, _takeOff) = (_to, 0); // only the window has another size, it shouldn't lag behind
            }
        }
        Reveal = false;
        _here = new HashSet<Place>(Here?.Way ?? [], PlaceComparer.Instance);
        DrawInside(null, s_world, 0);

        void DrawInside(Place? parent, Box space, int depth)
        {
            var nodes = Window.NodesIn(parent);
            var boxes = Arrange(nodes, space);
            for (var i = 0; i < boxes.Length; i++)
            {
                var screen = ToScreen(boxes[i]);
                if (screen.Width < 2 || screen.Height < 2 || !screen.IntersectsWith(area)) continue;
                DrawBox(new Place(nodes[i], parent), boxes[i], screen, FastTravelWindow.NumberOf(nodes, i), depth);
            }
        }

        void DrawBox(Place place, Box box, SKRect screen, string number, int depth)
        {
            var text = painter.Color;
            var patch = Map.Known(place.Node.Target);
            var isHit = IsSearching && _hits!.Contains(place);
            var isWay = !IsSearching || _ways!.Contains(place);
            var isFocused = Window.Destination?.IsSame(place) == true;
            var isHere = _here.Contains(place);
            var visible = SKRect.Intersect(screen, area);

            // Of a box that is larger than the window, only the visible part gets drawn: numbers this large overflow
            var shape = new SKRect(Math.Max(screen.Left, area.Left - 20), Math.Max(screen.Top, area.Top - 20), Math.Min(screen.Right, area.Right + 20), Math.Min(screen.Bottom, area.Bottom + 20));
            var radius = Math.Min(4, Math.Min(shape.Width, shape.Height) / 5);
            painter.Fill(shape, isHit ? Painter.Mix(painter.Back, EditorTheme.Match, 0.35f) : Painter.Mix(painter.Back, text, depth % 2 == 0 ? 0.09f : 0.02f), radius);
            var frame = isFocused ? text : isHit || isHere ? EditorTheme.Match : patch?.HasError == true ? EditorTheme.Error : text.WithAlpha((byte)(isWay ? 90 : 35));
            painter.Frame(shape, frame, radius, isFocused ? 2.5f : isHere || isHit ? 1.5f : 1);
            if (screen.Width >= 8 && screen.Height >= 8) Window.AddTarget(visible, place);

            var hasInner = patch?.Nodes.Count > 0 && isWay && screen.Width > 24 && screen.Height > 20;
            // The name moves along as long as a part of its line is visible
            var header = hasInner ? Math.Min(screen.Height * (float)Header, 1000) : visible.Height;
            var size = Math.Clamp(hasInner ? header * 0.75f : Math.Min(screen.Height * 0.4f, screen.Width / 6), 0, 13);
            if (size >= 5 && visible.Width > 14 && (!hasInner || screen.Top + header > area.Top + size))
            {
                var name = number.Length > 0 ? $"{place.Node.Name} {number}" : place.Node.Name;
                var baseline = hasInner ? Math.Max(screen.Top + header / 2, area.Top + size * 0.6f) + size * 0.36f : visible.MidY + size * 0.36f;
                var x = visible.Left + Math.Min(6, size * 0.5f);
                painter.Text(name, x, baseline, visible.Right - x - 3, size, isHere || isHit || isFocused, (byte)(isWay ? 255 : 90));
            }
            if (hasInner) DrawInside(place, Inside(box), depth + 1);
        }

        SKRect ToScreen(Box box)
        {
            var scale = Scale;
            return new SKRect(
                Limit((box.X - _camera.X) * scale + area.MidX), Limit((box.Y - _camera.Y) * scale + area.MidY),
                Limit((box.X + box.Width - _camera.X) * scale + area.MidX), Limit((box.Y + box.Height - _camera.Y) * scale + area.MidY));
        }

        static float Limit(double value) => (float)Math.Clamp(value, -1e7, 1e7);
    }
}
