using System.Collections.Immutable;
using System.Diagnostics;
using System.Drawing;
using SkiaSharp;
using VL.Core.Viewer.GraphicalEditor;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.LiveView;

/// <summary>
/// Draws only what is out of the ordinary on top of the patch: single changes, null, very large spreads and what doesn't run.
/// What changes all the time is the normal case, its link just gets a little stronger. The only color of its own is the one of a pulse.
/// </summary>
sealed class LiveOverlay(PatchListener listener) : IDisposable
{
    const double Pulse = 0.45, Bang = 0.8, Afterglow = 0.7;
    public const int LargeCount = 1000;

    readonly SKPaint _paint = new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    readonly LineMesh _mesh = new();
    readonly SKPath _cut = new(), _rings = new();
    readonly SKPathEffect _broken = SKPathEffect.CreateDash([5, 6], 0);
    readonly List<(SKPoint Place, string Text)> _counts = new();

    /// <summary>Says why there is nothing to see. Null in all other cases.</summary>
    public string? Message { get; set; }
    /// <summary>Whether another power-up needs the attention now.</summary>
    public Func<bool> IsAside { get; set; } = () => false;
    /// <summary>Whether something still moves, so it has to be drawn again.</summary>
    public bool IsMoving { get; private set; }
    /// <summary>Whether to show what doesn't run. Not while the whole patch stands still.</summary>
    public Func<PatchListener.Probe, bool> IsIdle { get; set; } = _ => false;

    static SKColor News => EditorTheme.Match;

    /// <summary>An exception in here must not reach vvvv, it would stop drawing the patch.</summary>
    public void Render(CallerInfo caller)
    {
        IsMoving = false;
        if (IsAside() || ActivePatch.Current is not { } patch) return;
        var canvas = caller.Canvas;
        var saved = canvas.Save();
        try
        {
            var dpi = patch.Control.DeviceDpi / 96f;
            var size = patch.Control.ClientSize;
            var area = patch.VisibleArea;
            var scale = patch.View.ZoomFactor * dpi;
            canvas.SetMatrix(SKMatrix.CreateScale(scale, scale));
            canvas.Translate(-area.X, -area.Y);
            DrawPatch(canvas, Math.Clamp(1 / patch.View.ZoomFactor, 0.4f, 2.5f));
            canvas.SetMatrix(SKMatrix.CreateScale(dpi, dpi));
            using var painter = new Painter(canvas);
            foreach (var (place, text) in _counts) Label(painter, text, (place.X - area.X) * scale / dpi, (place.Y - area.Y) * scale / dpi, 10);
            if (Message != null) Label(painter, Message, size.Width / dpi / 2, size.Height / dpi - 26, 11, size.Width / dpi - 8);
        }
        catch (Exception e)
        {
            Trace.TraceError($"VL.PowerUps, Live View: {e}");
        }
        finally
        {
            canvas.RestoreToCount(saved);
        }
    }

