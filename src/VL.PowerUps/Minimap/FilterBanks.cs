using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>
/// Four places to keep filters in, each with a shortcut. They are the same for all documents and survive a restart.
/// On the map they are a row of small numbered buttons at the bottom left. Looks at the keys only while the map is visible.
/// </summary>
sealed class FilterBanks : IMessageFilter
{
    public const int Count = 4;
    const float Size = 18, Gap = 3, Margin = 7;

    /// <summary>The width of the row including its margin, in device independent pixels.</summary>
    public const float Width = Margin + Count * (Size + Gap);

    readonly Action<int, bool> _press;
    readonly Func<nint, bool> _hasFocus;
    readonly Action _nextMode;
    readonly Filter?[] _filters = Enumerable.Range(0, Count).Select(i => Filter.Parse(Settings.Get(NameOf(i)))).ToArray();
    readonly HashSet<Keys> _down = new(); // keys that were handled and not released yet

    /// <param name="press">Called with the number of a bank whose shortcut was pressed, and whether the current filter should be saved there.</param>
    /// <param name="hasFocus">Whether a window is one the keys count for.</param>
    /// <param name="nextMode">Called when the key for the next mode was pressed.</param>
    public FilterBanks(Action<int, bool> press, Func<nint, bool> hasFocus, Action nextMode) => (_press, _hasFocus, _nextMode) = (press, hasFocus, nextMode);

    /// <summary>The button below the mouse, or -1.</summary>
    public int Hovered { get; private set; } = -1;
    /// <summary>How far the row lies above the round buttons, in device independent pixels. They have no place next to each other on a narrow map.</summary>
    public float Lift { get; set; }
    /// <summary>Whether there is space to say which keys they have.</summary>
    public bool ShowsHint { get; set; }
    /// <summary>There is no space for them. Their shortcuts still work.</summary>
    public bool IsHidden { get; set; }

    public Filter? this[int bank]
    {
        get => _filters[bank];
        set
        {
            _filters[bank] = value;
            Settings.Set(NameOf(bank), value?.Serialize() ?? "");
        }
    }

    /// <summary>The bank that has this filter, or -1.</summary>
    public int IndexOf(Filter? filter) => filter == null ? -1 : Array.IndexOf(_filters, filter);

    static string NameOf(int bank) => $"Minimap.Bank{bank + 1}";

    SKRect BoxOf(int bank, SKSize size, float dpi) =>
        SKRect.Create((Margin + bank * (Size + Gap)) * dpi, size.Height - (RoundButtons.Height / 2 + Size / 2 + Lift) * dpi, Size * dpi, Size * dpi);

