using System.Diagnostics;
using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>
/// The filter mode: highlights what passes a filter and dims the rest. Exists only while the mode is on.
/// Like the map it is drawn once and then only copied to the screen.
/// </summary>
sealed class Spotlight(Filter filter) : IDisposable
{
    MapImage? _map;
    SKImage? _image;
    object? _compilation;
    IReadOnlyList<Stop>? _problems;
    List<Stop> _stops = new();
    long _next;

    public Filter Filter => filter;
    public IReadOnlyList<Stop> Stops => _stops;

    /// <summary>Call each frame. Returns true if there is something new to draw.</summary>
    /// <param name="problems">Where the warnings and errors are.</param>
    public bool Tick(MapImage map, Canvas canvas, IReadOnlyList<Stop> problems, float dpi)
    {
        // vvvv finds out about types a moment after an edit
        var compilation = VLSession.Instance?.LatestCompilation;
        var isNew = filter.Kind == FilterKind.Problems
            ? !ReferenceEquals(problems, _problems)
            : map.Shapes != _map?.Shapes || !ReferenceEquals(compilation, _compilation);
        if (!isNew && map == _map) return false;
        // As with the map itself: at most a tenth of the time, also while nodes get dragged
        var start = Stopwatch.GetTimestamp();
        if (_map != null && start < _next) return false;
        if (isNew)
        {
            _stops = filter.Kind == FilterKind.Problems ? problems.ToList() : Find(map.Shapes, canvas);
            // Like reading a text: row by row. What is about at the same height belongs to one row.
            _stops = _stops.OrderBy(s => MathF.Floor(s.Area.Top / 40)).ThenBy(s => s.Area.Left).ToList();
            (_compilation, _problems) = (compilation, problems);
        }
        _map = map;
        Draw(map, dpi);
        var end = Stopwatch.GetTimestamp();
        _next = end + 9 * (end - start);
        return true;
    }

    List<Stop> Find(PatchShapes shapes, Canvas canvas)
    {
        var stops = new List<Stop>();
        foreach (var element in Elements(shapes, canvas))
            if (Filter.For(element).Contains(filter) && shapes.PlaceOf(element) is { } place)
            {
                var (name, detail) = ElementNames.Of(element);
                if (element is Node node && filter.Kind == FilterKind.Type)
                    detail = string.Join(", ", node.Pins.Where(p => !p.IsHidden && ElementNames.TypeOf(p) == filter.Key).Select(p => p.Name));
                stops.Add(new Stop(element.Identity, place, name, detail));
            }
        return stops;
    }

    /// <summary>
    /// The elements on the map in their latest version. Until the patch changes the map keeps those it was made of,
    /// and these may be from before vvvv compiled them and knew their types.
    /// </summary>
    static IEnumerable<Element> Elements(PatchShapes shapes, Canvas canvas)
    {
        var latest = VLSession.Instance?.CurrentSolution?.GetNewElement(canvas) ?? canvas;
        return PatchShapes.SourceOf(latest).GetVisibleDescendents().Where(e => shapes.Elements.ContainsKey(e.Identity));
    }

    /// <summary>All filters that find something in a patch, and how much.</summary>
    public static Dictionary<Filter, int> Count(PatchShapes shapes, Canvas canvas)
    {
        var counts = new Dictionary<Filter, int>();
        foreach (var element in Elements(shapes, canvas))
            foreach (var f in Filter.For(element)) counts[f] = counts.GetValueOrDefault(f) + 1;
        return counts;
    }

    void Draw(MapImage map, float dpi)
    {
        using var surface = SKSurface.Create(new SKImageInfo(map.Image.Width, map.Image.Height));
        var canvas = surface.Canvas;
        canvas.Clear(EditorTheme.Background.WithAlpha(165));
        using var paint = new SKPaint { IsAntialias = true };
        using var matches = new SKPath { FillType = SKPathFillType.Winding };
        using var regions = new SKPath();
        foreach (var stop in _stops)
        {
            var rect = map.ToMap(stop.Area);
            // What is inside of a region or a label stays visible
            if (rect.Width > 60 * dpi || rect.Height > 20 * dpi || map.Shapes.Elements.GetValueOrDefault(stop.Id) is Node { IsAnyRegion: true } or Node { IsAnyDefinition: true } or Canvas)
            {
                regions.AddRect(rect);
                continue;
            }
            rect.Inflate(Math.Max(0, (5 * dpi - rect.Width) / 2), Math.Max(0, (5 * dpi - rect.Height) / 2));
            matches.AddRoundRect(rect, 1.5f * dpi, 1.5f * dpi);
        }
        paint.Color = EditorTheme.Match.WithAlpha(70);
        paint.IsStroke = true;
        paint.StrokeWidth = 4 * dpi;
        canvas.DrawPath(matches, paint); // a glow, so that small ones can be found
        paint.StrokeWidth = 1.5f * dpi;
        paint.Color = EditorTheme.Match;
        canvas.DrawPath(regions, paint);
        paint.IsStroke = false;
        canvas.DrawPath(matches, paint);
        _image?.Dispose();
        _image = surface.Snapshot();
    }

    public void Render(SKCanvas canvas)
    {
        if (_image != null) canvas.DrawImage(_image, 0, 0);
    }

    /// <summary>Lets go of the patch until the next Tick.</summary>
    public void Pause()
    {
        _image?.Dispose();
        _image = null;
        _map = null;
        _compilation = null;
        _problems = null;
        _stops = new();
    }

    public void Dispose() => Pause();
}
