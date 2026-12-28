using System.Diagnostics;
using SkiaSharp;

namespace VL.PowerUps.Cooldown;

/// <summary>
/// A cube with minutes on its sides. For another time it jumps and turns until that number is on top. The display turns with it,
/// notices that it lies on its side, and puts itself upright.
/// </summary>
sealed class CubeFace : WatchFace
{
    const double QuarterSeconds = 0.4, WaitSeconds = 0.12, UprightSeconds = 0.4;
    // Where the back of the cube lies, seen from the front, in halves of its width
    static readonly SKPoint s_depth = new(0.62f, -0.46f);
    static readonly SKColor s_dark = new(0x1C, 0x1C, 0x1C);

    (Phase Phase, int Index)? _shown;
    int _quarters; // to turn, the sign is the direction
    long _started;

    double Elapsed => Stopwatch.GetElapsedTime(_started).TotalSeconds;
    double TurnSeconds => QuarterSeconds * (0.5 + 0.5 * Math.Abs(_quarters)); // two quarters take only half as long again
    public override bool IsMoving => _started != 0 && Elapsed < TurnSeconds + WaitSeconds + UprightSeconds + 0.1;

    public override void Draw(Pen pen, SKRect area, in Moment moment)
    {
        if (_shown is { } shown && (shown.Phase, shown.Index) != (moment.Phase, moment.Index))
        {
            _quarters = shown.Phase != moment.Phase ? moment.Phase == Phase.Break ? 2 : -2 : Math.Clamp(moment.Index - shown.Index, -2, 2);
            _started = Stopwatch.GetTimestamp();
        }
        _shown = (moment.Phase, moment.Index);

        var (turn, upright, jump) = (1f, 1f, 0f);
        if (IsMoving)
        {
            var t = Math.Clamp(Elapsed / TurnSeconds, 0, 1);
            turn = (float)(t * t * (3 - 2 * t));
            jump = (float)Math.Sin(t * Math.PI) * 0.42f;
            // It lands and gets a bit flat for a moment
            var landed = Elapsed - TurnSeconds;
            if (landed > 0) jump = -0.05f * (float)(Math.Exp(-landed * 14) * Math.Cos(landed * 38));
            var u = Math.Clamp((landed - WaitSeconds) / UprightSeconds, 0, 1) - 1;
            upright = (float)(1 + 2.2 * u * u * u + 1.2 * u * u); // a bit too far and back
        }

        // Room for the jump only if there is some anyway
        var half = Math.Min(area.Width / (2 + s_depth.X), area.Height / (2 - s_depth.Y)) * 0.84f;
        if (half < 8) return;
        var canvas = pen.Canvas;
        canvas.Save();
        var shake = moment.IsOver && moment.Time.TotalSeconds < 3 ? MathF.Sin((float)moment.Time.TotalSeconds * 55) * 0.05f : 0;
        canvas.Translate(area.MidX - half * (s_depth.X / 2 - shake), area.MidY - half * s_depth.Y / 2);
        canvas.Scale(half);
        // Its shadow stays on the ground
        if (jump > 0.01f) pen.Fill(new SKRect(-0.9f + jump * 0.5f, 1.02f, 0.9f - jump * 0.5f, 1.07f), pen.Text.WithAlpha((byte)(70 * (1 - jump))), 0.03f);
        canvas.Translate(0, jump > 0 ? -jump * 0.6f : 0);
        if (jump < 0) canvas.Scale(1 - jump, 1 + jump, 0, 1);
        if (jump > 0) canvas.Scale(1 - jump * 0.3f);

        var isLightTheme = pen.Text.Red + pen.Text.Green + pen.Text.Blue < 384;
        var light = isLightTheme ? SKColors.White : pen.Text;
        // A cube for work and one for breaks, a bit greener
        if (moment.Phase == Phase.Break) light = Core.Painter.Mix(light, pen.Break, 0.35f);
        var steps = RoundTimer.StepsOf(moment.Phase);
        var angle = -(1 - turn) * _quarters; // in quarters, 0 when it lies still
        // Turning by a quarter brings the next number to the top. Sides are visible if they look to where the back is.
        for (var i = -3; i <= 3; i++)
        {
            var direction = (i - angle) * MathF.PI / 2 - MathF.PI / 2;
            if (Math.Abs(i - angle) > 1.99f) continue;
            var (ny, nx) = MathF.SinCos(direction);
            if (nx * s_depth.X + ny * s_depth.Y <= 0.02f) continue;
            var (tx, ty) = (-ny, nx);
            // From the front edge to the back edge
            var matrix = new SKMatrix(tx, -s_depth.X / 2, nx + s_depth.X / 2, ty, -s_depth.Y / 2, ny + s_depth.Y / 2, 0, 0, 1);
            canvas.Save();
            canvas.Concat(ref matrix);
            pen.Fill(new SKRect(-1, -1, 1, 1), Shade(light, 0.80f - 0.14f * ny), 0.1f);
            pen.Digits(steps[((moment.Index + i) % steps.Length + steps.Length) % steps.Length].ToString("00"), 0.36f, default, s_dark);
            canvas.Restore();
        }
        canvas.Save();
        canvas.RotateDegrees(-angle * 90);
        pen.Fill(new SKRect(-1, -1, 1, 1), light, 0.2f);
        if (isLightTheme)
        {
            using var edge = new SKPath();
            edge.AddRoundRect(new SKRect(-0.99f, -0.99f, 0.99f, 0.99f), 0.2f, 0.2f);
            pen.Path(edge, Shade(light, 0.75f), 0.02f);
        }
        pen.Fill(new SKRect(-0.86f, -0.86f, 0.86f, 0.86f), Shade(light, 0.8f), 0.26f);
        pen.Fill(new SKRect(-0.82f, -0.82f, 0.82f, 0.82f), s_dark, 0.24f);
        canvas.Restore();

        if (!moment.IsBlinkedOff)
        {
            // It was upright before, so now it lies on its side as far as the cube turned
            canvas.RotateDegrees(-_quarters * 90 * (turn - upright) * (IsMoving ? 1 : 0));
            canvas.Scale(1 - 0.22f * MathF.Sin(Math.Clamp(upright, 0, 1) * MathF.PI));
            var color = moment.IsOver ? pen.Over : (moment.Phase == Phase.Break ? new SKColor(0x7C, 0xE8, 0xA4) : SKColors.White).WithAlpha((byte)(moment.IsRunning ? 255 : 120));
            var text = moment.FourDigits;
            pen.Digits(text[..2], 0.27f, new(-0.38f, 0), color);
            pen.Digits(text[2..], 0.27f, new(0.38f, 0), color);
            pen.Fill(SKRect.Create(-0.03f, -0.14f, 0.06f, 0.06f), color);
            pen.Fill(SKRect.Create(-0.03f, 0.08f, 0.06f, 0.06f), color);
        }
        canvas.Restore();

        static SKColor Shade(SKColor c, float by) => new((byte)(c.Red * by), (byte)(c.Green * by), (byte)(c.Blue * by));
    }
}
