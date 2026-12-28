using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.Cooldown;

/// <summary>Draws the simple shapes that the watch faces and their controls are made of.</summary>
sealed class Pen : IDisposable
{
    static readonly SKTypeface s_bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), s_light = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal);
    static readonly string[] s_segments = ["abcdef", "bc", "abged", "abgcd", "fgbc", "afgcd", "afgedc", "abc", "abcdefg", "abcdfg"];

    readonly SKPaint _paint = new() { IsAntialias = true };
    readonly SKPath _path = new();

    public SKCanvas Canvas { get; set; } = null!;
    public SKColor Text { get; private set; }
    public SKColor Back { get; private set; }
    public SKColor Break => EditorTheme.Output;
    public SKColor Over => EditorTheme.Match;

    public void Begin(SKCanvas canvas) => (Canvas, Text, Back) = (canvas, EditorTheme.Text, EditorTheme.Background);

    void Set(SKColor color, float stroke = 0)
    {
        _paint.IsStroke = stroke > 0;
        _paint.StrokeWidth = stroke;
        _paint.Color = color;
    }

    public void Fill(SKRect area, SKColor color, float radius = 0)
    {
        Set(color);
        Canvas.DrawRoundRect(area, radius, radius, _paint);
    }

    public void Dot(SKPoint at, float radius, SKColor color)
    {
        Set(color);
        Canvas.DrawCircle(at, radius, _paint);
    }

    public void Circle(SKPoint at, float radius, float stroke, SKColor color)
    {
        Set(color, stroke);
        Canvas.DrawCircle(at, radius, _paint);
    }

    public void Line(float x, float y, float x2, float y2, float stroke, SKColor color)
    {
        Set(color, stroke);
        Canvas.DrawLine(x, y, x2, y2, _paint);
    }

    public void Path(SKPath path, SKColor color, float stroke = 0)
    {
        Set(color, stroke);
        _paint.StrokeCap = SKStrokeCap.Round;
        Canvas.DrawPath(path, _paint);
        _paint.StrokeCap = SKStrokeCap.Butt;
    }

    public void Arc(SKPoint at, float radius, float start, float sweep, float stroke, SKColor color)
    {
        _path.Reset();
        _path.AddArc(new SKRect(at.X - radius, at.Y - radius, at.X + radius, at.Y + radius), start, sweep);
        Set(color, stroke);
        Canvas.DrawPath(_path, _paint);
    }

    /// <summary>A piece of a thick ring.</summary>
    public void Band(SKPoint at, float inner, float outer, float start, float sweep, SKColor color) => Arc(at, (inner + outer) / 2, start, sweep, outer - inner, color);

    /// <summary>The upper (-1), middle (0) or lower (1) part of a disc.</summary>
    public void Slice(SKPoint at, float radius, int part, float cut, SKColor color)
    {
        Canvas.Save();
        Canvas.ClipRect(new SKRect(at.X - radius, part < 0 ? at.Y - radius : part > 0 ? at.Y + cut : at.Y - cut, at.X + radius, part < 0 ? at.Y - cut : part > 0 ? at.Y + radius : at.Y + cut));
        Dot(at, radius, color);
        Canvas.Restore();
    }

    /// <summary>A triangle around a point that shows to the right, turned by an angle.</summary>
    public void Arrow(SKPoint at, float angle, float size, SKColor color)
    {
        Canvas.Save();
        Canvas.Translate(at);
        Canvas.RotateDegrees(angle);
        _path.Reset();
        _path.AddPoly([new(-size * 0.5f, -size * 0.85f), new(size * 0.95f, 0), new(-size * 0.5f, size * 0.85f)]);
        Set(color);
        Canvas.DrawPath(_path, _paint);
        Canvas.Restore();
    }

    public float Measure(string text, float size, bool isBold = false)
    {
        _paint.Typeface = isBold ? s_bold : s_light;
        _paint.TextSize = size;
        return _paint.MeasureText(text);
    }

    public void Words(string text, float x, float baseline, float size, SKColor color, bool isBold = false)
    {
        Measure(text, size, isBold);
        Set(color);
        Canvas.DrawText(text, x, baseline, _paint);
    }

    /// <summary>A number in the middle of a point.</summary>
    public void Centered(string text, SKPoint at, float size, SKColor color, bool isBold = false) =>
        Words(text, at.X - Measure(text, size, isBold) / 2, at.Y + size * 0.355f, size, color, isBold);

    /// <summary>Digits like on an old alarm clock, with seven segments each.</summary>
    public void Digits(string digits, float height, SKPoint center, SKColor color)
    {
        var width = height * 0.8f;
        Set(color);
        _path.Reset();
        for (var i = 0; i < digits.Length; i++)
        {
            var x = center.X + (i - (digits.Length - 1) / 2f) * width * 1.5f;
            foreach (var segment in s_segments[digits[i] - '0'])
            {
                var (ax, ay, bx, by) = segment switch
                {
                    'a' => (-1, -2, 1, -2), 'b' => (1, -2, 1, 0), 'c' => (1, 0, 1, 2), 'd' => (-1, 2, 1, 2), 'e' => (-1, 0, -1, 2), 'f' => (-1, -2, -1, 0), _ => (-1, 0, 1, 0),
                };
                Segment(new(x + ax * width / 2, center.Y + ay * height / 2), new(x + bx * width / 2, center.Y + by * height / 2));
            }
        }
        Canvas.DrawPath(_path, _paint);

        void Segment(SKPoint a, SKPoint b)
        {
            var (thick, gap) = (height * 0.12f, height * 0.05f);
            var length = SKPoint.Distance(a, b);
            var (dx, dy) = ((b.X - a.X) / length, (b.Y - a.Y) / length);
            _path.AddPoly([P(gap, 0), P(gap + thick, thick), P(length - gap - thick, thick), P(length - gap, 0), P(length - gap - thick, -thick), P(gap + thick, -thick)]);

            SKPoint P(float along, float aside) => new(a.X + dx * along - dy * aside, a.Y + dy * along + dx * aside);
        }
    }

    public void Dispose()
    {
        _paint.Dispose();
        _path.Dispose();
    }
}
