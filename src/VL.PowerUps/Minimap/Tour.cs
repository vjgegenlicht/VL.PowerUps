using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>A place on the map one can go to.</summary>
/// <param name="Area">In patch coordinates.</param>
readonly record struct Stop(ElementId Id, SKRect Area, string Name, string Detail)
{
    public SKPoint Place => new(Area.MidX, Area.MidY);
}

/// <summary>
/// Goes from one highlighted place to the next, by keyboard or with the buttons on the map. Exists only while a filter or the heatmap is on.
/// Only then does it look at the keys, at any other time they belong to vvvv.
/// </summary>
sealed class Tour : IMessageFilter, IDisposable
{
    readonly Action<Stop> _visit;
    readonly Func<nint, bool> _hasFocus;
    readonly bool _isRing;
    readonly HashSet<Keys> _down = new(); // keys that were handled and not released yet
    IReadOnlyList<Stop> _stops = [];
    ElementId? _id;
    long _lastStep;

    // Times change all the time. While the user steps through them the order has to hold still.
    static readonly TimeSpan s_calm = TimeSpan.FromSeconds(8);

    /// <param name="visit">Shows a stop in the patch.</param>
    /// <param name="hasFocus">Whether a window is one the keys count for.</param>
    /// <param name="isRing">After the last comes the first. Otherwise it ends there, like a scale.</param>
    public Tour(Action<Stop> visit, Func<nint, bool> hasFocus, bool isRing)
    {
        (_visit, _hasFocus, _isRing) = (visit, hasFocus, isRing);
        IsListening = true;
    }

    /// <summary>Whether it looks at the keys.</summary>
    public bool IsListening
    {
        get;
        set
        {
            if (value == field) return;
            field = value;
            if (value) Application.AddMessageFilter(this);
            else Application.RemoveMessageFilter(this);
        }
    }

    public int Count => _stops.Count;
    /// <summary>The number of the current stop, or -1.</summary>
    public int Current { get; private set; } = -1;
    public Stop? CurrentStop => Current < 0 ? null : _stops[Current];

    /// <summary>Sets the places to go to, in their order. If the current one is still among them it stays the current one.</summary>
    public void Show(IReadOnlyList<Stop> stops)
    {
        if (!_isRing && _stops.Count > 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_lastStep) < s_calm)
        {
            var order = new Dictionary<ElementId, int>();
            foreach (var stop in _stops) order.TryAdd(stop.Id, order.Count);
            stops = stops.OrderBy(s => order.GetValueOrDefault(s.Id, int.MaxValue)).ToList();
        }
        _stops = stops;
        Current = -1;
        if (_id is not { } id) return;
        for (var i = 0; i < stops.Count && Current < 0; i++)
            if (stops[i].Id.Equals(id)) Current = i;
    }

    public void Go(Step step)
    {
        if (_stops.Count == 0) return;
        _lastStep = System.Diagnostics.Stopwatch.GetTimestamp();
        var last = _stops.Count - 1;
        Current = step switch
        {
            Step.First => 0,
            Step.Last => last,
            _ when Current < 0 => _isRing ? Nearest() : 0,
            Step.Up => Current > 0 ? Current - 1 : _isRing ? last : 0,
            _ => Current < last ? Current + 1 : _isRing ? 0 : last,
        };
        _id = _stops[Current].Id;
        _visit(_stops[Current]);
    }

    /// <summary>Starts with what the user looks at.</summary>
    int Nearest()
    {
        if (ActivePatch.Current is not { } patch) return 0;
        var area = patch.VisibleArea;
        var center = new SKPoint(area.X + area.Width / 2, area.Y + area.Height / 2);
        var nearest = 0;
        for (var i = 1; i < _stops.Count; i++)
            if (SKPoint.DistanceSquared(_stops[i].Place, center) < SKPoint.DistanceSquared(_stops[nearest].Place, center)) nearest = i;
        return nearest;
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (MinimapShortcuts.KeyOf(m, out var isDown) is not { } keys) return false;
        if (!isDown) return _down.Remove(keys & Keys.KeyCode);
        Step? step = MinimapShortcuts.Up.Is(keys) ? Step.Up
            : MinimapShortcuts.Down.Is(keys) ? Step.Down
            : MinimapShortcuts.First.Is(keys) ? Step.First
            : MinimapShortcuts.Last.Is(keys) ? Step.Last : null;
        if (step == null || PendingLink.Current != null || !_hasFocus(m.HWnd)) return false;
        _down.Add(keys & Keys.KeyCode);
        Go(step.Value);
        return true;
    }

    public void Dispose() => IsListening = false;
}

enum Step { First, Up, Down, Last }
