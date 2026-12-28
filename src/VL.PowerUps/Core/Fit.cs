using SkiaSharp;

namespace VL.PowerUps.Core;

/// <summary>What windows need to look right in any size.</summary>
static class Fit
{
    /// <summary>The first of the texts that fits, from long to short. The last one if none does.</summary>
    public static string First(Func<string, float> measure, float space, params ReadOnlySpan<string> texts)
    {
        foreach (var text in texts)
            if (measure(text) <= space) return text;
        return texts[^1];
    }

    /// <summary>A button for the whole window: as wide as it gets, but not as a beam across a large one.</summary>
    public static SKRect Button(float top, float width, float height)
    {
        var length = Math.Min(width - 20, 260);
        return SKRect.Create((width - length) / 2, top, length, height);
    }

    /// <summary>A thin bar at the right edge that shows that there is more, and where one is. Nothing if everything fits.</summary>
    public static void Bar(SKCanvas canvas, SKPaint paint, SKRect area, float scroll, float content)
    {
        if (content <= area.Height + 0.5f || area.Height < 10) return;
        var length = Math.Min(area.Height, Math.Max(16, area.Height * area.Height / content));
        var at = Math.Clamp(scroll / (content - area.Height), 0, 1);
        paint.IsStroke = false;
        paint.Color = EditorTheme.Text.WithAlpha(90);
        canvas.DrawRoundRect(SKRect.Create(area.Right - 4, area.Top + at * (area.Height - length), 3, length), 1.5f, 1.5f, paint);
    }
}
