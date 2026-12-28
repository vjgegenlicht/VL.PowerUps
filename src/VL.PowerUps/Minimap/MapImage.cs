using System.Runtime.InteropServices;
using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>
/// The patch drawn once, as wide as the window and as high as needed. Panning and zooming only copy this image to the screen,
/// so their cost doesn't depend on how large the patch is.
/// </summary>
sealed class MapImage : IDisposable
{
    public PatchShapes Shapes { get; }
    public SKImage Image { get; }
    public SKSize ViewSize { get; }
    public SKSizeI WindowSize { get; }
    public DefinitionLabels Labels { get; }
    /// <summary>If the dots are on the image.</summary>
    public bool HasGrid { get; }
    readonly float _scale;
    /// <summary>How large the marks in a preview are, compared to the Minimap.</summary>
    public const float PreviewMarks = 0.45f;
    /// <summary>A preview covers at least this much of a patch. So a small patch looks small.</summary>
    public static readonly SKSize PreviewView = new(640, 360);

    readonly SKPoint _offset;

    /// <param name="viewSize">The size of the patch editor. The map covers about that much or more, so that small patches
    /// aren't blown up and the view fits into the map.</param>
    /// <param name="isPreview">A small picture to recognize a patch by its shape, drawn the same way for all patches. See <see cref="DrawPreview"/>.</param>
    public MapImage(PatchShapes shapes, SKSizeI size, SKSize viewSize, float dpi, bool isPreview = false, bool hasGrid = false)
    {
        Shapes = shapes;
        ViewSize = viewSize;
        WindowSize = size;
        HasGrid = hasGrid;
        var margin = 10 * dpi;
        var bounds = shapes.Bounds;
        // Names need more space than nodes. Where there are mostly definitions, a few of them may fill the map.
        var atLeast = shapes.Definitions.Count > shapes.Nodes.Count ? 0.5f : 1;
        (bounds.Left, bounds.Right) = AtLeast(bounds.Left, bounds.Right, atLeast * viewSize.Width);
        (bounds.Top, bounds.Bottom) = AtLeast(bounds.Top, bounds.Bottom, atLeast * viewSize.Height);
        _scale = Math.Min(
            Math.Max(1, size.Width - 2 * margin) / Math.Max(1, bounds.Width),
            Math.Max(1, size.Height - 2 * margin) / Math.Max(1, bounds.Height));
        // In a tall window the map lies at the top. What it leaves free below belongs to the buttons.
        size.Height = Math.Clamp((int)MathF.Ceiling(bounds.Height * _scale + 2 * margin), 1, size.Height);
        _offset = new SKPoint(size.Width / 2f - bounds.MidX * _scale, size.Height / 2f - bounds.MidY * _scale);

        using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height));
        Labels = new DefinitionLabels(shapes.Definitions, ToMap, size.Width, dpi);
        if (isPreview) DrawPreview(surface.Canvas, dpi / PreviewMarks);
        else Draw(surface.Canvas, dpi);
        Image = surface.Snapshot();

        // A new patch starts at the origin, so prefer the view you get there
        static (float, float) AtLeast(float from, float to, float length)
        {
            if (to - from >= length) return (from, to);
            if (from >= 0 && to <= length) return (0, length);
            var center = (from + to) / 2;
            return (center - length / 2, center + length / 2);
        }
    }

    public SKRect ToMap(SKRect r) => new(r.Left * _scale + _offset.X, r.Top * _scale + _offset.Y, r.Right * _scale + _offset.X, r.Bottom * _scale + _offset.Y);
    public SKPoint ToMap(SKPoint p) => new(p.X * _scale + _offset.X, p.Y * _scale + _offset.Y);
    public SKPoint ToPatch(SKPoint p) => new((p.X - _offset.X) / _scale, (p.Y - _offset.Y) / _scale);

    void Draw(SKCanvas canvas, float dpi)
    {
        var text = EditorTheme.Text;
        canvas.Clear(EditorTheme.Background);
        using var paint = new SKPaint { IsAntialias = true };
        if (HasGrid) DrawGrid(canvas, paint, dpi);

        foreach (var frame in Shapes.Frames)
        {
            paint.Color = frame.Color.WithAlpha(Math.Max(frame.Color.Alpha, (byte)120));
            canvas.DrawRect(ToMap(frame.Bounds), paint);
        }
        Fill(Shapes.Regions, text.WithAlpha(22));
        paint.IsStroke = true;
        paint.StrokeWidth = dpi;
        Fill(Shapes.Regions, text.WithAlpha(60));

        using (var links = new SKPath())
        {
            for (var i = 0; i < Shapes.Links.Count; i += 2)
            {
                links.MoveTo(ToMap(Shapes.Links[i]));
                links.LineTo(ToMap(Shapes.Links[i + 1]));
            }
            paint.Color = text.WithAlpha(70);
            canvas.DrawPath(links, paint);
        }
        paint.IsStroke = false;

        Fill(Shapes.Comments, text.WithAlpha(40));
        Fill(Shapes.Nodes, text.WithAlpha(190));
        // The same symbols as in the patch editor: regions have diamonds and trapezoids on their borders, pads are circles,
        // IO boxes are circles with a box next to them and the pins of the patch are squares. Only the colors are ours:
        // up close the links tell what is an input and what an output, on the map they are too thin for that.
        using (var path = new SKPath())
        {
            var r = Math.Max(PatchShapes.PadRadius * _scale, 1.6f * dpi);
            foreach (var (place, kind, isTop) in Shapes.BorderPoints)
            {
                var (x, y) = (ToMap(place).X, ToMap(place).Y);
                var (top, bottom) = isTop ? (r, r / 2) : (r / 2, r);
                if (kind == ControlPointKind.Accumulator) path.AddPoly([new(x, y - r), new(x + r, y), new(x, y + r), new(x - r, y)]);
                else if (kind == ControlPointKind.Splicer) path.AddPoly([new(x - top, y - r), new(x + top, y - r), new(x + bottom, y + r), new(x - bottom, y + r)]);
                else path.AddRect(SKRect.Create(x - r * 0.66f, y - r * 0.66f, r * 1.32f, r * 1.32f));
            }
            var radius = Math.Max(PatchShapes.PadRadius * _scale, 2 * dpi);
            foreach (var pad in Shapes.Pads) path.AddCircle(ToMap(pad).X, ToMap(pad).Y, radius);
            paint.Color = EditorTheme.Pad;
            canvas.DrawPath(path, paint);
        }
        DrawBoxes(Shapes.IOBoxes, EditorTheme.Pad);
        DrawBoxes(Shapes.InputBoxes, EditorTheme.Input);
        DrawBoxes(Shapes.OutputBoxes, EditorTheme.Output);
        DrawPins(Shapes.Inputs, EditorTheme.Input);
        DrawPins(Shapes.Outputs, EditorTheme.Output);
        DrawTitles();
        Labels.Draw(canvas);

        // Frame titles are the landmarks of the map. Only those that fit.
        void DrawTitles()
        {
            using var font = new SKFont(SKTypeface.Default, 9 * dpi);
            paint.TextSize = font.Size;
            paint.Color = text.WithAlpha(200);
            foreach (var frame in Shapes.Frames)
            {
                var r = ToMap(frame.Bounds);
                if (frame.Title.Length == 0 || r.Height < 12 * dpi || paint.MeasureText(frame.Title) > r.Width - 6 * dpi) continue;
                canvas.DrawText(frame.Title, r.Left + 3 * dpi, r.Top + 10 * dpi, font, paint);
            }
        }

        void DrawBoxes(List<(SKPoint Pad, SKRect Box)> boxes, SKColor color)
        {
            if (boxes.Count == 0) return;
            using var circles = new SKPath();
            using var areas = new SKPath();
            var radius = Math.Max(PatchShapes.PadRadius * _scale, 2.2f * dpi);
            foreach (var (pad, box) in boxes)
            {
                var (p, r) = (ToMap(pad), ToMap(box));
                r.Left = Math.Max(r.Left, p.X + radius + 0.5f * dpi);
                r.Right = Math.Max(r.Right, r.Left + 3 * dpi);
                if (r.Height < 3 * dpi) r.Inflate(0, (3 * dpi - r.Height) / 2);
                circles.AddCircle(p.X, p.Y, radius);
                areas.AddRect(r);
            }
            paint.Color = color.WithAlpha(130);
            canvas.DrawPath(areas, paint);
            paint.Color = color;
            canvas.DrawPath(circles, paint);
        }

        void DrawPins(List<SKPoint> pins, SKColor color)
        {
            using var path = new SKPath();
            var half = Math.Max(PatchShapes.PadRadius * _scale, 3 * dpi);
            foreach (var pin in pins)
            {
                var p = ToMap(pin);
                path.AddRect(SKRect.Create(p.X - half, p.Y - half, 2 * half, 2 * half));
            }
            paint.Color = color;
            canvas.DrawPath(path, paint);
        }

        void Fill(List<SKRect> rects, SKColor color, float minWidth = 2, float minHeight = 1.5f)
        {
            using var path = new SKPath();
            foreach (var rect in rects)
            {
                var r = ToMap(rect);
                // However large the patch is, everything stays visible
                r.Right = Math.Max(r.Right, r.Left + minWidth * dpi);
                r.Bottom = Math.Max(r.Bottom, r.Top + minHeight * dpi);
                path.AddRect(r);
            }
            paint.Color = color;
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>
    /// The dots of the patch editor, to see how large the patch is: the closer they are, the larger it is. Each fifth one is stronger.
    /// In a huge patch there would be too many, so only each second, fourth and so on is there. They stay dense, unlike in a small one.
    /// </summary>
    void DrawGrid(SKCanvas canvas, SKPaint paint, float dpi)
    {
        const float Step = 80; // like vvvv
        const int Group = 5;
        var step = Step;
        while (step * _scale < 5 * dpi) step *= 2;
        var isFine = Math.Clamp((step * _scale / dpi - 5) / 7, 0, 1); // 1 if there is a lot of space
        var (from, to) = (ToPatch(default), ToPatch(new SKPoint(canvas.DeviceClipBounds.Width, canvas.DeviceClipBounds.Height)));
        List<SKPoint> weak = new(), strong = new();
        for (var y = (long)MathF.Ceiling(from.Y / step); y * step <= to.Y; y++)
            for (var x = (long)MathF.Ceiling(from.X / step); x * step <= to.X; x++)
                (x % Group == 0 && y % Group == 0 ? strong : weak).Add(ToMap(new SKPoint(x * step, y * step)));
        paint.StrokeCap = SKStrokeCap.Round;
        Draw(weak, 1.2f, (byte)(35 + 30 * isFine));
        Draw(strong, 1.8f, 95);
        paint.StrokeCap = SKStrokeCap.Butt;

        void Draw(List<SKPoint> points, float size, byte alpha)
        {
            paint.StrokeWidth = size * dpi;
            paint.Color = EditorTheme.Text.WithAlpha(alpha);
            canvas.DrawPoints(SKPointMode.Points, points.ToArray(), paint);
        }
    }

    /// <summary>
    /// The preview: a miniature of the patch in the look of vvvv. Every patch is drawn the same way, no matter how large it is: nodes, links,
    /// frames in a soft tint of their color, and comments as lines. No names, no pins and no colors of our own.
    /// Nothing gets darker than a medium gray: a dark frame is only a hint, and where nodes are packed they get lighter.
    /// </summary>
    void DrawPreview(SKCanvas canvas, float dpi)
    {
        const float Darkest = 0.5f, Lightest = 0.27f; // of a node, between the background and the color of text
        const float MaxTint = 20; // of 255
        var (text, back) = (EditorTheme.Text, EditorTheme.Background);
        canvas.Clear(EditorTheme.Background);
        using var paint = new SKPaint { IsAntialias = true };

        foreach (var frame in Shapes.Frames)
        {
            paint.Color = Tint(frame.Color);
            canvas.DrawRect(Snap(frame.Bounds, 2, 2), paint);
        }
        paint.Color = text.WithAlpha(20);
        foreach (var region in Shapes.Regions) canvas.DrawRect(Snap(region, 2, 2), paint);

        using (var links = new SKPath())
        {
            for (var i = 0; i < Shapes.Links.Count; i += 2)
            {
                links.MoveTo(ToMap(Shapes.Links[i]));
                links.LineTo(ToMap(Shapes.Links[i + 1]));
            }
            paint.IsStroke = true;
            paint.StrokeWidth = dpi;
            paint.Color = text.WithAlpha(60);
            canvas.DrawPath(links, paint);
            paint.IsStroke = false;
        }

        // Comments as lines, like a page seen from far away
        paint.Color = text.WithAlpha(45);
        foreach (var comment in Shapes.Comments)
        {
            var r = ToMap(comment);
            var row = Math.Max(3 * dpi, 19 * _scale);
            var count = Math.Max(1, (int)(r.Height / row));
            for (var i = 0; i < count; i++)
                canvas.DrawRect(Pixels(r.Left, r.Top + i * row, i == count - 1 && count > 1 ? r.Width * 0.6f : r.Width, dpi), paint);
        }

        paint.Color = text.WithAlpha(75);
        foreach (var boxes in new[] { Shapes.IOBoxes, Shapes.InputBoxes, Shapes.OutputBoxes })
            foreach (var (_, box) in boxes) canvas.DrawRect(Snap(box, 2, 2), paint);

        var nodes = Shapes.Nodes.Concat(Shapes.Definitions.Select(d => d.Bounds)).Select(b => Snap(b, 3, 2)).ToList();
        // How much of their surroundings is covered with nodes
        var cell = 10 * dpi;
        var covered = new Dictionary<(int, int), float>();
        foreach (var r in nodes) CollectionsMarshal.GetValueRefOrAddDefault(covered, CellOf(r), out _) += r.Width * r.Height / (cell * cell);
        foreach (var r in nodes)
        {
            var (x, y) = CellOf(r);
            var sum = 0f;
            for (var v = -1; v <= 1; v++)
                for (var u = -1; u <= 1; u++) sum += covered.GetValueOrDefault((x + u, y + v));
            // Opaque, so that they don't add up where they overlap
            paint.Color = Mix(back, text, Lerp(Darkest, Lightest, Math.Clamp((sum / 9 - 0.1f) / 0.35f, 0, 1)));
            canvas.DrawRect(r, paint);
        }

        (int, int) CellOf(SKRect r) => ((int)(r.MidX / cell), (int)(r.MidY / cell));

        // Its color, but never far from the background
        SKColor Tint(SKColor color)
        {
            var distance = Math.Abs(Luminance(color) - Luminance(back));
            return Mix(back, color, Math.Min(0.4f, MaxTint / Math.Max(1, distance))).WithAlpha(230);
        }

        static float Luminance(SKColor c) => 0.3f * c.Red + 0.59f * c.Green + 0.11f * c.Blue;
        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        static SKColor Mix(SKColor a, SKColor b, float t) => new((byte)Lerp(a.Red, b.Red, t), (byte)Lerp(a.Green, b.Green, t), (byte)Lerp(a.Blue, b.Blue, t));

        SKRect Snap(SKRect rect, float minWidth, float minHeight)
        {
            var r = ToMap(rect);
            return Pixels(r.Left, r.Top, Math.Max(r.Width, minWidth * dpi), Math.Max(r.Height, minHeight * dpi));
        }

        // Sharp edges, also when it is tiny
        static SKRect Pixels(float x, float y, float width, float height) =>
            SKRect.Create(MathF.Round(x), MathF.Round(y), Math.Max(1, MathF.Round(width)), Math.Max(1, MathF.Round(height)));
    }

    public void Dispose() => Image.Dispose();
}
