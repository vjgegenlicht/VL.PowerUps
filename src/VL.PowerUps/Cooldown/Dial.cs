using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.Cooldown;

/// <summary>What one can click.</summary>
enum Zone { None, Play, Reset, Stop, Work, Break }

readonly record struct Spot(Zone Zone, int Index = 0)
{
    public bool IsTime => Zone is Zone.Work or Zone.Break;
    public Phase Phase => Zone == Zone.Break ? Phase.Break : Phase.Work;
}

/// <summary>
/// The controls on top of the watch face, made to be used without looking: only the direction from the center counts, all the way to the edges
/// of the window. Center: start and pause. Right: work. Left: break. Higher up is longer. Straight up: reset. Straight down: stop.
/// In a flat window they are in a row, in a tiny one there is only the center.
/// </summary>
sealed class Dial(float width, float height, float dpi)
{
    enum Layout { Ring, Row, Tiny }

    const float Reach = 65; // how far up and down the times go, in degrees
    const float Disc = 0.6f, Cap = 0.25f, Inner = 0.68f; // in radii

    readonly float _radius = Math.Min(Math.Min(width, height) / 2 - 3 * dpi, 150 * dpi);
    readonly SKPoint _center = new(width / 2, height / 2);
    readonly Layout _layout =
        Math.Min(width, height) / 2 >= 48 * dpi ? Layout.Ring : width >= 2.2f * height && width >= 130 * dpi ? Layout.Row : Math.Min(width, height) / 2 >= 34 * dpi ? Layout.Ring : Layout.Tiny;
    float Cell => Math.Min(height - 4 * dpi, width * 0.12f);

    public bool IsLeft(float x) => x < _center.X;

    public Spot At(float x, float y)
    {
        var (dx, dy) = (x - _center.X, y - _center.Y);
        var side = dx < 0 ? Zone.Break : Zone.Work;
        var count = RoundTimer.StepsOf(dx < 0 ? Phase.Break : Phase.Work).Length;
        switch (_layout)
        {
            case Layout.Tiny:
                return new(Zone.Play);
            case Layout.Row:
                var cell = Cell;
                if (Math.Abs(dx) < cell / 2) return new(Zone.Play);
                if (Math.Abs(dx) < cell * 1.5f) return new(dx < 0 ? Zone.Reset : Zone.Stop);
                return new(side, Math.Clamp((int)((Math.Abs(dx) - cell * 1.5f) / (width / 2 - cell * 1.5f) * count), 0, count - 1));
            default:
                if (dx * dx + dy * dy < _radius * _radius * 0.64f * 0.64f)
                    return new(dy < -Cap * _radius ? Zone.Reset : dy > Cap * _radius ? Zone.Stop : Zone.Play);
                var up = MathF.Atan2(-dy, Math.Abs(dx)) * 180 / MathF.PI;
                if (Math.Abs(up) > Reach) return new(up > 0 ? Zone.Reset : Zone.Stop);
                return new(side, Math.Clamp((int)((up + Reach) / (2 * Reach) * count), 0, count - 1));
        }
    }

    /// <param name="spot">Below the mouse.</param>
    /// <param name="told">The time someone is choosing right now, with the button down or the mouse wheel.</param>
    public void Draw(Pen pen, RoundTimer timer, Spot spot, Spot? told, float alpha)
    {
        var ink = new Ink(pen, alpha);
        var number = told ?? (spot.IsTime ? spot : null);
        var middle = number is { } t ? RoundTimer.StepsOf(t.Phase)[t.Index].ToString() : null;
        var middleColor = number?.Zone == Zone.Break ? pen.Break : pen.Text;
        if (_layout == Layout.Tiny)
        {
            var size = Math.Min(width, height) / 2 - 2 * dpi;
            pen.Dot(_center, size, ink.Of(pen.Back, 0.85f));
            if (middle != null) pen.Centered(middle, _center, size * 1.1f, ink.Of(middleColor));
            else Symbol(ink, timer, Zone.Play, _center, size * 0.45f, 1);
        }
        else if (_layout == Layout.Row) Row(ink, timer, spot, told, middle, middleColor);
        else Ring(ink, timer, spot, told, middle, middleColor);
    }

