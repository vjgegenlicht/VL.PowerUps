using SkiaSharp;

namespace VL.PowerUps.Core;

/// <summary>Simple drawing in the colors of the editor, in device independent pixels, and which areas of it can be pointed at.</summary>
sealed class Sheet<TTarget> : IDisposable where TTarget : struct
{
    static readonly SKTypeface s_bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);

    readonly List<(SKRect Area, TTarget Target)> _targets = new();
    readonly SKPaint _paint = new() { IsAntialias = true };
    SKRect _clip;
    float _dpi = 1;

    public SKFont Font { get; } = new(SKTypeface.Default, 11);
    public SKFont Bold { get; } = new(s_bold, 12);
    public SKFont Large { get; } = new(s_bold, 20);
    public SKCanvas Canvas { get; private set; } = null!;
    public SKColor Ink { get; private set; }

    public void Begin(SKCanvas canvas, float dpi, SKRect area)
    {
        (Canvas, _dpi, _clip, Ink) = (canvas, dpi, area, EditorTheme.Text);
        _targets.Clear();
        canvas.Clear(EditorTheme.Background);
        canvas.Scale(dpi);
    }

    /// <param name="point">In the pixels of the window.</param>
    public TTarget TargetAt(Point point)
    {
        for (var i = _targets.Count - 1; i >= 0; i--) // the smaller ones came later
            if (_targets[i].Area.Contains(point.X / _dpi, point.Y / _dpi)) return _targets[i].Target;
        return default;
    }

    /// <summary>In the pixels of the window.</summary>
    public IEnumerable<(SKRect Area, TTarget Target)> Targets => _targets.Select(t => (Scaled(t.Area), t.Target));
    public SKRect Scaled(SKRect area) => new(area.Left * _dpi, area.Top * _dpi, area.Right * _dpi, area.Bottom * _dpi);

    public void AddTarget(SKRect area, TTarget target)
    {
        area.Intersect(_clip);
        if (area.Width > 0 && area.Height > 0) _targets.Add((area, target));
    }

    /// <summary>Draws something that may be higher than its place. It gets where to start and returns where it ended.</summary>
    /// <returns>True if it was scrolled too far and has to be drawn again.</returns>
    public bool Scroll(SKRect area, ref float scroll, Func<float, float> draw)
    {
        var clip = _clip;
        _clip = area;
        Canvas.Save();
        Canvas.ClipRect(area);
        var end = draw(area.Top - scroll) + scroll;
        var limit = Math.Max(0, end - area.Bottom);
        Fit.Bar(Canvas, _paint, area, scroll, end - area.Top);
        Canvas.Restore();
        _clip = clip;
        if (scroll >= 0 && scroll <= limit) return false;
        scroll = Math.Clamp(scroll, 0, limit);
        return true;
    }

    public void Fill(SKRect area, SKColor color, float radius = 0)
    {
        _paint.IsStroke = false;
        _paint.Color = color;
        Canvas.DrawRoundRect(area, radius, radius, _paint);
    }

    public void Fill(SKPath path, SKColor color)
    {
        _paint.IsStroke = false;
        _paint.Color = color;
        Canvas.DrawPath(path, _paint);
    }

    public void Outline(SKPath path, SKColor color, float width)
    {
        _paint.IsStroke = true;
        _paint.StrokeWidth = width;
        _paint.Color = color;
        Canvas.DrawPath(path, _paint);
    }

    public void Outline(SKRect area, SKColor color, float radius)
    {
        _paint.IsStroke = true;
        _paint.StrokeWidth = 1;
        _paint.Color = color;
        Canvas.DrawRoundRect(area, radius, radius, _paint);
    }

    /// <summary>A picture of 8 x 8 pixels, with sharp edges.</summary>
    public void Pixels(ulong picture, float left, float top, float size, SKColor color)
    {
        _paint.IsStroke = false;
        _paint.IsAntialias = false;
        _paint.Color = color;
        for (var i = 0; i < 64; i++)
            if ((picture >> (63 - i) & 1) != 0) Canvas.DrawRect(left + i % 8 * size, top + i / 8 * size, size, size, _paint);
        _paint.IsAntialias = true;
    }

    public void Text(string value, float x, float y, SKFont font, byte alpha = 255, float available = float.MaxValue)
    {
        if (Measure(value, font) > available) value = value[..(int)_paint.BreakText(value, Math.Max(0, available - _paint.MeasureText("\u2026")))] + "\u2026";
        Draw(value, x, y, font, Ink.WithAlpha(alpha));
    }

    public void TextRight(string value, float right, float y, SKFont font, byte alpha = 255, float available = float.MaxValue) =>
        Text(value, right - Math.Min(available, Measure(value, font)), y, font, alpha, available + 0.5f);
    public void TextCentered(string value, float x, float y, SKFont font, byte alpha = 255) => Text(value, x - Measure(value, font) / 2, y, font, alpha);

    public void Draw(string value, float x, float y, SKFont font, SKColor color)
    {
        Measure("", font);
        _paint.IsStroke = false;
        _paint.Color = color;
        Canvas.DrawText(value, x, y, font, _paint);
    }

    public float Measure(string value, SKFont font)
    {
        _paint.Typeface = font.Typeface;
        _paint.TextSize = font.Size;
        return _paint.MeasureText(value);
    }

    public void Dispose()
    {
        _paint.Dispose();
        Font.Dispose();
        Bold.Dispose();
        Large.Dispose();
    }
}
