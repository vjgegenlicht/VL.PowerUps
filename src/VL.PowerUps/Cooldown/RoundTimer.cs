using System.Globalization;
using VL.PowerUps.Core;

namespace VL.PowerUps.Cooldown;

enum Phase { Work, Break }

/// <summary>What happens on the patch when the work time is up.</summary>
enum Effect { Subtle, Mild, Forced, ForcedFun, Fun }

/// <summary>
/// The time, for work and for breaks. Like an egg timer: choosing a time starts it. When it's up, it counts how long ago that was
/// until someone starts the next one. It also runs while the window is closed, which costs one comparison per frame.
/// </summary>
sealed class RoundTimer
{
    static readonly int[] s_work = [5, 10, 15, 20, 25, 30, 45, 60], s_break = [3, 5, 10, 15, 20, 30];
    readonly int[] _index = [Load(Phase.Work, 4), Load(Phase.Break, 1)];
    DateTime _end; // by the clock, so it is right after the computer slept
    TimeSpan _left; // while it stands still

    public RoundTimer() => _left = Total;

    /// <summary>The minutes one can choose from.</summary>
    public static int[] StepsOf(Phase phase) => phase == Phase.Work ? s_work : s_break;
    static string KeyOf(Phase phase) => phase == Phase.Work ? "Cooldown.WorkMinutes" : "Cooldown.BreakMinutes";
    static int Load(Phase phase, int otherwise) =>
        int.TryParse(Settings.Get(KeyOf(phase)), CultureInfo.InvariantCulture, out var minutes) && Array.IndexOf(StepsOf(phase), minutes) is >= 0 and var index ? index : otherwise;

    public static Effect Effect => Enum.TryParse<Effect>(Options.BreakEffect.Value, true, out var effect) ? effect : Effect.Fun;
    /// <summary>The break starts on its own when the work time is up.</summary>
    public static bool IsAutomatic => Options.BreakStart.Value == "auto";

    public Phase Phase { get; private set; }
    public Phase Next => Phase == Phase.Work ? Phase.Break : Phase.Work;
    public bool IsRunning { get; private set; }
    /// <summary>The time is up, and nobody started the next one yet.</summary>
    public bool IsOver { get; private set; }
    /// <summary>Stands still in the middle.</summary>
    public bool IsPaused => !IsRunning && !IsOver && _left < Total;
    /// <summary>The effect for the break is due.</summary>
    public bool WantsShow { get; set; }

    public int IndexOf(Phase phase) => _index[(int)phase];
    public int MinutesOf(Phase phase) => StepsOf(phase)[IndexOf(phase)];
    public TimeSpan Total => TimeSpan.FromMinutes(MinutesOf(Phase));
    public TimeSpan Left => IsRunning ? _end - DateTime.UtcNow : _left;
    public TimeSpan Since => DateTime.UtcNow - _end;

    /// <summary>Returns true if the time is up right now.</summary>
    public bool Tick()
    {
        if (!IsRunning || DateTime.UtcNow < _end) return false;
        IsRunning = false;
        IsOver = true;
        _left = TimeSpan.Zero;
        // Long over when the computer woke up: nobody needs a break after a break
        var isLate = Since.TotalMinutes > 2;
        WantsShow = Phase == Phase.Work && !isLate;
        if (isLate) Stop();
        return !isLate;
    }

    /// <summary>Sets the time and starts it.</summary>
    public void Start(Phase phase, int index)
    {
        _index[(int)phase] = Math.Clamp(index, 0, StepsOf(phase).Length - 1);
        Settings.Set(KeyOf(phase), MinutesOf(phase).ToString(CultureInfo.InvariantCulture));
        Start(phase);
    }

    public void Start(Phase phase)
    {
        Phase = phase;
        Run(Total);
    }

    void Run(TimeSpan time)
    {
        IsOver = WantsShow = false;
        IsRunning = true;
        _end = DateTime.UtcNow + time;
    }

    /// <summary>The one button for everything: starts, pauses, goes on, or starts what comes next.</summary>
    public void Press()
    {
        if (IsRunning) (_left, IsRunning) = (Left, false);
        else if (IsOver) Start(Next);
        else Run(_left);
    }

    /// <summary>The full time again. Keeps running if it did, and if it was over there is another round of the same.</summary>
    public void Reset()
    {
        if (IsRunning || IsOver) Run(Total);
        else _left = Total;
    }

    /// <summary>Ready for the next work time.</summary>
    public void Stop()
    {
        IsRunning = IsOver = WantsShow = false;
        Phase = Phase.Work;
        _left = Total;
    }
}
