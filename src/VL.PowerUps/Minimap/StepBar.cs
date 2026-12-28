using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>The row above the round buttons that steps through what is highlighted, for those who prefer the mouse.</summary>
sealed class StepBar
{
    const float Size = 18, Gap = 3, Margin = 7;

    /// <summary>In device independent pixels.</summary>
    public const float Height = Size + 4;

    // First, up, down, last: in a box of 18 x 18
    static readonly SKPath[] s_icons = new[] { "M5 5 L13 5 M9 14 L9 8 M6 10.5 L9 7.5 L12 10.5", "M5.5 11 L9 7 L12.5 11", "M5.5 7 L9 11 L12.5 7", "M5 13 L13 13 M9 4 L9 10 M6 7.5 L9 10.5 L12 7.5" }
        .Select(SKPath.ParseSvgPathData).ToArray();

    int _hovered = -1;

    static SKRect BoxOf(int index, SKSize size, float dpi) =>
        SKRect.Create((Margin + index * (Size + Gap)) * dpi, size.Height - (RoundButtons.Height + Size) * dpi, Size * dpi, Size * dpi);

    public Step? HitTest(SKPoint point, SKSize size, float dpi)
    {
        for (var i = 0; i < s_icons.Length; i++)
            if (BoxOf(i, size, dpi).Contains(point)) return (Step)i;
        return null;
    }

    /// <summary>Returns true if the look changed.</summary>
    public bool Hover(SKPoint? point, SKSize size, float dpi)
    {
        var hovered = point is { } p && HitTest(p, size, dpi) is { } step ? (int)step : -1;
        if (hovered == _hovered) return false;
        _hovered = hovered;
        return true;
    }

    /// <summary>What the button below the mouse does.</summary>
    public string? TooltipFor(bool isHeat) => (Step)_hovered switch
    {
        Step.First => $"{(isHeat ? "Hottest" : "First")} ({MinimapShortcuts.First})",
        Step.Up => $"{(isHeat ? "Hotter" : "Previous")} ({MinimapShortcuts.Up})",
        Step.Down => $"{(isHeat ? "Cooler" : "Next")} ({MinimapShortcuts.Down})",
        Step.Last => $"{(isHeat ? "Coldest" : "Last")} ({MinimapShortcuts.Last})",
        _ => null,
    };

    public void Render(SKCanvas canvas, SKPaint paint, string text, bool isEnabled, SKSize size, float dpi)
    {
        for (var i = 0; i < s_icons.Length; i++)
        {
            var box = BoxOf(i, size, dpi);
            var isHovered = i == _hovered && isEnabled;
            paint.IsStroke = false;
            paint.Color = EditorTheme.Background.WithAlpha((byte)(isHovered ? 255 : 215));
            canvas.DrawRoundRect(box, 4 * dpi, 4 * dpi, paint);
            paint.IsStroke = true;
            paint.StrokeWidth = (isHovered ? 1.5f : 1) * dpi;
            paint.Color = EditorTheme.Text.WithAlpha((byte)(isHovered ? 255 : isEnabled ? 110 : 50));
            canvas.DrawRoundRect(box, 4 * dpi, 4 * dpi, paint);
            canvas.Save();
            canvas.Translate(box.Left, box.Top);
            canvas.Scale(dpi);
            paint.StrokeWidth = 1.6f;
            paint.StrokeJoin = SKStrokeJoin.Round;
            paint.Color = EditorTheme.Text.WithAlpha((byte)(isEnabled ? 255 : 90));
            canvas.DrawPath(s_icons[i], paint);
            canvas.Restore();
        }
        var last = BoxOf(s_icons.Length - 1, size, dpi);
        using var font = new SKFont(SKTypeface.Default, 11 * dpi);
        paint.IsStroke = false;
        paint.TextSize = font.Size;
        text = Fit.First(paint.MeasureText, size.Width - last.Right - 12 * dpi, text, text.Split(' ')[0], "");
        if (text.Length == 0) return;
        paint.Color = EditorTheme.Background.WithAlpha(215);
        canvas.DrawRoundRect(SKRect.Create(last.Right + 4 * dpi, last.Top, paint.MeasureText(text) + 8 * dpi, last.Height), 4 * dpi, 4 * dpi, paint);
        paint.Color = EditorTheme.Text;
        canvas.DrawText(text, last.Right + 8 * dpi, last.MidY + 4 * dpi, font, paint);
    }
}
