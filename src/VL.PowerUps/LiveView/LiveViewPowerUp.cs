using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using VL.Core.Import;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.LinkPortal;
using VL.Skia;

namespace VL.PowerUps.LiveView;

/// <summary>
/// X-ray for the active patch: shows on its links what is out of the ordinary right now. Hold the shortcut to look, tap it to keep it on.
/// While it is off it does nothing at all, and while it is on it only listens to what is visible, in the patch or on the Minimap.
/// </summary>
[ProcessNode(Name = "LiveView")]
public sealed class LiveViewPowerUp : IObserver<bool>, IDisposable
{
    const double IdleAfter = 0.4; // seconds without a call
    const double TapSeconds = 0.3; // pressed longer than that, it goes off with the key
    static readonly TimeSpan s_connectBudget = TimeSpan.FromMilliseconds(2);

    readonly PatchListener _listener = new();
    readonly LiveOverlay _overlay;
    IObservable<bool>? _toggle;
    IDisposable? _subscription;
    SkiaControl? _surface;
    ElementId? _canvas;
    Solution? _solution;
    RectangleF _area;
    long _nextLook, _nextPaint, _started, _pressed;
    int _news, _idle;
    bool _wasMoving, _isStill, _wasAside, _wasOn, _isWhole;

    public LiveViewPowerUp()
    {
        _overlay = new LiveOverlay(_listener) { IsIdle = IsIdle, IsAside = IsAside };
        LiveSwitch.Exists = true;
        LiveSwitch.Map = new LiveMap(_listener, IsIdle);
    }

    internal bool IsOn { get; private set; }
    internal PatchListener Listener => _listener;
    internal LiveOverlay Overlay => _overlay;

    /// <param name="toggle">Shows it as long as the key is held, or turns it on and off with a tap. Connect the On Execute output of a Command node.</param>
    public void Update(IObservable<bool>? toggle)
    {
        if (!ReferenceEquals(toggle, _toggle))
        {
            _toggle = toggle;
            _subscription?.Dispose();
            _subscription = toggle?.Subscribe(this);
        }
        if (!LiveSwitch.IsAvailable)
        {
            LiveSwitch.IsOn = false;
            _pressed = 0;
        }
        if (_pressed != 0 && !IsKeyDown) Release();
        if (IsOn != (LiveSwitch.IsOn || _pressed != 0 && !_wasOn)) Switch();
        if (IsOn) Tick();
    }

    void Tick()
    {
        if (ActivePatch.Current is not { } patch || patch.Control is not SkiaControl surface)
        {
            Attach(null);
            _listener.Stop();
            _canvas = null;
            return;
        }
        Attach(surface);
        var isAside = IsAside();
        if (isAside != _wasAside) _news--;
        _wasAside = isAside;
        var now = Stopwatch.GetTimestamp();
        _listener.Connect(s_connectBudget);
        if (now >= _nextLook)
        {
            _nextLook = now + Stopwatch.Frequency / 7;
            Look(patch, now);
        }
        if (now < _nextPaint || !_overlay.IsMoving && !_wasMoving && _news == _listener.News) return;
        // Drawing the patch again is what costs time. In a large one it happens less often, so patching stays smooth.
        _nextPaint = now + (long)(Math.Max(0.03, patch.DrawTime.TotalSeconds * 4) * Stopwatch.Frequency);
        _wasMoving = _overlay.IsMoving; // once more at the end, to remove the last trace
        _news = _listener.News;
        surface.Invalidate();
    }

    /// <summary>A few times a second: follows the view and the edits, and finds what doesn't run.</summary>
    void Look(ActivePatch patch, long now)
    {
        var area = patch.VisibleArea;
        var solution = VLSession.Instance?.CurrentSolution;
        var isOther = _canvas is not { } canvas || canvas != patch.Canvas.Identity;
        if (isOther || area != _area || LiveSwitch.IsOnMap != _isWhole || !ReferenceEquals(solution, _solution))
        {
            if (isOther) _started = now;
            (_canvas, _area, _solution, _isWhole) = (patch.Canvas.Identity, area, solution, LiveSwitch.IsOnMap);
            area.Inflate(40, 40);
            _listener.Follow(patch, area, _isWhole);
            _news--;
        }
        if (_listener.Settle(now)) _news--;
        _isStill = _listener.LastCall == 0 || Since(_listener.LastCall, now) > IdleAfter;
        var idle = 0;
        foreach (var box in _listener.Boxes)
            if (IsIdle(box.Probe)) idle++;
        var message = _isStill && Since(_started, now) > 0.7 ? "This patch doesn't run right now" : null;
        if (message == _overlay.Message && idle == _idle) return;
        (_overlay.Message, _idle) = (message, idle);
        _news--;
    }

    /// <summary>A link in the hand comes first: vvvv, the Minimap and Link Portal show where it can go.</summary>
    static bool IsAside() => PendingLink.Current != null || LinkPortalPowerUp.HasLink;

    /// <summary>The patch runs, but this node doesn't.</summary>
    bool IsIdle(PatchListener.Probe probe)
    {
        if (_isStill || probe.Hub != null || probe.Connected == 0) return false;
        // Compared to the other nodes, because vvvv pauses for a moment when it compiles
        return Since(probe.LastCall == 0 ? probe.Connected : probe.LastCall, _listener.LastCall) > IdleAfter;
    }

    static double Since(long time, long now) => Stopwatch.GetElapsedTime(time, now).TotalSeconds;

    /// <summary>Draws on this patch from now on, and on no other.</summary>
    void Attach(SkiaControl? surface)
    {
        if (surface == _surface) return;
        if (_surface != null) _surface.OnRender -= _overlay.Render;
        if (_surface is { IsDisposed: false }) _surface.Invalidate();
        _surface = surface;
        _nextLook = 0;
        if (_surface != null) _surface.OnRender += _overlay.Render;
    }

    void Switch()
    {
        IsOn = !IsOn;
        _canvas = null;
        _nextLook = 0;
        _overlay.Message = null;
        if (IsOn) return;
        Attach(null);
        _listener.Stop();
    }

    /// <summary>The command was called: by the key, which repeats as long as it is held, or from the menu.</summary>
    public void OnNext(bool value)
    {
        if (_pressed != 0 || !LiveSwitch.IsAvailable) return;
        _wasOn = LiveSwitch.IsOn;
        if (IsKeyDown) _pressed = Stopwatch.GetTimestamp();
        if (_wasOn || _pressed == 0) LiveSwitch.IsOn = !_wasOn;
    }

    void Release()
    {
        if (!_wasOn && Since(_pressed, Stopwatch.GetTimestamp()) < TapSeconds) LiveSwitch.IsOn = true;
        _pressed = 0;
    }

    static bool IsKeyDown => KeyShortcut.Get("Open.Live View") is { Keys: not Keys.None } shortcut && GetAsyncKeyState((int)(shortcut.Keys & Keys.KeyCode)) < 0;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    public void OnError(Exception error) { }
    public void OnCompleted() { }

    public void Dispose()
    {
        _subscription?.Dispose();
        LiveSwitch.Exists = LiveSwitch.IsOn = false;
        if (IsOn) Switch();
        _overlay.Dispose();
        LiveSwitch.Map?.Dispose();
        LiveSwitch.Map = null;
    }
}
