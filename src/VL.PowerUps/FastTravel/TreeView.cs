using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.FastTravel;

/// <summary>
/// Everything below each other, nested patches indented, as in vvvv beta. Only opened branches have rows.
/// While searching, the tree shrinks to the results and the ways that lead there.
/// </summary>
sealed class TreeView(FastTravelWindow window) : TravelView(window)
{
    const int MaxRows = 20000, MaxOpenedAtOnce = 1000;
    readonly record struct Row(Place Place, string Number, int Depth, bool HasInner, bool IsOpen, int Result);

    readonly HashSet<Place> _open = new(PlaceComparer.Instance);
    readonly List<Row> _rows = new();
    (int Version, int Open, object? Results) _shown = (-1, 0, null);
    int _openVersion;
    float _scroll, _zoom = 1;

    public override string Name => "Tree";
    public override string Hint => "All patches below each other, nested ones indented. Ctrl+mouse wheel zooms.";

    float RowHeight => MathF.Max(4, MathF.Round(20 * _zoom));
    float Indent => 14 * _zoom;

    public override void Wheel(SKPoint at, float steps, bool isZoom)
    {
        if (!isZoom)
        {
            _scroll += steps * 60;
            return;
        }
        var row = (_scroll + at.Y) / RowHeight;
        _zoom = Math.Clamp(_zoom * MathF.Pow(0.87f, steps), 0.2f, 2);
        _scroll = row * RowHeight - at.Y; // what is under the mouse stays there
    }

    public override void Move(Keys key)
    {
        UpdateRows();
        if (Selected is not { } selected) return;
        var row = IndexOf(selected);
        switch (key)
        {
            case Keys.Right when Window.NodesIn(selected).Count > 0 && !_open.Contains(selected): Toggle(selected); break;
            case Keys.Left when _open.Contains(selected): Toggle(selected); break;
            case Keys.Right or Keys.Left: base.Move(key); break;
            default:
                var to = row + key switch { Keys.Up => -1, Keys.Down => 1, Keys.PageUp => -10, _ => 10 };
                if (_rows.Count > 0) Window.Select(_rows[Math.Clamp(to, 0, _rows.Count - 1)].Place);
                break;
        }
    }

    public void Toggle(Place place)
    {
        if (!_open.Remove(place)) _open.Add(place);
        _openVersion++;
        Window.Changed();
    }

    /// <summary>Opens what is inside, level by level, until it gets too much. If all of that is open, it closes.</summary>
    public void ToggleAll(Place place)
    {
        var before = _open.Count;
        var queue = new Queue<Place>([place]);
        var rows = 0;
        while (rows < MaxOpenedAtOnce && queue.TryDequeue(out var next))
        {
            if (AppMap.IsRecursion(next) || Window.NodesIn(next) is not { Count: > 0 } nodes) continue;
            _open.Add(next);
            rows += nodes.Count;
            foreach (var node in nodes) queue.Enqueue(new Place(node, next));
        }
        if (_open.Count == before) _open.RemoveWhere(p => IsInside(p, place));
        _openVersion++;
        Reveal = true;
        Window.Changed();

        static bool IsInside(Place place, Place outer)
        {
            for (var p = place; p != null; p = p.Parent) if (p.IsSame(outer)) return true;
            return false;
        }
    }

    int IndexOf(Place place) => _rows.FindIndex(r => r.Place.IsSame(place));

    void UpdateRows()
    {
        // Whoever wants to see a place wants its way open
        if (Reveal && !IsSearching)
            for (var outer = Selected?.Parent; outer != null; outer = outer.Parent)
                if (_open.Add(outer)) _openVersion++;
        object? results = IsSearching ? Window.Results : null;
        if (_shown == (Map.Version, _openVersion, results)) return;
        _shown = (Map.Version, _openVersion, results);
        _rows.Clear();
        if (IsSearching)
        {
            var index = new Dictionary<Place, int>(PlaceComparer.Instance);
            var ways = new HashSet<Place>(PlaceComparer.Instance);
            for (var i = 0; i < Window.Results.Count; i++)
            {
                index.TryAdd(Window.Results[i], i);
                for (var p = Window.Results[i]; p != null && ways.Add(p); p = p.Parent) { }
            }
            AddMatches(null, 0);

            void AddMatches(Place? parent, int depth)
            {
                var nodes = Window.FoundIn(parent);
                for (var i = 0; i < nodes.Count; i++)
                {
                    var place = new Place(nodes[i], parent);
                    if (!ways.Contains(place)) continue;
                    _rows.Add(new Row(place, FastTravelWindow.NumberOf(nodes, i), depth, false, true, index.GetValueOrDefault(place, -1)));
                    AddMatches(place, depth + 1);
                }
            }
        }
        else Add(null, 0);

        void Add(Place? parent, int depth)
        {
            var nodes = Window.NodesIn(parent);
            for (var i = 0; i < nodes.Count && _rows.Count < MaxRows; i++)
            {
                var place = new Place(nodes[i], parent);
                var hasInner = Map.Known(nodes[i].Target)?.Nodes.Count > 0;
                var isOpen = hasInner && _open.Contains(place);
                _rows.Add(new Row(place, FastTravelWindow.NumberOf(nodes, i), depth, hasInner, isOpen, -1));
                if (isOpen) Add(place, depth + 1);
            }
        }
    }

