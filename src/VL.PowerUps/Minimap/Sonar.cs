using System.Diagnostics;
using SkiaSharp;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Minimap;

/// <summary>
/// Shows in the patch where one aims with a link: the beam with distances, rings around the pins in it, and at the edges those that lie outside of the view, gray if they aren't in the beam.
/// vvvv highlights all pins that fit by itself, and one wants to see the patch, so this stays in the background. The map shows more.
/// It is only attached to the patch editor while the keys for aiming are held.
/// </summary>
sealed class Sonar(LinkHopper links) : IDisposable
{
    const int MaxLabels = 4;
    const float OtherSpacing = 36;
    const string Arrow = "M9 0 L-5 -7 L-2 0 L-5 7 Z";

    readonly record struct Blip(SKPoint Place, SKPoint Direction, int Target, int Count, bool IsCurrent);

    readonly SKPaint _paint = new() { IsAntialias = true };
    readonly List<Blip> _blips = new();
    // The other pins outside of the view. There can be thousands, so only one is kept for each piece of the edge.
    readonly List<(SKPoint Place, SKPoint Direction)> _others = new();
    readonly HashSet<(int, int)> _taken = new();
    SkiaControl? _surface;
    int _version;

    /// <summary>Call each frame. Moves of the mouse in between are drawn together.</summary>
    public void Tick()
    {
        var surface = links.IsAiming ? links.Surface : null;
        if (surface != _surface)
        {
            Detach();
            _surface = surface;
            if (surface != null) surface.OnRender += Render;
        }
        else if (_version == links.Version) return;
        _version = links.Version;
        _surface?.Invalidate();
    }

    void Detach()
    {
        if (_surface == null) return;
        _surface.OnRender -= Render;
        if (!_surface.IsDisposed) _surface.Invalidate();
        _surface = null;
    }

    /// <summary>An exception in here must not reach vvvv, it would stop drawing the patch.</summary>
    void Render(CallerInfo caller)
    {
        if (!links.IsAiming || ActivePatch.Current is not { } patch || patch.Control != _surface) return;
        var saved = caller.Canvas.Save();
        try
        {
            caller.Canvas.SetMatrix(SKMatrix.Identity);
            Draw(caller.Canvas, patch, patch.Control.DeviceDpi / 96f);
        }
        catch (Exception e)
        {
            Trace.TraceError($"VL.PowerUps, Minimap: {e}");
        }
        finally
        {
            caller.Canvas.RestoreToCount(saved);
        }
    }

    void Draw(SKCanvas canvas, ActivePatch patch, float dpi)
    {
        var size = patch.Control.ClientSize;
        var view = SKRect.Create(size.Width, size.Height);
        var start = ToPixels(links.Start);
        if (links.Direction is { } direction) DrawFaintBeam(canvas, start, direction, view, SKPoint.Distance(start, ToPixels(links.Aim)), dpi);

        // Free pins are filled softly, those with a link are only a ring, like on the map
        using var glow = new SKPath { FillType = SKPathFillType.Winding };
        using var rings = new SKPath();
        (SKPoint Place, bool IsFree)? current = null;
        // Around the pin, also when zoomed in
        var ring = Math.Max(7 * dpi, 6 * SKPoint.Distance(ToPixels(new SKPoint(0, 0)), ToPixels(new SKPoint(1, 0))));
        _blips.Clear();
        _others.Clear();
        _taken.Clear();
        for (var i = 0; i < links.Targets.Count; i++)
        {
            var place = ToPixels(links.Targets[i].Position);
            if (i != links.Current && !links.IsInBeam(i))
            {
                if (!view.Contains(place)) AddOther(place, start, view, dpi);
                continue;
            }
            if (view.Contains(place))
            {
                var isFree = links.Targets[i].IsFree;
                if (i == links.Current)
                {
                    current = (place, isFree);
                    continue;
                }
                rings.AddCircle(place.X, place.Y, ring);
                if (isFree) glow.AddCircle(place.X, place.Y, ring);
            }
            else AddBlip(i, place, start, view, dpi);
        }
        _paint.IsStroke = false;
        _paint.Color = EditorTheme.Match.WithAlpha(70);
        canvas.DrawPath(glow, _paint);
        _paint.IsStroke = true;
        _paint.StrokeWidth = 1.2f * dpi;
        _paint.Color = EditorTheme.Match.WithAlpha(150);
        canvas.DrawPath(rings, _paint);
        if (current is { } chosen)
        {
            if (chosen.IsFree)
            {
                _paint.IsStroke = false;
                _paint.Color = EditorTheme.Match.WithAlpha(90);
                canvas.DrawCircle(chosen.Place, ring, _paint);
                _paint.IsStroke = true;
            }
            _paint.StrokeWidth = 2 * dpi;
            _paint.Color = EditorTheme.Match;
            canvas.DrawCircle(chosen.Place, ring, _paint);
            _paint.StrokeWidth = 1.2f * dpi;
            _paint.Color = EditorTheme.Match.WithAlpha(150);
            canvas.DrawCircle(chosen.Place, ring + 4 * dpi, _paint);
        }
        DrawOthers(canvas, dpi);
        DrawBlips(canvas, size, dpi);

        SKPoint ToPixels(SKPoint p)
        {
            var pixel = patch.ToClient(new PointF(p.X, p.Y));
            return new SKPoint(pixel.X, pixel.Y);
        }
    }

