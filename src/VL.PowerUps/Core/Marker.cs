using SkiaSharp;

namespace VL.PowerUps.Core;

/// <summary>A small sign with a name, next to the place it belongs to.</summary>
public static class Marker
{
    static readonly SKTypeface s_bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);

    /// <param name="place">It points here, from above if there is space.</param>
    /// <param name="area">It stays inside.</param>
    public static void Draw(SKCanvas canvas, SKPaint paint, SKPoint place, string name, string detail, SKRect area, float dpi)
    {
        using var bold = new SKFont(s_bold, 12.5f * dpi);
        using var font = new SKFont(SKTypeface.Default, 11 * dpi);
        var space = area.Width - 16 * dpi;
        name = Fit(name, s_bold, bold.Size, out var nameWidth);
        detail = Fit(detail, SKTypeface.Default, font.Size, out var detailWidth);

        var width = Math.Max(nameWidth, detailWidth) + 12 * dpi;
        var height = (detail.Length > 0 ? 34 : 20) * dpi;
        var gap = 9 * dpi;
        var top = place.Y - gap - height;
        var isBelow = top < area.Top;
        if (isBelow) top = place.Y + gap;
        var box = SKRect.Create(Math.Clamp(place.X - width / 2, area.Left + 2 * dpi, Math.Max(area.Left + 2 * dpi, area.Right - width - 2 * dpi)), top, width, height);

        using var shape = new SKPath();
        shape.AddRoundRect(box, 4 * dpi, 4 * dpi);
        var x = Math.Clamp(place.X, box.Left + 9 * dpi, box.Right - 9 * dpi);
        var (edge, tip) = isBelow ? (box.Top + 0.5f, place.Y + 4 * dpi) : (box.Bottom - 0.5f, place.Y - 4 * dpi);
        using var arrow = new SKPath();
        arrow.AddPoly([new(x - 5 * dpi, edge), new(place.X, tip), new(x + 5 * dpi, edge)]);
        using var sign = shape.Op(arrow, SKPathOp.Union) ?? new SKPath(shape);

        paint.IsStroke = true;
        paint.StrokeWidth = 2 * dpi;
        paint.StrokeJoin = SKStrokeJoin.Round;
        paint.Color = EditorTheme.Background;
        canvas.DrawPath(sign, paint);
        paint.IsStroke = false;
        paint.Color = EditorTheme.Text;
        canvas.DrawPath(sign, paint);
        paint.Color = EditorTheme.Background;
        canvas.DrawText(name, box.Left + 6 * dpi, box.Top + 14.5f * dpi, bold, paint);
        if (detail.Length == 0) return;
        paint.Color = EditorTheme.Background.WithAlpha(210);
        canvas.DrawText(detail, box.Left + 6 * dpi, box.Top + 28 * dpi, font, paint);

        string Fit(string text, SKTypeface typeface, float size, out float textWidth)
        {
            text = text.ReplaceLineEndings(" ");
            using var measure = new SKPaint { Typeface = typeface, TextSize = size };
            textWidth = measure.MeasureText(text);
            if (textWidth <= space) return text;
            var length = (int)measure.BreakText(text, Math.Max(0, space - measure.MeasureText("\u2026")));
            text = text[..length] + "\u2026";
            textWidth = measure.MeasureText(text);
            return text;
        }
    }
}
