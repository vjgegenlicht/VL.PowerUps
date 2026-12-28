using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using VL.Lib.Collections;
using VL.Lib.Reactive;
using VL.Model;

namespace VL.PowerUps.LiveView;

/// <summary>
/// What is known about the value of one output: whether it changes, how often, how much it holds.
/// <see cref="Take"/> runs in the middle of the user's patch, so it only compares. It never keeps large objects alive.
/// </summary>
sealed class Signal(ElementId source)
{
    const double Memory = 0.6; // seconds the rate looks back
    const double SteadyFrom = 5, SteadyUntil = 2.5; // changes per second
    const int MostCompared = 16;
    const double Settling = 0.3; // seconds. What changes all the time would look like news at first.

    object? _latest; // the value itself, or for objects only a number that tells them apart
    int _identity;
    bool _isKnown;
    ulong _frame;
    long _since;
    double _rate;
    long _rateTime;

    public ElementId Source => source;
    /// <summary>When it was visible the last time.</summary>
    public int Round { get; set; }
    /// <summary>False if only the Minimap shows it.</summary>
    public bool IsInView { get; set; }
    public bool IsNull { get; private set; }
    /// <summary>Number of slices, or -1 if it isn't a collection.</summary>
    public int Count { get; private set; } = -1;
    /// <summary>When a single change happened: an event, or a value that starts to change. 0 if never.</summary>
    public long Pulsed { get; private set; }
    /// <summary>Whether the latest pulse was a bang.</summary>
    public bool IsBang { get; private set; }
    /// <summary>It changes all the time.</summary>
    public bool IsSteady { get; private set; }
    /// <summary>When it stopped to change all the time. 0 if never.</summary>
    public long Stopped { get; private set; }
    public bool IsKnown => _isKnown;

    public void Take(object? value, ulong frame, long now)
    {
        if (frame == _frame && _isKnown) return; // in loops the first iteration counts, like in vvvv's tooltips
        _frame = frame;
        if (value is IChannel channel) value = channel.Object;
        IsNull = value == null;
        Count = value switch { null or string => -1, ISpread spread => spread.Count, ICollection collection => collection.Count, _ => -1 };
        var isNew = !_isKnown;
        var hasChanged = Remember(value);
        _isKnown = true;
        if (isNew) _since = now;
        if (isNew || !hasChanged || value is false) return; // the end of a bang is no news
        _rate = RateAt(now) + 1 / Memory;
        _rateTime = now;
        if (IsSteady) return;
        IsSteady = _rate > SteadyFrom;
        if (value is not true && Stopwatch.GetElapsedTime(_since, now).TotalSeconds < Settling) return;
        IsBang = value is true;
        Pulsed = now;
    }

    /// <summary>Call now and then. Notices when it stops to change. Returns true if it did just now.</summary>
    public bool Settle(long now)
    {
        if (!IsSteady || RateAt(now) > SteadyUntil) return false;
        IsSteady = false;
        Stopped = now;
        return true;
    }

    double RateAt(long now) => _rateTime == 0 ? 0 : _rate * Math.Exp(-Stopwatch.GetElapsedTime(_rateTime, now).TotalSeconds / Memory);

    /// <summary>Returns whether it is another value than before.</summary>
    bool Remember(object? value)
    {
        if (value is null or string or ValueType)
        {
            if (_identity == 0 && Equals(_latest, value)) return false;
            (_latest, _identity) = (value, 0);
            return true;
        }
        var identity = RuntimeHelpers.GetHashCode(value);
        if (identity == _identity) return false;
        _identity = identity;
        // Many nodes build a new spread each frame with the same slices in it
        if (value is ISpread { Count: > 0 and <= MostCompared } spread && spread.GetItem(0) is ValueType or string)
        {
            var now = new object?[((ISpread)value).Count];
            for (var i = 0; i < now.Length; i++) now[i] = ((ISpread)value).GetItem(i);
            var isSame = _latest is object?[] before && before.AsSpan().SequenceEqual(now);
            _latest = now;
            return !isSame;
        }
        _latest = null;
        return true;
    }
}
