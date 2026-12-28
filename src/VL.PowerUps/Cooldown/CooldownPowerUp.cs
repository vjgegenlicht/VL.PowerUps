using System.Runtime.InteropServices;
using Stride.Core.Mathematics;
using VL.Core;
using VL.Core.Import;
using VL.HDE;
using VL.PowerUps.Core;

namespace VL.PowerUps.Cooldown;

/// <summary>
/// A timer for work and breaks. One chooses each time by hand, and choosing starts it. When the work time is up, something happens on the
/// patch, from a glowing edge to nodes that tell jokes. It is only a picture, the patch behind it isn't touched.
/// </summary>
[ProcessNode(Name = "Cooldown")]
public sealed class CooldownPowerUp : PowerUp<CooldownWindow>
{
    readonly RoundTimer _timer = new();
    readonly Show _show = new();
    readonly Nudge _nudge;
    long _calmSince;
    uint _lastInput;
    int _skips;
    bool _isReal, _isForced; // the show is not only a preview; it follows to other tabs

    public CooldownPowerUp(NodeContext nodeContext) : base(nodeContext, "PowerUps.Cooldown", PowerUpInfo.Cooldown) => _nudge = new(_timer.Press);

    protected override CooldownWindow CreateWindow(WindowContext context) => new(context, new Int2(240, 240), _timer, Preview);

    /// <param name="toggle">Opens or closes the window. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle)
    {
        if (!IsOn)
        {
            _timer.Stop();
            _show.Stop();
            _nudge.Stop();
            _show.WasSkipped = null;
            _isReal = _isForced = false;
            UpdateCore(toggle);
            return;
        }
        // The end of the break is never loud. If something is on the patch anyway, that says it.
        if (_timer.Tick() && _timer.Phase == Phase.Break && !_show.IsOn) _nudge.Start(RoundTimer.Effect == Effect.Mild, News);
        if (_timer.WantsShow) Announce();
        _show.Tick();
        _nudge.Tick();
        if (_show.WasSkipped is { } wasSkipped)
        {
            _show.WasSkipped = null;
            if (_isReal && wasSkipped)
            {
                // Who wants the patch back at once is busy
                if (_isForced) _timer.Stop();
                else _skips = 1;
                _isForced = false;
            }
            _isReal = false;
        }
        // Another tab is no way around it
        if (_isForced && !_show.IsOn)
        {
            if (News().Stand == Stand.Running) _isReal = _show.Start(true, RoundTimer.Effect != Effect.Forced, News);
            else _isForced = false;
        }
        UpdateCore(toggle);
    }

    BreakNews News() => BreakNews.Of(_timer);

    void Announce()
    {
        var isAutomatic = RoundTimer.IsAutomatic;
        var effect = RoundTimer.Effect;
        // It waits until vvvv is in front again. Who was somewhere else for long gets no surprise when they come back.
        if (_skips > 0 && effect == Effect.Fun || _timer.Since.TotalMinutes > 5) effect = Effect.Subtle;
        if (effect is Effect.Fun or Effect.Forced or Effect.ForcedFun ? !IsCalm() : Control.MouseButtons != MouseButtons.None || PendingLink.Current != null || Form.ActiveForm == null) return;
        _skips = 0;
        _timer.WantsShow = false;
        if (effect is Effect.Subtle or Effect.Mild)
        {
            if (isAutomatic) _timer.Start(Phase.Break);
            _nudge.Start(effect == Effect.Mild, News);
        }
        else
        {
            _isForced = effect is Effect.Forced or Effect.ForcedFun;
            // Who can't get to the timer can't start the break by hand
            if (_isForced || isAutomatic) _timer.Start(Phase.Break);
            _isReal = _show.Start(_isForced, effect != Effect.Forced, News);
        }
    }

    /// <summary>Never in the middle of something: two seconds without mouse and keyboard, and vvvv is in front.</summary>
    bool IsCalm()
    {
        var input = new LastInput { Size = 8 };
        GetLastInputInfo(ref input);
        var now = Environment.TickCount64;
        if (input.Time != _lastInput || _calmSince == 0) (_lastInput, _calmSince) = (input.Time, now);
        if (now - _calmSince < 2000 || Control.MouseButtons != MouseButtons.None || PendingLink.Current != null || Form.ActiveForm == null) return false;
        _calmSince = 0;
        return true;
    }

    /// <summary>Shows the chosen effect without touching the time.</summary>
    void Preview()
    {
        if (_show.IsOn) return;
        var effect = RoundTimer.Effect;
        var end = DateTime.UtcNow.AddSeconds(effect is Effect.Forced or Effect.ForcedFun ? 15 : effect == Effect.Mild ? 10 : 60 * _timer.MinutesOf(Phase.Break));
        BreakNews Sample()
        {
            var left = end - DateTime.UtcNow;
            return new(left > TimeSpan.Zero ? Stand.Running : effect == Effect.Mild ? Stand.Gone : Stand.Over, left, _timer.MinutesOf(Phase.Work), _timer.MinutesOf(Phase.Break));
        }
        if (effect is Effect.Subtle or Effect.Mild) _nudge.Start(effect == Effect.Mild, Sample);
        else _show.Start(effect is Effect.Forced or Effect.ForcedFun, effect != Effect.Forced, Sample);
    }

    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);

    public override void Dispose()
    {
        _show.Dispose();
        _nudge.Dispose();
        base.Dispose();
    }
}
