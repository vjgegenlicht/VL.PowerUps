using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.Cooldown;

/// <summary>What a watch face shows.</summary>
/// <param name="Time">What is left, or how long it is over.</param>
readonly record struct Moment(Phase Phase, int Index, TimeSpan Time, TimeSpan Total, bool IsRunning, bool IsOver)
{
    public static Moment Of(RoundTimer timer) => new(timer.Phase, timer.IndexOf(timer.Phase),
        timer.IsOver ? timer.Since : TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, timer.Left.TotalSeconds))), timer.Total, timer.IsRunning, timer.IsOver);

    /// <summary>How much is left, from 1 to 0.</summary>
    public float Fraction => IsOver ? 0 : (float)Math.Clamp(Time / Total, 0, 1);
    public string Clock => $"{(int)Time.TotalMinutes}:{Time.Seconds:00}";
    public string FourDigits => Time.TotalMinutes >= 100 ? "9959" : $"{(int)Time.TotalMinutes:00}{Time.Seconds:00}";
    /// <summary>Whole minutes, and seconds only in the last one.</summary>
    public string Minutes => IsOver ? "+" + (int)Time.TotalMinutes : Time.TotalSeconds < 60 ? $"0:{Time.Seconds:00}" : ((int)Math.Ceiling(Time.TotalMinutes)).ToString();
    /// <summary>In the first minute after the time is up it blinks.</summary>
    public bool IsBlinkedOff => IsOver && Time.TotalSeconds < 60 && Time.Milliseconds > 500;

    public SKColor Color(Pen pen) => (IsOver ? pen.Over : Phase == Phase.Break ? pen.Break : pen.Text).WithAlpha((byte)(IsRunning || IsOver ? 255 : 130));
}

/// <summary>Shows the time. Each one fills the window in any shape.</summary>
abstract class WatchFace
{
    /// <summary>It moves right now, so it needs each frame.</summary>
    public virtual bool IsMoving => false;
    public abstract void Draw(Pen pen, SKRect area, in Moment moment);

    public static WatchFace Create(string name) => name switch { "line" => new LineFace(), "dots" => new DotsFace(), "level" => new LevelFace(), "digits" => new DigitsFace(), _ => new CubeFace() };

    protected static float NumberSize(string text, float width, float height) => Math.Min(height * 0.5f, width * (text.Length > 3 ? 0.27f : 0.38f));
}

/// <summary>A line around the window that gets shorter. A circle in a square window.</summary>
sealed class LineFace : WatchFace
{
    public override void Draw(Pen pen, SKRect area, in Moment moment)
    {
        var stroke = Math.Clamp(Math.Min(area.Width, area.Height) * 0.045f, 2, 14);
        var line = SKRect.Inflate(area, -stroke * 1.6f, -stroke * 1.6f);
        var d = Math.Min(line.Width, line.Height);
        if (d <= 2) return;
        // Clockwise from the top
        using var path = new SKPath();
        path.MoveTo(line.MidX, line.Top);
        path.ArcTo(SKRect.Create(line.Right - d, line.Top, d, d), -90, 90, false);
        path.ArcTo(SKRect.Create(line.Right - d, line.Bottom - d, d, d), 0, 90, false);
        path.ArcTo(SKRect.Create(line.Left, line.Bottom - d, d, d), 90, 90, false);
        path.ArcTo(SKRect.Create(line.Left, line.Top, d, d), 180, 90, false);
        path.Close();
        var color = moment.Color(pen);
        pen.Path(path, color.WithAlpha(35), stroke);
        if (moment.IsOver && !moment.IsBlinkedOff) pen.Path(path, color, stroke);
        else if (moment.Fraction > 0)
        {
            using var measure = new SKPathMeasure(path);
            using var rest = new SKPath();
            measure.GetSegment(measure.Length * (1 - moment.Fraction), measure.Length, rest, true);
            pen.Path(rest, color, stroke);
        }
        pen.Centered(moment.Minutes, new(area.MidX, area.MidY), NumberSize(moment.Minutes, area.Width, area.Height), color);
    }
}

