using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>
/// Fog of war: what you never looked at is in the fog, and what you haven't seen for a long time slowly goes back into it. Exists only
/// while it is on. A place counts as seen when the view rests there for a second, close enough to read it.
/// </summary>
sealed class Fog : IDisposable
{
    const int Cell = 200; // in patch coordinates
    const float Readable = 0.5f; // zoomed out further than that, one only flies over it
    const int ClearDays = 2, ForgottenDays = 45, MaxPatches = 1000;
    static readonly TimeSpan s_rest = TimeSpan.FromSeconds(1);

    // The day each cell was last seen, by patch
    readonly Dictionary<string, Dictionary<string, int>> _patches;
    Dictionary<string, int>? _cells;
    string? _patch;
    RectangleF _view;
    long _since;
    bool _isSeen, _isChanged;
    SKImage? _image;
    SKRect _area; // of the image, in patch coordinates
    int _imageDay;

    static int Today => DateOnly.FromDateTime(DateTime.Now).DayNumber;
    static string FilePath => Path.Combine(VLSession.UserDocumentFolder, "VL.PowerUps.fog.json");

    public Fog()
    {
        try
        {
            _patches = JsonFile.Read<Dictionary<string, Dictionary<string, int>>>(FilePath) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _patches = new();
        }
    }

    /// <summary>Call each frame. Returns true if the fog looks different.</summary>
    public bool Tick(ActivePatch patch)
    {
        var id = patch.Canvas.Document.SerializedId + "/" + patch.Canvas.SerializedId;
        var isOther = id != _patch;
        if (isOther)
        {
            _patch = id;
            if (!_patches.TryGetValue(id, out _cells)) _patches[id] = _cells = new();
            Forget();
        }
        var view = patch.VisibleArea;
        if (isOther || view != _view)
        {
            (_view, _since, _isSeen) = (view, Stopwatch.GetTimestamp(), false);
            return isOther;
        }
        if (_isSeen || patch.View.ZoomFactor < Readable || Stopwatch.GetElapsedTime(_since) < s_rest) return false;
        _isSeen = true;
        var (today, isNew) = (Today, false);
        // Only what is visible for the most part
        for (var x = (int)MathF.Round(view.Left / Cell); x < (int)MathF.Round(view.Right / Cell); x++)
            for (var y = (int)MathF.Round(view.Top / Cell); y < (int)MathF.Round(view.Bottom / Cell); y++)
            {
                var key = $"{x},{y}";
                if (_cells!.TryGetValue(key, out var day) && day == today) continue;
                _cells[key] = today;
                isNew = true;
            }
        if (!isNew) return false;
        _isChanged = true;
        Forget();
        return true;
    }

    /// <summary>The picture, it gets made again when needed.</summary>
    public void Forget()
    {
        _image?.Dispose();
        _image = null;
    }

    /// <summary>0 is clear, 1 is thick fog.</summary>
    float Thickness(int x, int y, int today) => !_cells!.TryGetValue($"{x},{y}", out var day) ? 1
        : Math.Clamp((today - day - ClearDays) / (float)(ForgottenDays - ClearDays), 0, 0.8f);

    public void Render(SKCanvas canvas, SKPaint paint, MapImage map)
    {
        if (_cells == null) return;
        var bounds = map.Shapes.Bounds;
        bounds.Inflate(Cell * 2, Cell * 2);
        if (_image == null || !_area.Contains(map.Shapes.Bounds) || _imageDay != Today) MakeImage(bounds);
        paint.FilterQuality = SKFilterQuality.Medium; // that makes the edges soft
        paint.Color = SKColors.White;
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, map.Image.Width, map.Image.Height));
        canvas.DrawImage(_image, map.ToMap(_area), paint);
        canvas.Restore();
        paint.FilterQuality = SKFilterQuality.None;
    }

    /// <summary>One pixel for each cell.</summary>
    void MakeImage(SKRect bounds)
    {
        Forget();
        // A huge patch gets coarser fog
        var step = Math.Max(1, (int)MathF.Ceiling(Math.Max(bounds.Width, bounds.Height) / Cell / 256));
        var (left, top) = ((int)MathF.Floor(bounds.Left / Cell), (int)MathF.Floor(bounds.Top / Cell));
        var (columns, rows) = ((int)MathF.Ceiling((bounds.Right / Cell - left) / step), (int)MathF.Ceiling((bounds.Bottom / Cell - top) / step));
        using var bitmap = new SKBitmap(Math.Max(1, columns), Math.Max(1, rows), SKColorType.Rgba8888, SKAlphaType.Premul);
        var (today, color) = (Today, EditorTheme.Background);
        for (var x = 0; x < bitmap.Width; x++)
            for (var y = 0; y < bitmap.Height; y++)
                bitmap.SetPixel(x, y, color.WithAlpha((byte)(225 * Thickness(left + x * step, top + y * step, today))));
        _image = SKImage.FromBitmap(bitmap);
        _area = SKRect.Create(left * Cell, top * Cell, bitmap.Width * step * Cell, bitmap.Height * step * Cell);
        _imageDay = today;
    }

    public void Save()
    {
        if (!_isChanged) return;
        _isChanged = false;
        foreach (var (id, _) in _patches.Where(p => p.Value.Count == 0).ToList()) if (id != _patch) _patches.Remove(id);
        // Those one hasn't seen for the longest time are all fog anyway
        foreach (var (id, _) in _patches.OrderByDescending(p => p.Value.Values.DefaultIfEmpty().Max()).Skip(MaxPatches).ToList()) _patches.Remove(id);
        try
        {
            JsonFile.Change<Dictionary<string, Dictionary<string, int>>>(FilePath, all =>
            {
                // Another vvvv may have been somewhere else meanwhile
                foreach (var (id, cells) in _patches)
                {
                    if (!all.TryGetValue(id, out var known)) all[id] = known = new();
                    foreach (var (cell, day) in cells) known[cell] = Math.Max(day, known.GetValueOrDefault(cell));
                }
                foreach (var (id, _) in all.OrderByDescending(p => p.Value.Values.DefaultIfEmpty().Max()).Skip(MaxPatches).ToList()) all.Remove(id);
            }, isIndented: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then it is only known until vvvv closes
        }
    }

    public void Dispose()
    {
        Save();
        Forget();
    }
}