    public override void Draw(Painter painter, SKCanvas canvas, SKRect area)
    {
        UpdateRows();
        var (text, height, indent) = (painter.Color, RowHeight, Indent);
        var size = 11 * _zoom;
        var destination = Window.Destination;
        var focused = destination != null ? IndexOf(destination) : -1;
        if (Reveal && focused >= 0)
        {
            // With some rows around it
            var margin = Math.Min(2 * height, area.Height / 4);
            _scroll = ScrollTo(_scroll, focused * height - margin, height + 2 * margin, area.Height);
        }
        Reveal = false;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _rows.Count * height + 4 - area.Height));
        // Deep down, the levels far above give way
        var shift = focused >= 0 ? Math.Max(0, _rows[focused].Depth * indent - area.Width * 0.45f) : 0;
        var here = new HashSet<Place>(Here?.Way ?? [], PlaceComparer.Instance);

        for (var i = (int)(_scroll / height); i < _rows.Count && i * height - _scroll < area.Height; i++)
        {
            var row = _rows[i];
            var line = SKRect.Create(4, area.Top + i * height - _scroll, area.Width - 12, height);
            var isFocused = i == focused;
            var isHit = row.Result >= 0;
            if (isFocused) painter.Fill(line, text, 3);
            else if (Window.IsHovered(row.Place)) painter.Fill(line, text.WithAlpha(20), 3);
            else if (isHit) painter.Fill(line, EditorTheme.Match.WithAlpha(50), 3);
            var color = isFocused ? painter.Back : text;
            for (var level = 0; level < row.Depth; level++)
                if (level * indent + 8 * _zoom - shift is > 0 and var guide) painter.Fill(SKRect.Create(line.Left + guide, line.Top, 1, height), color.WithAlpha(35));

            var x = line.Left + row.Depth * indent - shift;
            var patch = Map.Known(row.Place.Node.Target);
            var isHere = here.Contains(row.Place);
            Window.AddTarget(line, row.Place, row.Result);
            if (row.HasInner)
            {
                Triangle(canvas, x + 8 * _zoom, line.MidY, 3.5f * _zoom, row.IsOpen, color.WithAlpha(170));
                Window.AddToggle(SKRect.Create(x, line.Top, 16 * _zoom, height), row.Place);
            }
            x += 17 * _zoom;
            if (isHere)
            {
                painter.Dot(x + 3 * _zoom, line.MidY, 3 * _zoom, EditorTheme.Match);
                x += 10 * _zoom;
            }
            if (size < 5)
            {
                // Too small to read: the shape of the tree remains
                painter.Fill(SKRect.Create(x, line.Top + 1, row.Place.Node.Name.Length * size * 0.55f, height - 2), patch?.HasError == true ? EditorTheme.Error : color.WithAlpha(120));
                continue;
            }
            var right = line.Right - 6;
            if (row.HasInner && patch?.CountBelow is { } count)
            {
                var inside = FastTravelWindow.Short(count);
                right -= painter.Measure(inside, size * 0.86f);
                painter.Text(inside, right, line.MidY + size * 0.36f, 60, size * 0.86f, alpha: 130, color: color);
            }
            if (patch?.HasError == true) painter.Dot(right -= 7 * _zoom, line.MidY, 3 * _zoom, EditorTheme.Error);
            x += painter.Text(row.Place.Node.Name, x, line.MidY + size * 0.36f, right - x - 6, size, isHere || isHit, (byte)(IsSearching && !isHit ? 150 : 255), color);
            if (row.Number.Length > 0) painter.Text(row.Number, x + 4, line.MidY + size * 0.36f, right - x - 10, size * 0.86f, alpha: 130, color: color);
        }
        Bar(painter, area.Right - 4, area.Top, area.Height, _scroll, _rows.Count * height + 4);
    }

    static readonly SKPath s_closed = SKPath.ParseSvgPathData("M-0.6,-1 L0.8,0 L-0.6,1 Z"), s_opened = SKPath.ParseSvgPathData("M-1,-0.6 L1,-0.6 L0,0.8 Z");

    static void Triangle(SKCanvas canvas, float x, float y, float radius, bool isOpen, SKColor color)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(radius);
        canvas.DrawPath(isOpen ? s_opened : s_closed, paint);
        canvas.Restore();
    }
}