    public int HitTest(SKPoint point, SKSize size, float dpi)
    {
        for (var i = 0; i < Count && !IsHidden; i++)
            if (BoxOf(i, size, dpi).Contains(point)) return i;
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

    /// <summary>What a click on the button below the mouse does.</summary>
    public string? TooltipFor(Filter? current)
    {
        if (Hovered < 0) return null;
        var keys = MinimapShortcuts.Banks[Hovered] is { Keys: not Keys.None } shortcut ? $" ({shortcut})" : "";
        return _filters[Hovered] is not { } filter ? (current is { } c ? $"Save \"{c}\" here" : "Choose a filter to save here") + keys
            : (filter == current ? $"{filter}: turn off" : filter.ToString()) + keys + "\nRight-click to change";
    }

    /// <param name="all">Otherwise only the active one.</param>
    public void Render(SKCanvas canvas, SKPaint paint, Filter? current, SKSize size, float dpi, bool all)
    {
        if (IsHidden) return;
        var active = IndexOf(current);
        using var font = new SKFont(SKTypeface.Default, 11 * dpi);
        paint.TextSize = font.Size;
        if (all && (ShowsHint || Hovered >= 0) && Hint() is { } hint)
        {
            // Which keys to press, there and not only in a tooltip
            using var small = new SKFont(SKTypeface.Default, 9 * dpi);
            paint.TextSize = small.Size;
            var first = BoxOf(0, size, dpi);
            var area = SKRect.Create(first.Left - 2 * dpi, first.Top - 14 * dpi, paint.MeasureText(hint) + 6 * dpi, 12 * dpi);
            paint.IsStroke = false;
            paint.Color = EditorTheme.Background.WithAlpha(215);
            canvas.DrawRoundRect(area, 3 * dpi, 3 * dpi, paint);
            paint.Color = EditorTheme.Text.WithAlpha(190);
            canvas.DrawText(hint, area.Left + 3 * dpi, area.Bottom - 3 * dpi, small, paint);
            paint.TextSize = font.Size;
        }
        for (var i = 0; i < Count; i++)
        {
            if (!all && i != active) continue;
            var box = BoxOf(i, size, dpi);
            var isFull = _filters[i] != null;
            paint.IsStroke = false;
            paint.Color = i == active ? EditorTheme.Text : EditorTheme.Background.WithAlpha((byte)(i == Hovered ? 255 : 215));
            canvas.DrawRoundRect(box, 4 * dpi, 4 * dpi, paint);
            paint.IsStroke = true;
            paint.StrokeWidth = (i == Hovered ? 1.5f : 1) * dpi;
            paint.Color = EditorTheme.Text.WithAlpha((byte)(i == Hovered ? 255 : isFull ? 110 : 50));
            canvas.DrawRoundRect(box, 4 * dpi, 4 * dpi, paint);
            paint.IsStroke = false;
            paint.Color = i == active ? EditorTheme.Background : EditorTheme.Text.WithAlpha((byte)(isFull ? 255 : 90));
            var text = (i + 1).ToString();
            canvas.DrawText(text, box.MidX - paint.MeasureText(text) / 2, box.MidY + 4 * dpi, font, paint);
        }
    }

    /// <summary>The keys of the button below the mouse and its filter, or those of all of them.</summary>
    string? Hint()
    {
        if (Hovered >= 0) return MinimapShortcuts.Banks[Hovered].Keys == Keys.None ? _filters[Hovered]?.ToString() : $"{MinimapShortcuts.Banks[Hovered]}  {_filters[Hovered]?.ToString() ?? "empty"}";
        var (first, last) = (MinimapShortcuts.Banks[0].Keys, MinimapShortcuts.Banks[^1].Keys);
        return MinimapShortcuts.Banks.Select((b, i) => b.Keys == first + i).All(isNext => isNext) && first != Keys.None
            ? $"{KeyShortcut.TextOf(first)} to {KeyShortcut.TextOf(last & Keys.KeyCode)}" : null;
    }

    /// <summary>Whether it looks at the keys.</summary>
    public bool IsListening
    {
        get;
        set
        {
            if (value == field) return;
            field = value;
            _down.Clear();
            if (value) Application.AddMessageFilter(this);
            else Application.RemoveMessageFilter(this);
        }
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (MinimapShortcuts.KeyOf(m, out var isDown) is not { } keys) return false;
        if (!isDown) return _down.Remove(keys & Keys.KeyCode);
        if (Summon.SummonPowerUp.IsOpen) return false; // it has its own use for them
        if (MinimapShortcuts.NextMode.Is(keys) && PendingLink.Current == null && _hasFocus(m.HWnd))
        {
            if (_down.Add(keys & Keys.KeyCode)) _nextMode();
            return true;
        }
        for (var i = 0; i < Count; i++)
        {
            var shortcut = MinimapShortcuts.Banks[i];
            // With Ctrl on top it saves, unless that is a part of the shortcut
            var isSave = shortcut.Keys != Keys.None && !shortcut.Keys.HasFlag(Keys.Control) && keys == (shortcut.Keys | Keys.Control);
            if (!isSave && !shortcut.Is(keys)) continue;
            if (PendingLink.Current != null || !_hasFocus(m.HWnd)) return false;
            if (_down.Add(keys & Keys.KeyCode)) _press(i, isSave); // and not again while it is held
            return true;
        }
        return false;
    }
}
