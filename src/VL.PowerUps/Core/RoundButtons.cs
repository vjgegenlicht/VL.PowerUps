using SkiaSharp;

namespace VL.PowerUps.Core;

/// <summary>
/// A row of round icon buttons in the bottom right corner of the given area, of which one is active. Like the layer buttons of online maps.
/// </summary>
public sealed class RoundButtons
{
    /// <param name="Icon">Drawn in a box of 24 x 24, as SVG path data.</param>
    public readonly record struct Button(string Tooltip, string Icon);

    const float Diameter = 24, Gap = 5, Margin = 7;

    /// <summary>The height of the row including its margins, in device independent pixels.</summary>
    public const float Height = Diameter + 2 * Margin;

    /// <summary>The width of the row including its margins, in device independent pixels.</summary>
    public float Width => _buttons.Length * (Diameter + Gap) - Gap + 2 * Margin;

    readonly Button[] _buttons;
    readonly SKPath[] _icons;

    public int Active { get; set; }
    /// <summary>A button that is on or off by itself, whichever is active. Or -1.</summary>
    public int Switch { get; init; } = -1;
    public bool IsSwitchedOn { get; set; }
    /// <summary>A button that does nothing right now, or -1.</summary>
    public int Disabled { get; set; } = -1;
    /// <summary>The button below the mouse, or -1.</summary>
    public int Hovered { get; private set; } = -1;
    public string? Tooltip => Hovered < 0 ? null : _buttons[Hovered].Tooltip;

    public RoundButtons(params Button[] buttons)
    {
        _buttons = buttons;
        _icons = buttons.Select(b => SKPath.ParseSvgPathData(b.Icon)).ToArray();
    }

    /// <summary>In a window that is too narrow for the row, the buttons get smaller.</summary>
    float Shrink(SKSize size, float dpi) => Math.Min(1, size.Width / (Width * dpi));

    SKPoint CenterOf(int index, SKSize size, float dpi) => new(
        size.Width - (Margin + Diameter / 2 + (_buttons.Length - 1 - index) * (Diameter + Gap)) * dpi * Shrink(size, dpi),
        size.Height - (Margin + Diameter / 2) * dpi);

    public int HitTest(SKPoint point, SKSize size, float dpi)
    {
        for (var i = 0; i < _buttons.Length; i++)
            if (SKPoint.Distance(point, CenterOf(i, size, dpi)) <= (Diameter / 2 + 1) * dpi * Shrink(size, dpi)) return i;
        return -1;
    }

    /// <summary>Returns true if the look changed.</summary>
    public bool Hover(SKPoint? point, SKSize size, float dpi)
    {
        var hovered = point is { } p ? HitTest(p, size, dpi) : -1;
        if (hovered == Hovered) return false;
        Hovered = hovered;
        return true;
    }

    /// <param name="all">Otherwise only the active one, and not even that if it is the first: that one is the normal case.</param>
    public void Render(SKCanvas canvas, SKPaint paint, SKSize size, float dpi, bool all)
    {
        var shrink = Shrink(size, dpi);
        for (var i = 0; i < _buttons.Length; i++)
        {
            var isOn = i == Switch ? IsSwitchedOn : i == Active;
            var isHovered = i == Hovered && i != Disabled;
            if (!all && (!isOn || i == 0)) continue;
            var center = CenterOf(i, size, dpi);
            var (back, front) = isOn ? (EditorTheme.Text, EditorTheme.Background) : (EditorTheme.Background, EditorTheme.Text);
            paint.IsStroke = false;
            paint.Color = back.WithAlpha((byte)(isOn || isHovered ? 255 : 215));
            canvas.DrawCircle(center, Diameter / 2 * dpi * shrink, paint);
            paint.IsStroke = true;
            paint.StrokeWidth = (isHovered ? 1.5f : 1) * dpi;
            paint.Color = EditorTheme.Text.WithAlpha((byte)(isHovered ? 255 : i == Disabled ? 40 : 110));
            canvas.DrawCircle(center, Diameter / 2 * dpi * shrink, paint);

            canvas.Save();
            canvas.Translate(center.X, center.Y);
            canvas.Scale(dpi * shrink * 14 / 24);
            canvas.Translate(-12, -12);
            paint.StrokeWidth = 2;
            paint.StrokeJoin = SKStrokeJoin.Round;
            paint.Color = i == Disabled ? front.WithAlpha(60) : front;
            canvas.DrawPath(_icons[i], paint);
            canvas.Restore();
        }
    }
}