    readonly record struct Ink(Pen Pen, float Alpha)
    {
        public SKColor Of(SKColor color, float by = 1) => color.WithAlpha((byte)(255 * Math.Clamp(by * Alpha, 0, 1)));
    }

    void Ring(Ink ink, RoundTimer timer, Spot spot, Spot? told, string? middle, SKColor middleColor)
    {
        var (pen, r) = (ink.Pen, _radius);
        // The ring: how full each side is, is the time. That can be seen from the corner of the eye.
        foreach (var phase in (ReadOnlySpan<Phase>)[Phase.Break, Phase.Work])
        {
            var steps = RoundTimer.StepsOf(phase);
            var chosen = told is { } t && t.Phase == phase ? t.Index : timer.IndexOf(phase);
            var hovered = spot.IsTime && spot.Phase == phase ? spot.Index : -1;
            var color = phase == Phase.Break ? pen.Break : pen.Text;
            var size = 2 * Reach / steps.Length;
            var gap = 1.2f + 40 * dpi / r;
            for (var i = 0; i < steps.Length; i++)
            {
                var from = Reach - i * size; // on the right, from the bottom up
                var isFull = i <= chosen;
                var strength = isFull ? i == chosen ? 1f : 0.55f : i <= hovered ? 0.34f : 0.14f;
                var (start, sweep) = phase == Phase.Work ? (from - gap / 2, -size + gap) : (180 - from + gap / 2, size - gap);
                pen.Band(_center, r * Inner, r, start, sweep, ink.Of(pen.Back, 0.9f));
                pen.Band(_center, r * Inner, r, start, sweep, ink.Of(color, strength));
                var text = r * 0.125f;
                if (text < 7 * dpi) continue;
                var at = (from - size / 2) * MathF.PI / 180;
                var place = new SKPoint(_center.X + MathF.Cos(at) * r * (Inner + 1) / 2 * (phase == Phase.Work ? 1 : -1), _center.Y + MathF.Sin(at) * r * (Inner + 1) / 2);
                pen.Centered(steps[i].ToString(), place, text, ink.Of(On(pen, color, strength), i == chosen || i == hovered ? 1 : 0.85f), i == chosen);
            }
        }
        // The disc in the middle with its three parts
        pen.Dot(_center, r * Disc, ink.Of(pen.Back, 0.92f));
        if (spot.Zone is Zone.Play or Zone.Reset or Zone.Stop) pen.Slice(_center, r * Disc, spot.Zone == Zone.Reset ? -1 : spot.Zone == Zone.Stop ? 1 : 0, Cap * r, ink.Of(pen.Text, 0.13f));
        pen.Circle(_center, r * Disc, Math.Max(1, dpi), ink.Of(pen.Text, 0.25f));
        var edge = MathF.Sqrt(Disc * Disc - Cap * Cap) * r;
        pen.Line(_center.X - edge, _center.Y - Cap * r, _center.X + edge, _center.Y - Cap * r, dpi, ink.Of(pen.Text, 0.18f));
        pen.Line(_center.X - edge, _center.Y + Cap * r, _center.X + edge, _center.Y + Cap * r, dpi, ink.Of(pen.Text, 0.18f));
        Symbol(ink, timer, Zone.Reset, new(_center.X, _center.Y - r * 0.41f), r * 0.095f, spot.Zone == Zone.Reset ? 1 : 0.65f);
        Symbol(ink, timer, Zone.Stop, new(_center.X, _center.Y + r * 0.41f), r * 0.085f, spot.Zone == Zone.Stop ? 1 : 0.65f);
        if (middle != null) pen.Centered(middle, _center, r * 0.4f, ink.Of(middleColor), true);
        else if (r < 60 * dpi) Symbol(ink, timer, Zone.Play, _center, r * 0.17f, 1);
        else
        {
            Symbol(ink, timer, Zone.Play, new(_center.X - r * 0.31f, _center.Y), r * 0.12f, 1);
            pen.Centered(Moment.Of(timer).Clock, new(_center.X + r * 0.15f, _center.Y), r * 0.22f, ink.Of(Moment.Of(timer).Color(pen)), true);
        }
    }

