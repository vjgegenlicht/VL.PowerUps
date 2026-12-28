using System.Diagnostics;
using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>
/// The heatmap mode: colors nodes by the time they take. Exists only while the mode is on.
/// The picture is drawn twice a second. In between, panning and zooming only copy it.
/// </summary>
sealed class Heatmap : IDisposable
{
    static readonly TimeSpan s_interval = TimeSpan.FromSeconds(0.5);
    static readonly TimeSpan s_connectBudget = TimeSpan.FromMilliseconds(3); // per frame of the editor

    // Logarithmic, because times differ by orders of magnitude
    const int Steps = 16;
    static readonly SKColor[] s_colors = Enumerable.Range(0, Steps).Select(i => Gradient(i / (Steps - 1f))).ToArray();

    readonly NodeTimings _timings = new();
    readonly HeatRange _range = new();
    readonly List<(SKPoint Position, string Text)> _labels = new();
    IReadOnlyList<Stop> _stops = [];
    readonly List<(Node Node, SKRect Place, double Time)> _timed = new();
    MapImage? _map;
    SKImage? _image;
    long _lastSample;
    bool _hasData;
    ElementId _canvas;

    /// <summary>Call each frame. Returns true if there is something new to draw.</summary>
    public bool Tick(MapImage map, float dpi)
    {
        var mapChanged = map != _map;
        if (mapChanged)
        {
            if (map.Shapes != _map?.Shapes) _timings.Follow(map.Shapes);
            if (map.Shapes.CanvasId is var canvas && !canvas.Equals(_canvas)) (_canvas, _hasData) = (canvas, false);
            if (!_hasData) _range.Reset();
            _map = map;
        }
        _timings.TraceDefinitions();
        _timings.Connect(s_connectBudget);

        var isTime = Stopwatch.GetElapsedTime(_lastSample) >= s_interval;
        if (isTime)
        {
            _lastSample = Stopwatch.GetTimestamp();
            isTime = _timings.Sample();
            _hasData |= isTime;
        }
        if (!isTime && !mapChanged) return false;
        Draw(map, dpi);
        return true;
    }

    /// <summary>What has a time, the slowest first. Without regions and groups, because these only sum up what is inside.</summary>
    public IReadOnlyList<Stop> Stops => _stops;

    /// <summary>The time of a node or definition as text, or null if it wasn't called.</summary>
    public string? TimeOf(ElementId id) => _timings.Of(id) is { } time ? Format(time) : null;

    /// <summary>Stops to measure until the next Tick.</summary>
    public void Pause()
    {
        _timings.Stop();
        _labels.Clear();
        _stops = [];
        _timed.Clear();
        _image?.Dispose();
        _image = null;
        _map = null;
        _hasData = false;
        _range.Reset();
        _lastSample = 0;
    }

