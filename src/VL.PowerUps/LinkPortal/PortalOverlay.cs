using System.Diagnostics;
using SkiaSharp;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.LinkPortal;

/// <summary>Draws the link in the hand on top of the patch: the nodes one can get into, the pins that fit, the way so far.</summary>
sealed class PortalOverlay(LinkPortalPowerUp portal) : IDisposable
{
    const double ArriveSeconds = 0.25, CelebrateSeconds = 0.6, SaySeconds = 2.5;

    readonly SKPaint _paint = new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round };
    readonly SKPath _path = new();
    long _arrived, _celebrated, _said;
    SKPoint _celebration;
    SkiaControl? _celebrating;
    string _message = "";
    (Point, int, int, bool, bool, int) _shown;

    public SkiaControl? Surface { get; set; }

    /// <summary>Where a click goes back out while the keys are held, in pixels.</summary>
    public SKRect OutArea { get; private set; }

    static SKColor Entry => EditorTheme.Match; // where the link comes in
    static SKColor Way => EditorTheme.Input; // where it can go

    public void Arrive() => _arrived = Stopwatch.GetTimestamp();

    public void Say(string message) => (_message, _said) = (message, Stopwatch.GetTimestamp());

    /// <summary>Shows for a moment that it is connected.</summary>
    public void Celebrate(SKPoint place, SkiaControl? surface)
    {
        StopCelebrating();
        if (surface == null) return;
        (_celebration, _celebrating, _celebrated) = (place, surface, Stopwatch.GetTimestamp());
        surface.OnRender += RenderCelebration;
    }

    void StopCelebrating()
    {
        if (_celebrating != null) _celebrating.OnRender -= RenderCelebration;
        _celebrating = null;
    }

    /// <summary>Call each frame. Draws again only if something changed.</summary>
    public void Tick()
    {
        if (_celebrating != null)
        {
            _celebrating.Invalidate();
            if (Since(_celebrated) > CelebrateSeconds) StopCelebrating();
        }
        if (Surface is not { IsDisposed: false } surface) return;
        var now = (portal.Mouse, portal.Current, portal.Hovered, portal.IsHeld, portal.IsAtOut, portal.Uses);
        if (now == _shown && Since(_arrived) > ArriveSeconds + 0.1 && Since(_said) > SaySeconds + 0.1) return;
        _shown = now;
        surface.Invalidate();
    }

    static double Since(long time) => time == 0 ? double.MaxValue : Stopwatch.GetElapsedTime(time).TotalSeconds;

    public void Render(CallerInfo caller) => Draw(caller, DrawPortal);

    void RenderCelebration(CallerInfo caller) => Draw(caller, DrawCelebration);

    /// <summary>In pixels. An exception in here must not reach vvvv, it would stop drawing the patch.</summary>
    static void Draw(CallerInfo caller, Action<SKCanvas, ActivePatch, float> draw)
    {
        if (ActivePatch.Current is not { } patch) return;
        var saved = caller.Canvas.Save();
        try
        {
            caller.Canvas.SetMatrix(SKMatrix.Identity);
            draw(caller.Canvas, patch, patch.Control.DeviceDpi / 96f);
        }
        catch (Exception e)
        {
            Trace.TraceError($"VL.PowerUps, Link Portal: {e}");
        }
        finally
        {
            caller.Canvas.RestoreToCount(saved);
        }
    }

    void DrawPortal(SKCanvas canvas, ActivePatch patch, float dpi)
    {
        if (patch.Control != Surface) return;
        using var painter = new Painter(canvas);
        var size = patch.Control.ClientSize;
        if (portal.IsHeld) DrawExits(canvas, painter, patch, size, dpi);
        if (portal.IsCarrying)
        {
            if (!portal.IsHeld) DrawTargets(canvas, patch, dpi);
            DrawLink(canvas, patch, size, dpi);
            DrawArrival(canvas, size, dpi);
        }
        if (portal.IsHeld && portal.IsCarrying) DrawOut(canvas, painter, size, dpi);
        else OutArea = default;
        DrawTexts(canvas, painter, size, dpi);
    }

    /// <summary>All that one can go into. The rest of the patch steps back a little, so that these stand out.</summary>
    void DrawExits(SKCanvas canvas, Painter painter, ActivePatch patch, Size size, float dpi)
    {
        var view = SKRect.Create(size.Width, size.Height);
        using var doors = new SKPath();
        foreach (var exit in portal.Exits)
        {
            if (exit.WhyNot != null) continue;
            var area = ToPixels(patch, exit.Area);
            area.Inflate(4 * dpi, 4 * dpi);
            if (area.IntersectsWith(view)) doors.AddRoundRect(area, 6 * dpi, 6 * dpi);
        }
        canvas.Save();
        canvas.ClipPath(doors, SKClipOperation.Difference, true);
        canvas.DrawColor(EditorTheme.Background.WithAlpha(110), SKBlendMode.SrcOver);
        canvas.Restore();
        Stroke(Way.WithAlpha(90), 5 * dpi);
        canvas.DrawPath(doors, _paint);
        Stroke(Way, 1.5f * dpi);
        canvas.DrawPath(doors, _paint);

        if (portal.Hovered < 0 || portal.Hovered >= portal.Exits.Count) return;
        var hovered = portal.Exits[portal.Hovered];
        var place = ToPixels(patch, hovered.Area);
        place.Inflate(4 * dpi, 4 * dpi);
        string label;
        if (hovered.WhyNot is { } reason) label = reason;
        else
        {
            Stroke(Entry.WithAlpha(90), 8 * dpi);
            canvas.DrawRoundRect(place, 6 * dpi, 6 * dpi, _paint);
            Stroke(Entry, 3 * dpi);
            canvas.DrawRoundRect(place, 6 * dpi, 6 * dpi, _paint);
            var definition = hovered.Definition;
            label = $"Go into {definition.Name}" + (definition.Document.Identity != patch.Canvas.Document.Identity ? $"  in {definition.Document.FileName}" : "");
        }
        Label(canvas, painter, label, place.MidX / dpi, place.Bottom / dpi + 6, size, dpi, hovered.WhyNot == null);
    }

    void DrawOut(SKCanvas canvas, Painter painter, Size size, float dpi)
    {
        var (width, height) = (size.Width / dpi, size.Height / dpi);
        var y = portal.IsInput ? 14 : height - 14 - 24;
        OutArea = Label(canvas, painter, "Back out", width / 2, y, size, dpi, portal.IsAtOut);
        OutArea = SKRect.Inflate(OutArea, 10 * dpi, 8 * dpi);
    }

    /// <summary>A line of text in a box, centered there. Returns the box in pixels.</summary>
    static SKRect Label(SKCanvas canvas, Painter painter, string text, float x, float y, Size size, float dpi, bool isStrong)
    {
        var width = Math.Min(size.Width / dpi - 8, painter.Measure(text, 11.5f, isStrong) + 18);
        var area = SKRect.Create(Math.Clamp(x - width / 2, 4, Math.Max(4, size.Width / dpi - width - 4)), Math.Min(y, size.Height / dpi - 26), width, 23);
        canvas.Save();
        canvas.Scale(dpi);
        painter.Fill(area, painter.Back.WithAlpha(240), 5);
        painter.Frame(area, isStrong ? Entry : painter.Color.WithAlpha(110), 5, isStrong ? 1.5f : 1);
        painter.Text(text, area.Left + 9, area.Top + 15.5f, width - 17, 11.5f, isStrong);
        canvas.Restore();
        return new SKRect(area.Left * dpi, area.Top * dpi, area.Right * dpi, area.Bottom * dpi);
    }

    void DrawTargets(SKCanvas canvas, ActivePatch patch, float dpi)
    {
        for (var i = 0; i < portal.Targets.Count; i++)
        {
            var target = portal.Targets[i];
            var place = patch.ToClient(new PointF(target.Place.X, target.Place.Y));
            var isCurrent = i == portal.Current;
            if (isCurrent) { Stroke(Entry.WithAlpha(90), 6 * dpi); canvas.DrawCircle(place.X, place.Y, 9 * dpi, _paint); }
            // Hollow: it is connected already, that link would be replaced
            Stroke(isCurrent ? Entry : Way, 1.8f * dpi);
            _paint.IsStroke = !target.IsFree;
            canvas.DrawCircle(place.X, place.Y, (isCurrent ? 6 : 4) * dpi, _paint);
        }
    }

    void DrawLink(SKCanvas canvas, ActivePatch patch, Size size, float dpi)
    {
        var end = portal.Mouse;
        if (portal.Current >= 0) end = patch.ToClient(new PointF(portal.Targets[portal.Current].Place.X, portal.Targets[portal.Current].Place.Y));
        SKPoint start;
        if (portal.Origin is { } origin)
        {
            var pixel = patch.ToClient(new PointF(origin.X, origin.Y));
            start = new SKPoint(pixel.X, pixel.Y);
        }
        else
        {
            // From the edge of the patch, through the pin that doesn't exist yet
            start = new SKPoint(size.Width / 2f + (end.X - size.Width / 2f) * 0.6f, portal.IsInput ? 0 : size.Height);
            Stroke(Entry.WithAlpha(80), 9 * dpi);
            canvas.DrawOval(start.X, start.Y, 34 * dpi, 9 * dpi, _paint);
            Stroke(Entry, 3 * dpi);
            canvas.DrawOval(start.X, start.Y, 34 * dpi, 9 * dpi, _paint);
        }
        var bend = Math.Max(30 * dpi, Math.Abs(end.Y - start.Y) * 0.4f) * (portal.IsInput ? 1 : -1);
        _path.Rewind();
        _path.MoveTo(start);
        _path.CubicTo(start.X, start.Y + bend, end.X, end.Y - bend, end.X, end.Y);
        Stroke(EditorTheme.Background.WithAlpha(200), 5 * dpi);
        canvas.DrawPath(_path, _paint);
        Stroke(Entry, 2.2f * dpi);
        if (portal.Current < 0)
        {
            using var dashes = SKPathEffect.CreateDash([7 * dpi, 6 * dpi], 0);
            _paint.PathEffect = dashes;
            canvas.DrawPath(_path, _paint);
            _paint.PathEffect = null;
        }
        else canvas.DrawPath(_path, _paint);
    }

    void DrawArrival(SKCanvas canvas, Size size, float dpi)
    {
        var t = (float)(Since(_arrived) / ArriveSeconds);
        if (t >= 1) return;
        t = 1 - (1 - t) * (1 - t);
        Stroke(Entry.WithAlpha((byte)(230 * (1 - t))), (3 + 16 * (1 - t)) * dpi);
        canvas.DrawOval(size.Width / 2f, size.Height / 2f, size.Width * 0.72f * t, size.Height * 0.72f * t, _paint);
    }

    void DrawTexts(SKCanvas canvas, Painter painter, Size size, float dpi)
    {
        canvas.Scale(dpi);
        var (width, height) = (size.Width / dpi, size.Height / dpi);
        if (TextNow() is not { } text) return;
        var wide = Math.Min(width - 20, painter.Measure(text, 12) + 24);
        var area = SKRect.Create((width - wide) / 2, height - 40, wide, 26);
        painter.Fill(area, painter.Back.WithAlpha(235), 5);
        painter.Frame(area, painter.Color.WithAlpha(110), 5, 1);
        painter.Text(text, area.Left + 12, area.Top + 17.5f, wide - 24, 12);
    }

    /// <summary>Only what one wouldn't expect: consequences elsewhere, or that it doesn't work. Everything else can be seen.</summary>
    string? TextNow()
    {
        if (Since(_said) < SaySeconds) return _message;
        if (portal.IsHeld) return portal.Exits.Any(e => e.WhyNot == null) ? null : "There is no node here to go into";
        if (!portal.IsCarrying) return null;
        if (portal.Current < 0 && portal.Targets.Count == 0) return "No pin fits here. Click an empty place to make one";
        var isShared = portal.NewPins > 0 && portal.Uses > 1;
        var replaces = portal.Current >= 0 && !portal.Targets[portal.Current].IsFree;
        return (isShared, replaces) switch
        {
            (true, true) => $"Changes a patch that is used in {portal.Uses} places, and replaces the link at this pin",
            (true, false) => $"Changes a patch that is used in {portal.Uses} places",
            (false, true) => "Replaces the link at this pin",
            _ => null,
        };
    }

    void DrawCelebration(SKCanvas canvas, ActivePatch patch, float dpi)
    {
        if (patch.Control != _celebrating) return;
        var t = (float)Math.Min(1, Since(_celebrated) / CelebrateSeconds);
        var place = patch.ToClient(new PointF(_celebration.X, _celebration.Y));
        var fade = (byte)(255 * (1 - t));
        Stroke(Entry.WithAlpha(fade), 3 * dpi);
        canvas.DrawCircle(place.X, place.Y, (6 + 34 * MathF.Sqrt(t)) * dpi, _paint);
        for (var i = 0; i < 8; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.PI / 4 + 0.3f);
            var (from, to) = ((12 + 26 * MathF.Sqrt(t)) * dpi, (16 + 38 * MathF.Sqrt(t)) * dpi);
            canvas.DrawLine(place.X + cos * from, place.Y + sin * from, place.X + cos * to, place.Y + sin * to, _paint);
        }
    }

    void Stroke(SKColor color, float width)
    {
        _paint.IsStroke = true;
        _paint.StrokeWidth = width;
        _paint.Color = color;
    }

    static SKRect ToPixels(ActivePatch patch, SKRect area)
    {
        var (a, b) = (patch.ToClient(new PointF(area.Left, area.Top)), patch.ToClient(new PointF(area.Right, area.Bottom)));
        return new SKRect(a.X, a.Y, b.X, b.Y);
    }

    public void Dispose()
    {
        StopCelebrating();
        _paint.Dispose();
        _path.Dispose();
    }
}
