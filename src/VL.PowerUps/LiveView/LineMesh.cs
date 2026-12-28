using System.Drawing;
using SkiaSharp;

namespace VL.PowerUps.LiveView;

/// <summary>
/// Draws many lines as one mesh of triangles. Hundreds of links may pulse at the same time, and as single strokes
/// they would take longer than the patch itself. The edges are soft because each line fades out at its sides.
/// </summary>
sealed class LineMesh : IDisposable
{
    const int Most = 8192; // corners in one go
    const int Round = 12; // corners of a dot

    // Always sent as a whole, so nothing has to be made new for a frame. What isn't used collapses to nothing.
    readonly SKPoint[] _corners = new SKPoint[Most];
    readonly SKColor[] _colors = new SKColor[Most];
    readonly ushort[] _triangles = new ushort[Most * 9 / 2];
    readonly SKPaint _paint = new() { Color = SKColors.White };
    SKCanvas? _canvas;
    float _unit = 1, _soft;
    int _count, _used, _usedBefore;

    /// <param name="unit">What all widths are multiplied with.</param>
    public void Begin(SKCanvas canvas, float unit)
    {
        (_canvas, _unit, _count, _used) = (canvas, unit, 0, 0);
        _soft = 0.5f / Math.Max(0.01f, canvas.TotalMatrix.ScaleX); // half a pixel to each side
    }

    /// <summary>Adds a line, but only up to this length.</summary>
    public void Line(ReadOnlySpan<PointF> points, float until, SKColor color, float width)
    {
        if (points.Length < 2 || until <= 0) return;
        if (points.Length * 4 > Most) points = points[..(Most / 4)];
        Reserve(points.Length * 4);
        var clear = color.WithAlpha(0);
        float outer = width * _unit / 2 + _soft, inner = Math.Max(0, width * _unit / 2 - _soft);
        var before = SKPoint.Empty; // direction of the part before
        var isFirst = true;
        for (var i = 0; i + 1 < points.Length && until > 0; i++)
        {
            SKPoint a = new(points[i].X, points[i].Y), b = new(points[i + 1].X, points[i + 1].Y);
            var way = b - a;
            var length = way.Length;
            if (length <= 0) continue;
            way = new(way.X / length, way.Y / length);
            if (length > until) b = new(a.X + way.X * until, a.Y + way.Y * until);
            until -= length;
            if (isFirst) Across(a, way, 1);
            else
            {
                // One cut for both parts. In very sharp bends it would get too long.
                var sum = before + way;
                var size = sum.Length;
                _count -= 4;
                if (size < 0.5f) Across(a, way, 1);
                else Across(a, new(sum.X / size, sum.Y / size), 2 / size);
            }
            isFirst = false;
            Across(b, way, 1);
            Strip(_count - 8);
            before = way;
        }

        void Across(SKPoint at, SKPoint way, float stretch)
        {
            SKPoint side = new(-way.Y * stretch, way.X * stretch);
            Corner(new(at.X - side.X * outer, at.Y - side.Y * outer), clear);
            Corner(new(at.X - side.X * inner, at.Y - side.Y * inner), color);
            Corner(new(at.X + side.X * inner, at.Y + side.Y * inner), color);
            Corner(new(at.X + side.X * outer, at.Y + side.Y * outer), clear);
        }

        void Strip(int from)
        {
            for (var k = 0; k < 3; k++)
            {
                Triangle(from + k, from + k + 1, from + k + 4);
                Triangle(from + k + 1, from + k + 5, from + k + 4);
            }
        }
    }

    public void Dot(SKPoint center, float radius, SKColor color)
    {
        Reserve(Round * 2 + 1);
        var middle = _count;
        var clear = color.WithAlpha(0);
        Corner(center, color);
        for (var i = 0; i < Round; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / Round);
            float inner = radius * _unit - _soft, outer = radius * _unit + _soft;
            Corner(new(center.X + cos * inner, center.Y + sin * inner), color);
            Corner(new(center.X + cos * outer, center.Y + sin * outer), clear);
            int a = middle + 1 + i * 2, b = middle + 1 + (i + 1) % Round * 2;
            Triangle(middle, a, b);
            Triangle(a, a + 1, b);
            Triangle(a + 1, b + 1, b);
        }
    }

    /// <summary>Draws what is left.</summary>
    public void End()
    {
        Flush();
        _canvas = null;
    }

    public static float LengthOf(ReadOnlySpan<PointF> points)
    {
        var length = 0f;
        for (var i = 1; i < points.Length; i++) length += Distance(points[i - 1], points[i]);
        return length;
    }

    public static SKPoint PlaceAt(ReadOnlySpan<PointF> points, float at)
    {
        for (var i = 1; i < points.Length; i++)
        {
            var length = Distance(points[i - 1], points[i]);
            if (length > 0 && at <= length) return new(points[i - 1].X + (points[i].X - points[i - 1].X) * at / length, points[i - 1].Y + (points[i].Y - points[i - 1].Y) * at / length);
            at -= length;
        }
        return new(points[^1].X, points[^1].Y);
    }

    static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    void Corner(SKPoint place, SKColor color)
    {
        _corners[_count] = place;
        _colors[_count++] = color;
    }

    void Triangle(int a, int b, int c)
    {
        _triangles[_used++] = (ushort)a;
        _triangles[_used++] = (ushort)b;
        _triangles[_used++] = (ushort)c;
    }

    void Reserve(int corners)
    {
        if (_count + corners > Most) Flush();
    }

    void Flush()
    {
        if (_used > 0 && _canvas != null)
        {
            if (_usedBefore > _used) Array.Clear(_triangles, _used, _usedBefore - _used);
            _usedBefore = _used;
            using var mesh = SKVertices.CreateCopy(SKVertexMode.Triangles, _corners, null, _colors, _triangles);
            _canvas.DrawVertices(mesh, SKBlendMode.Modulate, _paint);
        }
        _count = _used = 0;
    }

    public void Dispose() => _paint.Dispose();
}