    /// <summary>Where the way to the pin leaves the view. Several that leave at the same place share an arrow.</summary>
    void AddBlip(int target, SKPoint place, SKPoint start, SKRect view, float dpi)
    {
        var edge = LinkHopper.EdgeOf(place, start, view, LinkHopper.EdgeInset * dpi);
        var way = place - edge;
        var isCurrent = target == links.Current;
        for (var i = 0; i < _blips.Count; i++)
        {
            var other = _blips[i];
            if (SKPoint.Distance(other.Place, edge) > 24 * dpi) continue;
            // Its place stays with the closest one, or with the one that is chosen
            _blips[i] = isCurrent ? new Blip(edge, way, target, other.Count + 1, true) : other with { Count = other.Count + 1 };
            return;
        }
        _blips.Add(new Blip(edge, way, target, 1, isCurrent));
    }

    void AddOther(SKPoint place, SKPoint start, SKRect view, float dpi)
    {
        var edge = LinkHopper.EdgeOf(place, start, view, LinkHopper.EdgeInset * dpi);
        if (_taken.Add(((int)MathF.Floor(edge.X / (OtherSpacing * dpi)), (int)MathF.Floor(edge.Y / (OtherSpacing * dpi))))) _others.Add((edge, place - edge));
    }

    /// <summary>Gray and without names: there are more pins in that direction.</summary>
    void DrawOthers(SKCanvas canvas, float dpi)
    {
        if (_others.Count == 0) return;
        using var arrow = SKPath.ParseSvgPathData(Arrow);
        using var arrows = new SKPath { FillType = SKPathFillType.Winding };
        for (var i = 0; i < _others.Count; i++)
        {
            var (place, way) = _others[i];
            var isFree = !_blips.Exists(b => SKPoint.Distance(b.Place, place) < 20 * dpi);
            for (var j = 0; j < i && isFree; j++) isFree = SKPoint.Distance(_others[j].Place, place) >= 18 * dpi;
            if (!isFree) continue;
            var matrix = SKMatrix.CreateRotation(MathF.Atan2(way.Y, way.X)).PostConcat(SKMatrix.CreateScale(0.85f * dpi, 0.85f * dpi)).PostConcat(SKMatrix.CreateTranslation(place.X, place.Y));
            arrows.AddPath(arrow, ref matrix);
        }
        _paint.IsStroke = true;
        _paint.StrokeWidth = 2.5f * dpi;
        _paint.Color = EditorTheme.Background;
        canvas.DrawPath(arrows, _paint);
        _paint.IsStroke = false;
        _paint.Color = EditorTheme.Text.WithAlpha(95);
        canvas.DrawPath(arrows, _paint);
    }

