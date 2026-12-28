using SkiaSharp;

namespace VL.PowerUps.Core;

/// <summary>Draws texts and buttons in the colors of the editor.</summary>
public sealed class Painter(SKCanvas canvas) : IDisposable
{
    static readonly SKTypeface s_bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);

    readonly SKPaint _paint = new() { IsAntialias = true };
    public SKColor Color { get; } = EditorTheme.Text;
    public SKColor Back { get; } = EditorTheme.Background;

    public float Measure(string text, float size, bool isBold = false)
    {
        _paint.Typeface = isBold ? s_bold : SKTypeface.Default;
        _paint.TextSize = size;
        return _paint.MeasureText(text);
    }

    /// <summary>Draws a text and shortens it if there isn't enough space. Returns its width.</summary>
    /// <param name="fromStart">Shorten it at the start, because its end matters more.</param>
    public float Text(string text, float x, float baseline, float available, float size = 11, bool isBold = false, byte alpha = 255, SKColor? color = null, bool fromStart = false)
    {
        var width = Measure(text, size, isBold);
        if (width > available)
        {
            var space = available - _paint.MeasureText("\u2026");
            if (space <= 0) return 0;
            if (fromStart)
            {
                var from = 0;
                while (from < text.Length && _paint.MeasureText(text[from..]) > space) from++;
                text = "\u2026" + text[from..];
            }
            else text = text[..(int)_paint.BreakText(text, space)] + "\u2026";
            width = _paint.MeasureText(text);
        }
        _paint.IsStroke = false;
        _paint.Color = (color ?? Color).WithAlpha(alpha);
        canvas.DrawText(text, x, baseline, _paint);
        return width;
    }

    public void Fill(SKRect area, SKColor color, float radius = 0)
    {
        _paint.IsStroke = false;
        _paint.Color = color;
        canvas.DrawRoundRect(area, radius, radius, _paint);
    }

    public void Fill(SKPath path, SKColor color)
    {
        _paint.IsStroke = false;
        _paint.Color = color;
        canvas.DrawPath(path, _paint);
    }

    public static SKColor Mix(SKColor a, SKColor b, float t) =>
        new((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

    public void Frame(SKRect area, SKColor color, float radius = 0, float width = 1)
    {
        _paint.IsStroke = true;
        _paint.StrokeWidth = width;
        _paint.Color = color;
        canvas.DrawRoundRect(area, radius, radius, _paint);
    }

    public void Dot(float x, float y, float radius, SKColor color)
    {
        _paint.IsStroke = false;
        _paint.Color = color;
        canvas.DrawCircle(x, y, radius, _paint);
    }

    public void Button(SKRect area, string label, bool isHovered, bool isOn = false, bool isEnabled = true)
    {
        var isFilled = isEnabled && (isHovered || isOn);
        Fill(area, isFilled ? Color : Back, 4);
        Frame(area, Color.WithAlpha((byte)(isFilled ? 255 : isEnabled ? 100 : 40)), 4);
        var width = Math.Min(area.Width - 8, Measure(label, 11, true));
        Text(label, area.MidX - width / 2, area.MidY + 4, area.Width - 8, 11, true, (byte)(isEnabled ? 255 : 90), isFilled ? Back : Color);
    }

    public void Dispose() => _paint.Dispose();
}