    void Draw(MapImage map, float dpi)
    {
        var nodes = new List<SKRect>[Steps];
        var regions = new List<SKRect>[Steps];
        for (var i = 0; i < Steps; i++) (nodes[i], regions[i]) = (new(), new());

        _timed.Clear();
        double min = double.MaxValue, max = 0;
        foreach (var (id, element) in map.Shapes.Elements)
        {
            if (_timings.Of(id) is not { } time) continue;
            (min, max) = (Math.Min(min, time), Math.Max(max, time));
            if (element is Node node && map.Shapes.PlaceOf(node) is { } place) _timed.Add((node, place, time));
        }
        _range.Fit(min, max);
        _timed.Sort((a, b) => b.Time.CompareTo(a.Time));

        var measured = new List<(SKRect Rect, double Time)>(_timed.Count);
        var stops = new List<(Node, SKRect, double)>(_timed.Count);
        foreach (var timed in _timed)
        {
            var (isRegion, isDefinition) = (timed.Node.IsAnyRegion, timed.Node.IsAnyDefinition);
            if (!isRegion || isDefinition) stops.Add(timed);
            if (isDefinition) continue;
            var rect = map.ToMap(timed.Place);
            if (isRegion) regions[StepOf(timed.Time)].Add(rect);
            else measured.Add((rect, timed.Time));
        }
        _stops = new StopList(stops);

        // In a dense patch the hottest one stands for its neighbors
        var taken = new HashSet<(int, int)>();
        var least = 5 * dpi;
        foreach (var (r, time) in measured)
        {
            var rect = r;
            rect.Inflate(Math.Max(0, (least - rect.Width) / 2), Math.Max(0, (least - rect.Height) / 2));
            if (taken.Add(((int)(rect.MidX * 2 / least), (int)(rect.MidY * 2 / least)))) nodes[StepOf(time)].Add(rect);
        }

        _labels.Clear();
        foreach (var (rect, time) in measured.Take(3))
            if (time >= 0.001) _labels.Add((new SKPoint(rect.MidX, rect.Top), Format(time)));

        using var surface = SKSurface.Create(new SKImageInfo(map.Image.Width, map.Image.Height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true };
        if (Options.HeatBlobs.Value == "blobs") DrawClouds(canvas, map, nodes, dpi);
        else
        {
        for (var i = 0; i < Steps; i++) Fill(regions[i], s_colors[i].WithAlpha(60), 0);
        for (var i = Steps / 2; i < Steps; i++) Fill(nodes[i], s_colors[i].WithAlpha(80), (i - Steps / 2 + 1) * 0.8f * dpi); // heat radiates
        for (var i = 0; i < Steps; i++) Fill(nodes[i], s_colors[i], 0);
        }
        map.Labels.Draw(canvas, d => _timings.Of(d.Element.Identity) is { } time ? (s_colors[StepOf(time)], Format(time)) : null);
        _image?.Dispose();
        _image = surface.Snapshot();

        void Fill(List<SKRect> rects, SKColor color, float grow)
        {
            if (rects.Count == 0) return;
            using var path = new SKPath { FillType = SKPathFillType.Winding };
            foreach (var rect in rects) path.AddRoundRect(SKRect.Inflate(rect, grow, grow), dpi + grow, dpi + grow);
            paint.Color = color;
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>
    /// Each node warms up its surroundings, the hotter the wider. Drawn with few large pixels, so it costs little, and one can still see the map through it.
    /// </summary>
    static void DrawClouds(SKCanvas canvas, MapImage map, List<SKRect>[] nodes, float dpi)
    {
        var cell = Math.Max(3, MathF.Round(4 * dpi));
        var (columns, rows) = ((int)MathF.Ceiling(map.Image.Width / cell), (int)MathF.Ceiling(map.Image.Height / cell));
        var heat = new float[columns * rows];
        for (var step = 0; step < Steps; step++)
        {
            var strength = 0.12f + 0.88f * step / (Steps - 1);
            foreach (var rect in nodes[step])
            {
                var (rx, ry) = (Math.Max(rect.Width / 2, 3 * dpi) + (5 + 17 * strength) * dpi, Math.Max(rect.Height / 2, 3 * dpi) + (5 + 17 * strength) * dpi);
                var (x0, x1) = (Math.Max(0, (int)((rect.MidX - rx) / cell)), Math.Min(columns - 1, (int)((rect.MidX + rx) / cell)));
                var (y0, y1) = (Math.Max(0, (int)((rect.MidY - ry) / cell)), Math.Min(rows - 1, (int)((rect.MidY + ry) / cell)));
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var (dx, dy) = (((x + 0.5f) * cell - rect.MidX) / rx, ((y + 0.5f) * cell - rect.MidY) / ry);
                        var near = 1 - dx * dx - dy * dy;
                        // The hottest one decides about the color. Many cold ones together don't make a hot one.
                        if (near > 0) heat[y * columns + x] = Math.Max(heat[y * columns + x], strength * near);
                    }
            }
        }
        var pixels = new SKColor[heat.Length];
        for (var i = 0; i < heat.Length; i++)
            if (heat[i] > 0.03f) pixels[i] = s_colors[Math.Min(Steps - 1, (int)(heat[i] * Steps))].WithAlpha((byte)(60 + 135 * Math.Min(1, heat[i] * 1.2f)));
        using var image = new SKBitmap(columns, rows) { Pixels = pixels };
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.Low };
        canvas.DrawBitmap(image, SKRect.Create(columns * cell, rows * cell), paint);
    }

    /// <param name="legend">Where the legend may be: next to the buttons, and above them if it doesn't fit there.</param>
    public void Render(SKCanvas canvas, SKPaint paint, SKRoundRect sheet, SKSize size, float dpi, ReadOnlySpan<SKRect> legend)
    {
        paint.IsStroke = false;
        if (_image != null)
        {
            canvas.Save();
            canvas.ClipRoundRect(sheet, antialias: true);
            canvas.DrawImage(_image, 0, 0);
            canvas.Restore();
        }
        using var font = new SKFont(SKTypeface.Default, 9 * dpi);
        paint.TextSize = font.Size;
        var used = new List<SKRect>();
        foreach (var (position, text) in _labels)
        {
            var width = paint.MeasureText(text) + 6 * dpi;
            var height = 12 * dpi;
            var box = SKRect.Create(
                Math.Clamp(position.X - width / 2, 0, Math.Max(0, size.Width - width)),
                position.Y - height - 4 * dpi, width, height);
            if (box.Top < 0) box.Offset(0, height + 12 * dpi);
            if (used.Any(u => u.IntersectsWith(box))) continue;
            used.Add(box);
            paint.Color = EditorTheme.Background.WithAlpha(220);
            canvas.DrawRoundRect(box, 3 * dpi, 3 * dpi, paint);
            paint.Color = EditorTheme.Text;
            canvas.DrawText(text, box.Left + 3 * dpi, box.Bottom - 3 * dpi, font, paint);
        }
        DrawLegend(canvas, paint, font, dpi, legend);
    }

    void DrawLegend(SKCanvas canvas, SKPaint paint, SKFont font, float dpi, ReadOnlySpan<SKRect> places)
    {
        var end = " per frame";
        var message = _hasData ? null : _map is { Shapes: { IsPreCompiled: true, Definitions.Count: > 0 } } ? "No times: vvvv runs this package precompiled" : "Waiting for the patch to run";
        float Length() => message != null ? paint.MeasureText(message) : paint.MeasureText(Format(_range.Low) + Format(_range.High) + end) + (8 + Steps * 3) * dpi;
        SKRect? free = null;
        foreach (var text in new[] { " per frame", "" })
        {
            end = text;
            foreach (var p in places)
                if (free == null && Length() <= p.Width) free = p;
            if (free != null) break;
        }
        if (free is not { } place) return;
        var bottom = place.MidY + 3.5f * dpi;
        var x = place.Left;
        paint.IsStroke = false;
        paint.Color = EditorTheme.Background.WithAlpha(220);
        canvas.DrawRoundRect(SKRect.Create(x - 3 * dpi, bottom - 10 * dpi, Length() + 6 * dpi, 14 * dpi), 3 * dpi, 3 * dpi, paint);
        if (message != null)
        {
            Text(message);
            return;
        }
        Text(Format(_range.Low));
        x += 4 * dpi;
        for (var i = 0; i < Steps; i++, x += 3 * dpi)
        {
            paint.Color = s_colors[i];
            canvas.DrawRect(x, bottom - 6 * dpi, 3 * dpi + 0.5f, 5 * dpi, paint);
        }
        x += 4 * dpi;
        Text(Format(_range.High) + end);

        void Text(string text)
        {
            paint.Color = EditorTheme.Text.WithAlpha(190);
            canvas.DrawText(text, x, bottom, font, paint);
            x += paint.MeasureText(text);
        }
    }

    int StepOf(double time) => Math.Clamp((int)(_range.PositionOf(time) * Steps), 0, Steps - 1);

    static string Format(double time) => time < 0.01 ? $"{time * 1000:0.#} µs" : time < 1 ? $"{time * 1000:0} µs" : time < 10 ? $"{time:0.#} ms" : $"{time:0} ms";

    static SKColor Gradient(float t)
    {
        ReadOnlySpan<SKColor> stops = [new(0x3F, 0x6F, 0xD9), new(0x2F, 0xB3, 0xB8), new(0x6C, 0xC2, 0x4A), new(0xF2, 0xC2, 0x2E), new(0xF0, 0x7A, 0x24), new(0xE0, 0x22, 0x22)];
        var position = t * (stops.Length - 1);
        var i = Math.Min((int)position, stops.Length - 2);
        var (a, b, f) = (stops[i], stops[i + 1], position - i);
        return new SKColor((byte)(a.Red + (b.Red - a.Red) * f), (byte)(a.Green + (b.Green - a.Green) * f), (byte)(a.Blue + (b.Blue - a.Blue) * f));
    }

    public void Dispose() => Pause();

    /// <summary>There can be thousands, new ones twice a second, and one looks at a few. So each is only made when it is asked for.</summary>
    sealed class StopList(List<(Node Node, SKRect Place, double Time)> nodes) : IReadOnlyList<Stop>
    {
        readonly Stop?[] _made = new Stop?[nodes.Count];

        public int Count => nodes.Count;
        public Stop this[int index] => _made[index] ??= new Stop(nodes[index].Node.Identity, nodes[index].Place, ElementNames.Of(nodes[index].Node).Name, Format(nodes[index].Time) + " per frame");
        public IEnumerator<Stop> GetEnumerator() { for (var i = 0; i < Count; i++) yield return this[i]; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
