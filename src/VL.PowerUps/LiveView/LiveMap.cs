using System.Diagnostics;
using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;

namespace VL.PowerUps.LiveView;

/// <summary>
/// The live view on the Minimap: where something happens in the whole patch, also outside of the view. A pulse runs along the link
/// and lights up what it reaches. What stays the same for a while is in a picture that is only drawn again when it changes.
/// </summary>
sealed class LiveMap(PatchListener listener, Func<PatchListener.Probe, bool> isIdle) : IDisposable
{
    const double Travel = 0.45, Bang = 0.8, Afterglow = 0.9;
    static readonly long s_paintInterval = Stopwatch.Frequency / 25, s_lookInterval = Stopwatch.Frequency / 3;

    readonly Dictionary<ElementId, SKPoint[]> _lines = new(); // on the map, looked up when they are needed
    MapImage? _map;
    SKImage? _still;
    long _nextPaint, _nextLook;
    int _state, _news;
    bool _isMoving;

    /// <summary>Call each frame while the map shows it. Returns true if there is something new to draw.</summary>
    public bool Tick(MapImage map, float dpi)
    {
        var now = Stopwatch.GetTimestamp();
        var isNew = map != _map;
        if (isNew || now >= _nextLook)
        {
            _nextLook = now + s_lookInterval;
            var state = StateNow();
            if (isNew || state != _state)
            {
                (_map, _state, isNew) = (map, state, true);
                _lines.Clear(); // an edit can move them
                DrawStill(map, dpi);
            }
        }
        if (!isNew && (now < _nextPaint || !_isMoving && _news == listener.MapNews)) return false;
        _nextPaint = now + s_paintInterval;
        _news = listener.MapNews;
        return true;
    }

    /// <summary>Changes when the picture of what stays the same has to be drawn again.</summary>
    int StateNow()
    {
        var state = new HashCode();
        state.Add(listener.AllWires.Count);
        foreach (var wire in listener.AllWires) state.Add(LookOf(wire));
        foreach (var box in listener.AllBoxes) state.Add(isIdle(box.Probe));
        return state.ToHashCode();
    }

    enum Look { Nothing, Steady, Null }

    Look LookOf(PatchListener.Wire wire)
    {
        var signal = wire.Signal;
        if (!signal.IsKnown || wire.From is { } from && isIdle(from) || wire.To is { } to && isIdle(to)) return Look.Nothing;
        return signal.IsNull ? Look.Null : signal.IsSteady ? Look.Steady : Look.Nothing;
    }

    void DrawStill(MapImage map, float dpi)
    {
        _still?.Dispose();
        using var surface = SKSurface.Create(new SKImageInfo(map.Image.Width, map.Image.Height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true };
        using var steady = new SKPath();
        using var rings = new SKPath();
        foreach (var wire in listener.AllWires)
        {
            var look = LookOf(wire);
            if (look == Look.Nothing) continue;
            var points = LineOf(wire, map);
            if (points.Length < 2) continue;
            if (look == Look.Steady)
            {
                steady.MoveTo(points[0]);
                for (var i = 1; i < points.Length; i++) steady.LineTo(points[i]);
                continue;
            }
            var (a, b) = (points[0], points[^1]);
            rings.AddCircle((a.X + b.X) / 2, (a.Y + b.Y) / 2, 2.5f * dpi);
        }
        paint.Color = EditorTheme.Background.WithAlpha(170);
        foreach (var box in listener.AllBoxes)
            if (isIdle(box.Probe)) canvas.DrawRect(map.ToMap(box.Area), paint);
        paint.IsStroke = true;
        paint.StrokeWidth = 1.2f * dpi;
        paint.Color = EditorTheme.Text.WithAlpha(130);
        canvas.DrawPath(steady, paint);
        paint.IsStroke = false;
        paint.Color = EditorTheme.Background;
        canvas.DrawPath(rings, paint);
        paint.IsStroke = true;
        paint.Color = EditorTheme.Text;
        canvas.DrawPath(rings, paint);
        _still = surface.Snapshot();
    }

    public void Render(SKCanvas canvas, SKPaint paint, MapImage map, float dpi)
    {
        _isMoving = false;
        if (_still != null && map == _map) canvas.DrawImage(_still, 0, 0);
        var now = Stopwatch.GetTimestamp();
        foreach (var wire in listener.AllWires)
        {
            var signal = wire.Signal;
            if (signal.Pulsed == 0) continue;
            var travel = signal.IsBang ? Bang : Travel;
            var age = Stopwatch.GetElapsedTime(signal.Pulsed, now).TotalSeconds;
            if (age > travel + Afterglow) continue;
            var points = LineOf(wire, map);
            if (points.Length < 2) continue;
            _isMoving = true;
            var glow = age < travel ? 1 : 1 - (float)((age - travel) / Afterglow);
            paint.Color = EditorTheme.Match.WithAlpha((byte)(230 * glow));
            var head = DrawUntil(canvas, paint, points, (float)Math.Min(1, age / travel), dpi);
            paint.IsStroke = false;
            if (age < travel) canvas.DrawCircle(head, (signal.IsBang ? 3 : 2.2f) * dpi, paint);
            else if (wire.ToArea is not { } area) canvas.DrawCircle(head, 3.5f * dpi, paint);
            else // links are thin on the map, so the node says it too
            {
                var node = map.ToMap(area);
                node.Inflate(Math.Max(1.5f * dpi, (5 * dpi - node.Width) / 2), Math.Max(1.5f * dpi, (5 * dpi - node.Height) / 2));
                canvas.DrawRoundRect(node, 2 * dpi, 2 * dpi, paint);
            }
        }
    }

    static SKPoint DrawUntil(SKCanvas canvas, SKPaint paint, SKPoint[] points, float part, float dpi)
    {
        var left = 0f;
        for (var i = 1; i < points.Length; i++) left += SKPoint.Distance(points[i - 1], points[i]);
        left *= part;
        paint.IsStroke = true;
        paint.StrokeWidth = 1.8f * dpi;
        var place = points[0];
        for (var i = 1; i < points.Length && left > 0; i++)
        {
            var length = SKPoint.Distance(points[i - 1], points[i]);
            if (length <= 0) continue;
            var t = Math.Min(1, left / length);
            var next = new SKPoint(points[i - 1].X + (points[i].X - points[i - 1].X) * t, points[i - 1].Y + (points[i].Y - points[i - 1].Y) * t);
            canvas.DrawLine(place, next, paint);
            (place, left) = (next, left - length);
        }
        return place;
    }

    /// <summary>The same line as the map draws. In the patch, vvvv has its own with more bends.</summary>
    SKPoint[] LineOf(PatchListener.Wire wire, MapImage map)
    {
        if (_lines.TryGetValue(wire.Link.Identity, out var line)) return line;
        var pairs = new List<SKPoint>();
        PatchShapes.AddLine(wire.Link, pairs);
        return _lines[wire.Link.Identity] = pairs.Select(map.ToMap).ToArray();
    }

    /// <summary>Holds on to nothing until the next Tick.</summary>
    public void Forget()
    {
        _still?.Dispose();
        _still = null;
        _map = null;
        _lines.Clear();
        _nextLook = 0;
        _isMoving = false;
    }

    public void Dispose() => Forget();
}
