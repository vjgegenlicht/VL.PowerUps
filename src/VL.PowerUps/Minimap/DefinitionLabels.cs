using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>
/// The names of definitions and groups on the map: the table of contents of a document. They keep a readable size, however large
/// the document is. Where there is no space for a whole name it gets shorter, and what is left of it still opens with a double-click.
/// </summary>
sealed class DefinitionLabels
{
    /// <param name="Area">What it takes on the map.</param>
    /// <param name="Right">Where the free space to its right ends.</param>
    readonly record struct Label(PatchShapes.Definition Definition, SKRect Area, float Right);

    readonly List<Label> _labels = new();
    readonly float _dpi, _chip;

    public DefinitionLabels(IEnumerable<PatchShapes.Definition> definitions, Func<SKRect, SKRect> toMap, float mapWidth, float dpi)
    {
        _dpi = dpi;
        _chip = 11 * dpi;
        float height = 12 * dpi, gap = 11 * dpi; // the gap has space for a warning or an error
        using var paint = NewPaint();

        var sorted = definitions.Select(d => (Definition: d, Bounds: toMap(d.Bounds))).OrderBy(d => d.Bounds.MidY).ThenBy(d => d.Bounds.Left).ToArray();
        for (var i = 0; i < sorted.Length; i++)
        {
            var (definition, bounds) = sorted[i];
            var middle = bounds.MidY;
            // Free space: up to the next one to the right, and half of the way to those above and below
            var right = mapWidth - 2 * dpi;
            var half = height / 2;
            for (var step = -1; step <= 1; step += 2)
                for (var k = i + step; k >= 0 && k < sorted.Length && Math.Abs(sorted[k].Bounds.MidY - middle) < height; k += step)
                {
                    var other = sorted[k].Bounds;
                    var distance = Math.Abs(other.MidY - middle);
                    if (other.Left > bounds.Left + _chip) right = Math.Min(right, other.Left - gap);
                    else if (other.Left > bounds.Left - _chip && distance > 0) half = Math.Min(half, distance / 2);
                }
            var name = IsSmall(half * 2 - dpi) ? "" : Shorten(paint, definition.Name, right - bounds.Left - _chip - 5 * dpi);
            var width = name.Length > 0 ? _chip + 5 * dpi + paint.MeasureText(name) : _chip;
            _labels.Add(new Label(definition, SKRect.Create(bounds.Left, middle - half + 0.5f * dpi, width, 2 * half - dpi), right));
        }
    }

    /// <summary>The definition or group at that point of the map.</summary>
    public PatchShapes.Definition? At(SKPoint point)
    {
        foreach (var label in _labels)
            if (label.Area.Contains(point)) return label.Definition;
        return null;
    }

    /// <summary>Those one can go into, row by row.</summary>
    public IEnumerable<(SKRect Area, PatchShapes.Definition Definition)> Places => _labels.Where(l => l.Definition.Canvas != null).Select(l => (l.Area, l.Definition));

    public void Draw(SKCanvas canvas)
    {
        if (_labels.Count == 0) return;
        using var pen = new Pen(_dpi);
        foreach (var label in _labels) Draw(canvas, pen, label, null, "");
    }

    /// <summary>Draws those that have a time again, with its color, and the time behind the name.</summary>
    public void Draw(SKCanvas canvas, Func<PatchShapes.Definition, (SKColor Color, string Time)?> heatOf)
    {
        if (_labels.Count == 0) return;
        using var pen = new Pen(_dpi);
        foreach (var label in _labels)
            if (heatOf(label.Definition) is { } heat) Draw(canvas, pen, label, heat.Color, heat.Time);
    }

    void Draw(SKCanvas canvas, Pen pen, Label label, SKColor? heat, string time)
    {
        var paint = pen.Paint;
        var text = EditorTheme.Text;
        var back = EditorTheme.Background;
        var definition = label.Definition;
        var area = label.Area;
        var isSmall = IsSmall(area.Height); // too low for letters

        // The time is worth more than the end of the name
        var space = label.Right - area.Left - _chip - 5 * _dpi;
        var timeWidth = time.Length > 0 && !isSmall ? paint.MeasureText(time) + 4 * _dpi : 0;
        if (timeWidth > space) timeWidth = 0;
        var name = isSmall ? "" : Shorten(paint, definition.Name, space - timeWidth);
        var nameWidth = name.Length > 0 ? paint.MeasureText(name) : 0;
        if (nameWidth + timeWidth > 0) area.Right = area.Left + _chip + 5 * _dpi + nameWidth + timeWidth;

        // Groups have a tab like a folder, types a filled letter, operations an outlined one
        var box = SKRect.Create(area.Left, area.Top, _chip, area.Height);
        var isFilled = heat != null || !definition.IsGroup && definition.Kind != "O";
        paint.IsStroke = false;
        paint.Color = back;
        canvas.DrawRect(area, paint);
        paint.Color = heat?.WithAlpha(70) ?? text.WithAlpha((byte)(definition.IsGroup ? 25 : 40));
        canvas.DrawRect(area, paint);
        if (isFilled)
        {
            paint.Color = heat ?? text.WithAlpha(190);
            canvas.DrawRect(box, paint);
        }
        paint.IsStroke = true;
        paint.StrokeWidth = _dpi;
        paint.Color = heat ?? text.WithAlpha(110);
        canvas.DrawRect(area, paint);
        paint.IsStroke = false;
        if (isSmall) return;

        var baseline = area.MidY + 3 * _dpi;
        if (definition.IsGroup)
        {
            using var folder = new SKPath();
            var (x, y) = (box.MidX - 3.5f * _dpi, area.MidY - 3 * _dpi);
            folder.AddPoly([new(x, y), new(x + 3 * _dpi, y), new(x + 4 * _dpi, y + _dpi), new(x + 7 * _dpi, y + _dpi), new(x + 7 * _dpi, y + 6 * _dpi), new(x, y + 6 * _dpi)]);
            paint.Color = heat != null ? back : text.WithAlpha(150);
            canvas.DrawPath(folder, paint);
        }
        else if (definition.Kind.Length > 0)
        {
            paint.Color = isFilled ? back : text;
            canvas.DrawText(definition.Kind, box.MidX - paint.MeasureText(definition.Kind) * 0.47f, baseline, pen.Bold, paint);
        }
        paint.Color = text;
        if (nameWidth > 0) canvas.DrawText(name, box.Right + 3 * _dpi, baseline, pen.Font, paint);
        if (timeWidth > 0) canvas.DrawText(time, area.Right - timeWidth + 2 * _dpi, baseline, pen.Font, paint);
    }

    bool IsSmall(float height) => height < 6 * _dpi;

    string Shorten(SKPaint paint, string name, float space)
    {
        if (paint.MeasureText(name) <= space) return name;
        space -= paint.MeasureText("\u2026");
        var length = space > 0 ? (int)paint.BreakText(name, space) : 0;
        return length < 2 ? "" : name[..length] + "\u2026";
    }

    SKPaint NewPaint() => new() { IsAntialias = true, TextSize = 9 * _dpi };

    sealed class Pen(float dpi) : IDisposable
    {
        public SKPaint Paint { get; } = new() { IsAntialias = true, TextSize = 9 * dpi };
        public SKFont Font { get; } = new(SKTypeface.Default, 9 * dpi);
        public SKFont Bold { get; } = new(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 8 * dpi);

        public void Dispose()
        {
            Paint.Dispose();
            Font.Dispose();
            Bold.Dispose();
        }
    }
}