/// <summary>A dot for each minute.</summary>
sealed class DotsFace : WatchFace
{
    public override void Draw(Pen pen, SKRect area, in Moment moment)
    {
        var minutes = moment.IsOver ? Math.Clamp((int)moment.Time.TotalMinutes + 1, 1, 60) : (int)moment.Total.TotalMinutes;
        area.Inflate(-area.Width * 0.05f, -area.Height * 0.05f);
        var (columns, cell) = (1, 0f);
        for (var c = 1; c <= minutes; c++)
        {
            var size = Math.Min(area.Width / c, area.Height / ((minutes + c - 1) / c));
            if (size > cell + 0.01f) (columns, cell) = (c, size);
        }
        cell = Math.Min(cell, Math.Min(area.Width, area.Height) * 0.5f);
        var rows = (minutes + columns - 1) / columns;
        var (left, top) = (area.MidX - (columns - 1) * cell / 2, area.MidY - (rows - 1) * cell / 2);
        var rest = moment.IsOver ? minutes : (float)moment.Time.TotalMinutes;
        var color = moment.Color(pen);
        for (var i = 0; i < minutes; i++)
        {
            var at = new SKPoint(left + i % columns * cell, top + i / columns * cell);
            // The last ones go first. The one of this minute shrinks.
            var full = Math.Clamp(rest - i, 0, 1);
            pen.Dot(at, cell * 0.07f, color.WithAlpha(70));
            if (full > 0 && !(moment.IsBlinkedOff && i == minutes - 1)) pen.Dot(at, cell * (0.07f + 0.3f * full), color);
        }
    }
}

/// <summary>The window runs empty while you work, and a break fills it up again.</summary>
sealed class LevelFace : WatchFace
{
    public override void Draw(Pen pen, SKRect area, in Moment moment)
    {
        var fill = moment.Phase == Phase.Work ? moment.Fraction : 1 - moment.Fraction;
        var color = moment.Color(pen);
        var level = SKRect.Create(area.Left, area.Bottom - area.Height * fill, area.Width, area.Height * fill);
        var size = NumberSize(moment.Minutes, area.Width, area.Height);
        if (moment.IsOver && moment.Phase == Phase.Work) pen.Fill(area, color.WithAlpha((byte)(moment.IsBlinkedOff ? 20 : 60)));
        pen.Centered(moment.Minutes, new(area.MidX, area.MidY), size, color);
        if (fill <= 0) return;
        pen.Fill(level, color);
        pen.Canvas.Save();
        pen.Canvas.ClipRect(level);
        pen.Centered(moment.Minutes, new(area.MidX, area.MidY), size, pen.Back);
        pen.Canvas.Restore();
    }
}

/// <summary>Only the time, as large as it gets. In a narrow window the seconds are below the minutes.</summary>
sealed class DigitsFace : WatchFace
{
    public override void Draw(Pen pen, SKRect area, in Moment moment)
    {
        var (text, color) = (moment.FourDigits, moment.Color(pen));
        // Two digits are about twice as wide as half their height
        var isTall = area.Height > area.Width * 1.05f;
        var height = isTall ? Math.Min(area.Width / 2.5f, area.Height / 5.4f) : Math.Min(area.Width / 5.6f, area.Height / 2.8f);
        var line = Math.Max(1.5f, height * 0.06f);
        var bottom = isTall ? area.MidY + height * 2.45f : area.MidY + height * 1.3f;
        if (!moment.IsBlinkedOff)
        {
            pen.Digits(text[..2], height, isTall ? new(area.MidX, area.MidY - height * 1.25f) : new(area.MidX - height * 1.4f, area.MidY), color);
            pen.Digits(text[2..], height, isTall ? new(area.MidX, area.MidY + height * 1.1f) : new(area.MidX + height * 1.4f, area.MidY), color);
            if (!isTall)
                foreach (var y in (ReadOnlySpan<float>)[-0.42f, 0.42f]) pen.Fill(SKRect.Create(area.MidX - height * 0.1f, area.MidY + (y - 0.1f) * height, height * 0.2f, height * 0.2f), color);
        }
        var length = (isTall ? 1.9f : 4.4f) * height;
        pen.Fill(SKRect.Create(area.MidX - length / 2, bottom, length, line), color.WithAlpha(40), line / 2);
        pen.Fill(SKRect.Create(area.MidX - length / 2, bottom, length * moment.Fraction, line), color, line / 2);
    }
}