    void DrawBlips(SKCanvas canvas, Size size, float dpi)
    {
        if (_blips.Count == 0) return;
        _blips.Sort((a, b) => a.IsCurrent != b.IsCurrent ? b.IsCurrent.CompareTo(a.IsCurrent) : a.Target.CompareTo(b.Target));
        using var arrow = SKPath.ParseSvgPathData(Arrow);
        using var painter = new Painter(canvas);
        var labels = new List<SKRect>();
        foreach (var blip in _blips)
        {
            canvas.Save();
            canvas.Translate(blip.Place);
            canvas.RotateRadians(MathF.Atan2(blip.Direction.Y, blip.Direction.X));
            canvas.Scale(dpi * (blip.IsCurrent ? 1.25f : 1));
            _paint.IsStroke = true;
            _paint.StrokeWidth = 3;
            _paint.Color = EditorTheme.Background;
            canvas.DrawPath(arrow, _paint);
            _paint.IsStroke = false;
            _paint.Color = EditorTheme.Match.WithAlpha((byte)(blip.IsCurrent ? 255 : 150));
            canvas.DrawPath(arrow, _paint);
            canvas.Restore();

            if (labels.Count >= MaxLabels) continue;
            var (name, detail) = ElementNames.Of(links.Targets[blip.Target].Pin.DataHub);
            var pin = detail.Split(" \u00B7 ")[0];
            var text = (pin.Length > 0 ? $"{name}: {pin}" : name) + (blip.Count > 1 ? $"  +{blip.Count - 1}" : "");
            var (width, height) = (Math.Min(painter.Measure(text, 11, blip.IsCurrent) + 12, 220), 19f);
            // Inwards from the arrow
            var (x, y) = (blip.Place.X / dpi, blip.Place.Y / dpi);
            var (right, bottom) = (size.Width / dpi, size.Height / dpi);
            var left = x < 40 ? x + 14 : x > right - 40 ? x - 14 - width : x - width / 2;
            var top = y < 40 && x is >= 40 && x <= right - 40 ? y + 14 : y > bottom - 40 && x >= 40 && x <= right - 40 ? y - 14 - height : y - height / 2;
            var area = SKRect.Create(Math.Clamp(left, 3, Math.Max(3, right - width - 3)), Math.Clamp(top, 3, Math.Max(3, bottom - height - 3)), width, height);
            if (labels.Exists(l => l.IntersectsWith(area))) continue;
            labels.Add(area);
            canvas.Save();
            canvas.Scale(dpi);
            painter.Fill(area, painter.Back.WithAlpha((byte)(blip.IsCurrent ? 235 : 190)), 4);
            painter.Frame(area, blip.IsCurrent ? EditorTheme.Match : painter.Color.WithAlpha(50), 4, blip.IsCurrent ? 1.5f : 1);
            painter.Text(text, area.Left + 6, area.Top + 13.5f, width - 11, 11, blip.IsCurrent, (byte)(blip.IsCurrent ? 255 : 170));
            canvas.Restore();
        }
    }

    /// <summary>Just enough to see where one aims, with quiet arcs to compare distances and a clearer one where the mouse is.</summary>
    void DrawFaintBeam(SKCanvas canvas, SKPoint start, float direction, SKRect view, float reach, float dpi)
    {
        var length = LengthOf(start, view);
        if (length < 1) return;
        var (sin, cos) = MathF.SinCos(direction);
        var color = EditorTheme.Match;
        canvas.Save();
        canvas.ClipRect(view);
        using (var beam = BeamOf(start, direction, length))
        using (var fade = SKShader.CreateRadialGradient(start, length, [color.WithAlpha(26), color.WithAlpha(0)], SKShaderTileMode.Clamp))
        {
            _paint.IsStroke = false;
            _paint.Color = SKColors.White;
            _paint.Shader = fade;
            canvas.DrawPath(beam, _paint);
            _paint.Shader = null;
        }
        _paint.IsStroke = true;
        _paint.StrokeWidth = dpi;
        const float half = LinkHopper.BeamAngle * 180 / MathF.PI;
        var angle = direction * 180 / MathF.PI;
        var spacing = Math.Max(90 * dpi, length / 30);
        for (var i = 1; i * spacing < length; i++)
        {
            // They fade with the distance, like the beam
            _paint.Color = color.WithAlpha((byte)(85 - 45 * i * spacing / length));
            canvas.DrawArc(Around(i * spacing), angle - half, 2 * half, false, _paint);
        }
        _paint.StrokeWidth = 1.6f * dpi;
        _paint.Color = color.WithAlpha(170);
        canvas.DrawArc(Around(reach), angle - half, 2 * half, false, _paint);
        _paint.StrokeWidth = dpi;
        _paint.Color = color.WithAlpha(130);
        canvas.DrawLine(start.X, start.Y, start.X + cos * length, start.Y + sin * length, _paint);
        canvas.Restore();

        SKRect Around(float r) => new(start.X - r, start.Y - r, start.X + r, start.Y + r);
    }

    /// <summary>So far that it reaches every corner.</summary>
    static float LengthOf(SKPoint start, SKRect view)
    {
        var (x, y) = (Math.Max(Math.Abs(view.Left - start.X), Math.Abs(view.Right - start.X)), Math.Max(Math.Abs(view.Top - start.Y), Math.Abs(view.Bottom - start.Y)));
        return MathF.Sqrt(x * x + y * y);
    }

    static SKPath BeamOf(SKPoint start, float direction, float length)
    {
        const float half = LinkHopper.BeamAngle * 180 / MathF.PI;
        var beam = new SKPath();
        beam.MoveTo(start);
        beam.ArcTo(new SKRect(start.X - length, start.Y - length, start.X + length, start.Y + length), direction * 180 / MathF.PI - half, 2 * half, false);
        beam.Close();
        return beam;
    }