    /// <summary>Readable on a color that lets the background through.</summary>
    static SKColor On(Pen pen, SKColor color, float strength)
    {
        var mixed = Painter.Mix(pen.Back, color, strength);
        return mixed.Red * 0.3f + mixed.Green * 0.6f + mixed.Blue * 0.1f > 125 ? SKColors.Black : SKColors.White;
    }

    void Row(Ink ink, RoundTimer timer, Spot spot, Spot? told, string? middle, SKColor middleColor)
    {
        var (pen, cell) = (ink.Pen, Cell);
        var area = SKRect.Create(_center.X - cell * 1.5f, _center.Y - cell / 2, cell * 3, cell);
        foreach (var phase in (ReadOnlySpan<Phase>)[Phase.Break, Phase.Work])
        {
            var steps = RoundTimer.StepsOf(phase);
            var chosen = told is { } t && t.Phase == phase ? t.Index : timer.IndexOf(phase);
            var hovered = spot.IsTime && spot.Phase == phase ? spot.Index : -1;
            var color = phase == Phase.Break ? pen.Break : pen.Text;
            var size = (width / 2 - cell * 1.5f - 3 * dpi) / steps.Length;
            for (var i = 0; i < steps.Length; i++)
            {
                var x = phase == Phase.Work ? area.Right + i * size : area.Left - (i + 1) * size;
                var box = SKRect.Create(x + dpi, _center.Y - cell * 0.4f, size - 2 * dpi, cell * 0.8f);
                var strength = i == chosen ? 1f : i < chosen ? 0.55f : i <= hovered ? 0.34f : 0.14f;
                pen.Fill(box, ink.Of(pen.Back, 0.9f), 2 * dpi);
                pen.Fill(box, ink.Of(color, strength), 2 * dpi);
                if (size > 15 * dpi) pen.Centered(steps[i].ToString(), new(box.MidX, box.MidY), Math.Min(10 * dpi, size * 0.55f), ink.Of(On(pen, color, strength)), i == chosen);
            }
        }
        pen.Fill(area, ink.Of(pen.Back, 0.92f), 3 * dpi);
        if (spot.Zone is Zone.Play or Zone.Reset or Zone.Stop)
            pen.Fill(SKRect.Create(area.Left + (spot.Zone == Zone.Reset ? 0 : spot.Zone == Zone.Play ? cell : 2 * cell), area.Top, cell, cell), ink.Of(pen.Text, 0.13f), 3 * dpi);
        Symbol(ink, timer, Zone.Reset, new(_center.X - cell, _center.Y), cell * 0.2f, 0.7f);
        Symbol(ink, timer, Zone.Stop, new(_center.X + cell, _center.Y), cell * 0.18f, 0.7f);
        if (middle != null) pen.Centered(middle, _center, cell * 0.6f, ink.Of(middleColor), true);
        else Symbol(ink, timer, Zone.Play, _center, cell * 0.28f, 1);
    }

    /// <summary>What a click does, not what is going on.</summary>
    static void Symbol(Ink ink, RoundTimer timer, Zone zone, SKPoint at, float size, float strength)
    {
        var pen = ink.Pen;
        var color = ink.Of(pen.Text, strength);
        switch (zone)
        {
            case Zone.Stop:
                pen.Fill(new SKRect(at.X - size, at.Y - size, at.X + size, at.Y + size), color, size * 0.25f);
                break;
            case Zone.Reset:
                pen.Arc(at, size, -72, -270, size * 0.36f, color);
                var tip = -50 * MathF.PI / 180;
                pen.Arrow(new(at.X + MathF.Cos(tip) * size, at.Y + MathF.Sin(tip) * size), 35, size * 0.8f, color);
                break;
            case Zone.Play when timer.IsRunning:
                pen.Fill(new SKRect(at.X - size * 0.8f, at.Y - size, at.X - size * 0.22f, at.Y + size), color, size * 0.12f);
                pen.Fill(new SKRect(at.X + size * 0.22f, at.Y - size, at.X + size * 0.8f, at.Y + size), color, size * 0.12f);
                break;
            case Zone.Play:
                // In the color of what it starts
                pen.Arrow(new(at.X, at.Y), 0, size * 1.25f, timer.IsOver && timer.Next == Phase.Break || !timer.IsOver && timer.Phase == Phase.Break ? ink.Of(pen.Break, strength) : color);
                break;
        }
    }
}