    void DrawPatch(SKCanvas canvas, float unit)
    {
        var now = Stopwatch.GetTimestamp();
        _counts.Clear();
        _mesh.Begin(canvas, unit);
        _cut.Rewind();
        _rings.Rewind();
        foreach (var box in listener.Boxes)
            if (IsIdle(box.Probe)) Veil(canvas, box.Area);

        foreach (var wire in listener.Wires)
        {
            var signal = wire.Signal;
            // An idle target means nothing arrives there, even if the source still delivers
            var isIdle = wire.From is { } from && IsIdle(from) || wire.To is { } to && IsIdle(to);
            var isPulse = signal.Pulsed != 0 && Since(signal.Pulsed, now) <= (signal.IsBang ? Bang : Pulse) + Afterglow;
            // Most links have nothing to tell. For them it ends here.
            if (!isIdle && !(signal.IsKnown && (signal.IsNull || signal.IsSteady || signal.Count >= LargeCount || isPulse))) continue;
            var points = PointsOf(wire.Line);
            var length = LineMesh.LengthOf(points);
            if (length <= 0) continue;
            if (isIdle)
            {
                _mesh.Line(points, length, EditorTheme.Background.WithAlpha(150), 2);
                continue;
            }
            if (signal.IsNull)
            {
                // By its shape, not by a color: the link is cut
                _mesh.Line(points, length, EditorTheme.Background, 3);
                _cut.MoveTo(points[0].X, points[0].Y);
                for (var i = 1; i < points.Length; i++) _cut.LineTo(points[i].X, points[i].Y);
                var middle = LineMesh.PlaceAt(points, length / 2);
                _rings.AddCircle(middle.X, middle.Y, 4.5f * unit);
                continue;
            }
            var isLarge = signal.Count >= LargeCount;
            if (isLarge) _counts.Add((LineMesh.PlaceAt(points, length / 2), Short(signal.Count)));
            var width = isLarge ? 3 + MathF.Log10(signal.Count) * 0.5f : 2;
            var color = wire.Line.Style?.Stroke?.Color ?? EditorTheme.Pad;
            if (isLarge || signal.IsSteady) _mesh.Line(points, length, color, width);
            if (isPulse) AddPulse(points, length, signal, Since(signal.Pulsed, now), width);
        }
        _mesh.End();
        if (_cut.IsEmpty) return;
        _paint.PathEffect = _broken;
        Stroke(canvas, _cut, EditorTheme.Text, 1.6f * unit);
        _paint.PathEffect = null;
        _paint.IsStroke = false;
        _paint.Color = EditorTheme.Background;
        canvas.DrawPath(_rings, _paint);
        Stroke(canvas, _rings, EditorTheme.Text, 1.6f * unit);
    }

    void AddPulse(ReadOnlySpan<PointF> points, float length, Signal signal, double age, float thick)
    {
        var travel = signal.IsBang ? Bang : Pulse;
        IsMoving = true;
        var glow = age < travel ? 1 : 1 - (age - travel) / Afterglow;
        var head = length * (float)Math.Min(1, age / travel);
        _mesh.Line(points, head, News.WithAlpha((byte)((signal.IsBang ? 110 : 60) * glow)), thick + (signal.IsBang ? 6 : 3));
        _mesh.Line(points, head, News.WithAlpha((byte)(220 * glow)), thick + 0.8f);
        if (age < travel) _mesh.Dot(LineMesh.PlaceAt(points, head), signal.IsBang ? 6 : 4, News);
    }

    /// <summary>vvvv keeps them in one block, so there is nothing to copy.</summary>
    static ReadOnlySpan<PointF> PointsOf(IPolygon line) => line.Points is ImmutableArray<PointF> { IsDefault: false } own ? own.AsSpan() : line.Points.ToArray();

    void Veil(SKCanvas canvas, SKRect area)
    {
        _paint.IsStroke = false;
        _paint.Color = EditorTheme.Background.WithAlpha(150);
        canvas.DrawRect(area, _paint);
    }

    void Stroke(SKCanvas canvas, SKPath path, SKColor color, float width)
    {
        _paint.IsStroke = true;
        _paint.StrokeWidth = width;
        _paint.Color = color;
        canvas.DrawPath(path, _paint);
    }

    static void Label(Painter painter, string text, float x, float y, float size, float most = float.MaxValue)
    {
        var width = Math.Min(most, painter.Measure(text, size) + size);
        var box = SKRect.Create(x - width / 2, y - size * 0.7f, width, size * 1.4f);
        painter.Fill(box, painter.Back.WithAlpha(230), 4);
        painter.Frame(box, painter.Color.WithAlpha(110), 4, 1);
        painter.Text(text, box.Left + size / 2, box.Top + size * 1.05f, width - size + 0.5f, size);
    }

    static string Short(int count) => count switch
    {
        >= 1_000_000 => FormattableString.Invariant($"{count / 1e6:0.#}M"),
        >= 1_000 => FormattableString.Invariant($"{count / 1e3:0.#}k"),
        _ => count.ToString(),
    };

    static double Since(long time, long now) => Stopwatch.GetElapsedTime(time, now).TotalSeconds;

    public void Dispose()
    {
        _paint.Dispose();
        _mesh.Dispose();
        _cut.Dispose();
        _rings.Dispose();
        _broken.Dispose();
    }
}