    /// <summary>For the map: the direction one aims in, with arcs to compare distances, and a strong one where the mouse is.</summary>
    /// <param name="spacing">Between two arcs.</param>
    public static void DrawBeam(SKCanvas canvas, SKPaint paint, SKPoint start, float direction, SKRect view, float reach, float spacing, float dpi)
    {
        var length = LengthOf(start, view);
        if (length < 1) return;
        const float half = LinkHopper.BeamAngle * 180 / MathF.PI;
        var angle = direction * 180 / MathF.PI;
        var color = EditorTheme.Match;
        canvas.Save();
        canvas.ClipRect(view);

        using (var beam = BeamOf(start, direction, length))
        using (var fade = SKShader.CreateRadialGradient(start, length, [color.WithAlpha(70), color.WithAlpha(8)], SKShaderTileMode.Clamp))
        {
            paint.IsStroke = false;
            paint.Color = SKColors.White;
            paint.Shader = fade;
            canvas.DrawPath(beam, paint);
            paint.Shader = null;
        }

        paint.IsStroke = true;
        paint.StrokeWidth = dpi;
        paint.Color = color.WithAlpha(90);
        spacing = Math.Max(spacing, length / 30);
        for (var r = spacing; r < length; r += spacing) canvas.DrawArc(Around(r), angle - half, 2 * half, false, paint);
        paint.StrokeWidth = 2.5f * dpi;
        paint.Color = color;
        canvas.DrawArc(Around(reach), angle - half, 2 * half, false, paint);
        var (sin, cos) = MathF.SinCos(direction);
        var end = new SKPoint(start.X + cos * length, start.Y + sin * length);
        // With an edge in the color of the patch it can be seen on top of anything
        paint.StrokeWidth = 4 * dpi;
        paint.Color = EditorTheme.Background.WithAlpha(150);
        canvas.DrawLine(start, end, paint);
        paint.StrokeWidth = 1.8f * dpi;
        paint.Color = color;
        canvas.DrawLine(start, end, paint);
        canvas.Restore();

        SKRect Around(float r) => new(start.X - r, start.Y - r, start.X + r, start.Y + r);
    }

    /// <summary>The pins that fit: filled if they are free, a ring if they have a link already, larger in the beam. Collected first, so that thousands are drawn at once.</summary>
    public sealed class Pins : IDisposable
    {
        readonly SKPath _free = new() { FillType = SKPathFillType.Winding }, _used = new();
        readonly HashSet<(int, int)> _taken = new();
        (SKPoint Place, bool IsFree)? _current;

        public void Add(LinkHopper links, int index, SKPoint place, float radius)
        {
            var isFree = links.Targets[index].IsFree;
            if (index == links.Current)
            {
                _current = (place, isFree);
                return;
            }
            // The pins of a node can be so close that one dot stands for several. Free ones come first and win.
            if (!_taken.Add(((int)MathF.Floor(place.X / radius / 1.4f), (int)MathF.Floor(place.Y / radius / 1.4f)))) return;
            (isFree ? _free : _used).AddCircle(place.X, place.Y, radius * (links.IsInBeam(index) ? 1.3f : 1) * (isFree ? 1 : 0.85f));
        }

        public void Draw(SKCanvas canvas, SKPaint paint, float radius, float dpi)
        {
            var (color, back) = (EditorTheme.Input, EditorTheme.Background);
            paint.IsStroke = true;
            paint.StrokeWidth = 3 * dpi;
            paint.Color = back;
            canvas.DrawPath(_free, paint);
            paint.StrokeWidth = 4 * dpi;
            canvas.DrawPath(_used, paint);
            paint.IsStroke = false;
            paint.Color = color;
            canvas.DrawPath(_free, paint);
            paint.IsStroke = true;
            paint.StrokeWidth = 1.6f * dpi;
            canvas.DrawPath(_used, paint);
            if (_current is not { } current) return;

            paint.StrokeWidth = radius;
            paint.Color = EditorTheme.Match.WithAlpha(90);
            canvas.DrawCircle(current.Place, radius * 2.1f, paint);
            paint.IsStroke = !current.IsFree;
            paint.StrokeWidth = 2.5f * dpi;
            paint.Color = EditorTheme.Match;
            canvas.DrawCircle(current.Place, radius * 1.6f, paint);
            paint.IsStroke = true;
            paint.StrokeWidth = 1.5f * dpi;
            paint.Color = EditorTheme.Text;
            canvas.DrawCircle(current.Place, radius * 1.6f + (current.IsFree ? 0 : 2 * dpi), paint);
        }

        public void Dispose()
        {
            _free.Dispose();
            _used.Dispose();
        }
    }

    public void Dispose()
    {
        Detach();
        _paint.Dispose();
    }
}
