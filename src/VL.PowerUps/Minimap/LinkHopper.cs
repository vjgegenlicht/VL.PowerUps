using System.Runtime.InteropServices;
using SkiaSharp;
using VL.Core.View;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>A map of the patch on which one can aim too.</summary>
public interface ILinkMap
{
    /// <summary>Where the mouse gets its messages, or null while it isn't visible.</summary>
    Control? Surface { get; }
    /// <summary>Returns false if there is something else than the map at that point.</summary>
    /// <param name="point">In pixels of the surface.</param>
    /// <param name="pixel">How large a pixel of the map is in the patch.</param>
    bool TryAim(Point point, out SKPoint place, out float pixel);
}

/// <summary>
/// While a link hangs on the mouse, shortcuts carry it from one matching pin to the next and connect it. By default these are the arrow keys.
/// The mouse travels along, and everything else is left to vvvv: it snaps the link, shows the preview and connects,
/// exactly as if the user had moved and clicked the mouse. As long as no link is drawn, this costs two property reads per frame.
/// <para>
/// While the keys for aiming are held, the link snaps to the pin closest to the mouse in the direction it is dragged to. Then the mouse stays with
/// the user, and vvvv only gets told that it is at the pin. The view doesn't move, so that the direction means the same all the time.
/// With the mouse on the map it is simply the pin closest to it.
/// </para>
/// </summary>
public sealed class LinkHopper : IMessageFilter, IDisposable
{
    /// <summary>A pin that accepts the link.</summary>
    /// <param name="IsFree">False if connecting would replace a link.</param>
    public readonly record struct Target(IConnectable Pin, SKPoint Position, bool IsFree);

    readonly List<Target> _targets = new();
    readonly List<IConnectable> _known = new(); // vvvv's list as it was when _targets was made
    PendingLink? _link;
    ActivePatch _patch;
    IConnectable? _candidate, _goal;
    PointF _startCenter;
    Point _startMouse;
    int _last = -1, _tries;
    bool _connect, _jumped, _escaped;

    Point? _mouse; // where the user has it, in pixels of the patch editor
    readonly List<(float Score, int Index)> _aimed = new(); // what lies in the direction, the best first
    SKPoint? _stepped; // where the mouse was when the user stepped on to another pin
    (SKPoint Place, float Pixel)? _onMap; // where the user has it, if that is on the map
    bool _left; // vvvv wasn't told yet that the mouse left the patch
    bool _pressed; // the click began while aiming
    bool _dragged; // the button was released, vvvv gets to know when the link is there
    const float MaxAngle = MathF.PI / 3, // further off isn't "in this direction"
        DeadZone = 10, // in pixels: too close to the start to be a direction
        KeepDistance = 14; // after a step, the hand may shake that much
    /// <summary>How far from the edge of the view the arrows are, in pixels.</summary>
    public const float EdgeInset = 16;

    public ILinkMap? Map { get; set; }
    /// <summary>Changes whenever there is something new to show.</summary>
    public int Version { get; private set; }
    /// <summary>All matching pins in the order of the jumps: the closest one first. Empty if no link is drawn.</summary>
    public IReadOnlyList<Target> Targets => _targets;
    /// <summary>The target the link is snapped to, or -1.</summary>
    public int Current { get; private set; } = -1;
    public bool IsActive => _link != null;
    /// <summary>The direction of the mouse chooses the pin.</summary>
    public bool IsAiming { get; private set; }
    /// <summary>Half of the beam that shows the direction. Pins in there are the most likely ones.</summary>
    public const float BeamAngle = MathF.PI / 14;
    /// <summary>The direction of the mouse while aiming. Null if it is too close to the start.</summary>
    public float? Direction { get; private set; }
    /// <summary>Where the mouse is while aiming, in patch coordinates.</summary>
    public SKPoint Aim { get; private set; }
    public bool IsInBeam(int target) => Direction is { } direction && Off(target, direction) <= BeamAngle;
    /// <summary>The patch editor in which the link is drawn.</summary>
    public VL.Skia.SkiaControl? Surface => _link == null ? null : _patch.Control as VL.Skia.SkiaControl;
    /// <summary>Where the link starts, in patch coordinates.</summary>
    public SKPoint Start { get; private set; }

    /// <summary>Call each frame.</summary>
    public void Tick()
    {
        var link = PendingLink.Current;
        if (link?.Handler != _link?.Handler)
        {
            if (_link != null) End();
            if (link != null && ActivePatch.Current is { } patch) Begin(link.Value, patch);
        }
        if (_link is not { } current) return;

        if (!CollectionsMarshal.AsSpan(current.Targets).SequenceEqual(CollectionsMarshal.AsSpan(_known))) FindTargets(current);
        if (_candidate != current.Candidate)
        {
            _candidate = current.Candidate;
            Current = IndexOf(_candidate);
            Version++;
        }
        if (IsAiming != MinimapShortcuts.Aim.IsHeld) SwitchAim();
        if (_goal != null) Arrive(current);
    }

    void Begin(PendingLink link, ActivePatch patch)
    {
        _link = link;
        _patch = patch;
        var area = patch.VisibleArea;
        _startCenter = new PointF(area.X + area.Width / 2, area.Y + area.Height / 2);
        _startMouse = Cursor.Position;
        Start = ToPoint(link.Start.Center);
        Application.AddMessageFilter(this); // only now: at any other time the keys belong to vvvv
    }

    void End()
    {
        Application.RemoveMessageFilter(this);
        TellLeave();
        // Cancelled: back to where the journey began
        if (_escaped && _jumped && ActivePatch.Current?.View == _patch.View)
        {
            _patch.CenterOn(_startCenter);
            Cursor.Position = _startMouse;
        }
        _link = null;
        _patch = default;
        _candidate = _goal = null;
        _targets.Clear();
        _known.Clear();
        Current = _last = -1;
        _connect = _jumped = _escaped = _pressed = _dragged = IsAiming = false;
        _mouse = null;
        _onMap = null;
        _stepped = null;
        Direction = null;
        _aimed.Clear();
        Version++;
    }

    void FindTargets(PendingLink link)
    {
        _known.Clear();
        _known.AddRange(link.Targets);
        _targets.Clear();
        var up = link.IsUpwards;
        foreach (var pin in _known)
            _targets.Add(new Target(pin, ToPoint(pin.GetLinkAnchorPosition(asSource: up)), up || !pin.IsSink || !pin.DataHub.IncomingLinks.Any(l => !l.IsReference)));
        // Strictly the next one: what one sees is what one expects
        _targets.Sort((a, b) => SKPoint.DistanceSquared(a.Position, Start).CompareTo(SKPoint.DistanceSquared(b.Position, Start)));
        _candidate = link.Candidate;
        Current = IndexOf(_candidate);
        _last = -1;
        _aimed.Clear();
        if (IsAiming) TakeAim();
        Version++;
    }

    int IndexOf(IConnectable? pin) => pin == null ? -1 : _targets.FindIndex(t => t.Pin == pin);

    void SwitchAim()
    {
        if (IsAiming && _connect) return; // the click counts, even if the keys are up a moment later
        IsAiming = !IsAiming;
        _goal = null;
        _stepped = null;
        Direction = null;
        _connect = false;
        _last = -1;
        Version++;
        if (IsAiming)
        {
            // Ctrl and Shift mean something else for vvvv, so for the time being it thinks that they are up
            var keys = MinimapShortcuts.Aim.Keys;
            if (keys.HasFlag(Keys.Shift)) Send(WM_KEYUP, (nint)Keys.ShiftKey, Released);
            if (keys.HasFlag(Keys.Control)) Send(WM_KEYUP, (nint)Keys.ControlKey, Released);
            _onMap = FindOnMap(Cursor.Position);
            TakeAim();
        }
        else
        {
            _onMap = null;
            Send(WM_MOUSEMOVE, 0, Mouse); // the link is back at the mouse
            TellLeave();
        }
    }

    /// <summary>Whether the mouse is on the map. While a button is down, the patch editor gets all moves, wherever the mouse is.</summary>
    (SKPoint, float)? FindOnMap(Point screen)
    {
        if (Map is not { Surface: { } surface } map || WindowFromPoint(screen) != surface.Handle) return null;
        return map.TryAim(surface.PointToClient(screen), out var place, out var pixel) ? (place, pixel) : null;
    }

    void TellLeave()
    {
        if (!_left) return;
        _left = false;
        if (_patch.Control is { IsDisposed: false } control && !control.ClientRectangle.Contains(control.PointToClient(Cursor.Position))) SendMessage(control.Handle, WM_MOUSELEAVE, 0, 0);
    }

    Point Mouse => _mouse ?? _patch.Control.PointToClient(Cursor.Position);

    /// <summary>
    /// Snaps the link to the pin that is closest to the mouse, among those in its direction. One outside of the view counts as being
    /// at the edge, where its arrow is. So moving the mouse there takes it, also if other pins lie in between.
    /// On the map all of them can be pointed at, so there the direction doesn't matter.
    /// </summary>
    void TakeAim()
    {
        SKPoint aim;
        float pixel; // in patch coordinates
        if (_onMap is { } onMap) (aim, pixel) = onMap;
        else
        {
            var mouse = _patch.ToPatch(Mouse);
            (aim, pixel) = (new SKPoint(mouse.X, mouse.Y), 1 / _patch.View.ZoomFactor);
        }
        float? shown = SKPoint.Distance(aim, Start) >= DeadZone * pixel ? MathF.Atan2(aim.Y - Start.Y, aim.X - Start.X) : null;
        if (shown != Direction || aim != Aim)
        {
            (Direction, Aim) = (shown, aim);
            Version++;
        }
        if (_stepped is { } stepped && SKPoint.Distance(aim, stepped) < KeepDistance * pixel) return;
        _stepped = null;
        _aimed.Clear();
        if (_onMap != null)
        {
            for (var i = 0; i < _targets.Count; i++)
                if (_targets[i].Position != Start) _aimed.Add((SKPoint.Distance(aim, _targets[i].Position), i));
            _aimed.Sort();
        }
        else if (shown is { } direction)
        {
            var area = _patch.VisibleArea;
            var view = SKRect.Create(area.X, area.Y, area.Width, area.Height);
            for (var i = 0; i < _targets.Count; i++)
            {
                var place = _targets[i].Position;
                if (place == Start || Off(i, direction) > MaxAngle) continue;
                var seen = view.Contains(place) ? place : EdgeOf(place, Start, view, EdgeInset * pixel);
                // Of several behind the same place at the edge, the closest one
                _aimed.Add((SKPoint.Distance(aim, seen) + Math.Min(0.02f * SKPoint.Distance(seen, place), 20 * pixel), i));
            }
            _aimed.Sort();
        }
        if (_aimed.Count == 0)
        {
            _goal = null;
            _last = -1;
            Send(WM_MOUSEMOVE, 0, Mouse);
            return;
        }
        // Between two pins it doesn't flicker
        var best = _aimed[0];
        var last = _last >= 0 ? _aimed.FindIndex(a => a.Index == _last) : -1;
        if (last > 0 && _aimed[last].Score < 1.1f * best.Score + 2 * pixel) best = _aimed[last];
        AimAt(best.Index);
    }

    /// <summary>Where the way from the start to a place outside of the view leaves it. Any coordinates, as long as all are the same.</summary>
    /// <param name="inset">How far from the edge.</param>
    public static SKPoint EdgeOf(SKPoint place, SKPoint start, SKRect view, float inset)
    {
        inset = Math.Min(inset, Math.Min(view.Width, view.Height) / 2.1f);
        var area = SKRect.Inflate(view, -inset, -inset);
        // If one scrolled away from the start, the direction from the middle of the view is the one that helps
        var from = area.Contains(start) ? start : new SKPoint(area.MidX, area.MidY);
        var way = place - from;
        var t = 1f;
        if (way.X > 0) t = Math.Min(t, (area.Right - from.X) / way.X);
        if (way.X < 0) t = Math.Min(t, (area.Left - from.X) / way.X);
        if (way.Y > 0) t = Math.Min(t, (area.Bottom - from.Y) / way.Y);
        if (way.Y < 0) t = Math.Min(t, (area.Top - from.Y) / way.Y);
        return new SKPoint(from.X + way.X * t, from.Y + way.Y * t);
    }

    /// <summary>How far a pin is off the direction.</summary>
    float Off(int target, float direction)
    {
        var way = _targets[target].Position - Start;
        return MathF.Abs(MathF.IEEERemainder(MathF.Atan2(way.Y, way.X) - direction, MathF.Tau));
    }

    void AimAt(int target)
    {
        if (target == _last && (_goal != null || Current == target)) return;
        _last = target;
        _goal = _targets[target].Pin;
        _connect = false;
        _tries = 0;
        MoveMouse(_targets[target].Position);
    }

    /// <summary>The next one in the same direction, further away from the mouse.</summary>
    void StepAim(int step)
    {
        if (_aimed.Count == 0) return;
        _stepped = Aim;
        var at = _aimed.FindIndex(a => a.Index == _last);
        AimAt(_aimed[Math.Clamp(at + step, 0, _aimed.Count - 1)].Index);
    }

    void Jump(int step)
    {
        if (_targets.Count == 0) return;
        if (IsAiming)
        {
            StepAim(step);
            return;
        }
        // Several quick jumps may come before the link arrived. If the user moved the mouse to a pin, go on from there.
        var from = _goal != null || Current < 0 ? _last : Current;
        _last = from < 0 ? (step > 0 ? 0 : _targets.Count - 1) : (from + step + _targets.Count) % _targets.Count;
        _goal = _targets[_last].Pin;
        _connect = false;
        _jumped = true;
        _tries = 0;
        _patch.BringIntoView(new PointF(_targets[_last].Position.X, _targets[_last].Position.Y));
        MoveMouse(_targets[_last].Position);
    }

    /// <summary>vvvv takes at most one mouse move every 17 ms and drops the others, so look whether the link got there.</summary>
    void Arrive(PendingLink link)
    {
        if (link.Candidate == _goal)
        {
            _goal = null;
            if (_connect) Connect();
        }
        else if (++_tries <= 5) MoveMouse(_targets[_last].Position);
        else // something else is in the way, for example a pin on top of this one
        {
            _goal = null;
            _connect = false;
            if (_dragged) Send(WM_LBUTTONUP, 0, Mouse); // what the user did, at last
            _dragged = false;
        }
    }

    void Connect()
    {
        if (_goal != null)
        {
            _connect = true; // as soon as it is there
            return;
        }
        if (Current < 0) return; // never connect to something the user doesn't see highlighted
        var place = ToClient(_targets[Current].Position);
        _connect = false;
        // The user let go of the button already, but vvvv doesn't know that yet
        if (_dragged)
        {
            _dragged = false;
            Send(WM_LBUTTONUP, 0, place);
            return;
        }
        // A link that is dragged ends with the release of the button, one that hangs on the mouse with a click
        if (!Control.MouseButtons.HasFlag(MouseButtons.Left)) Send(WM_LBUTTONDOWN, 1, place);
        Send(WM_LBUTTONUP, 0, place);
    }

    void MoveMouse(SKPoint place)
    {
        var client = ToClient(place);
        // The map reaches further than the numbers in a mouse message
        if (_onMap != null && (Math.Abs(client.X) > short.MaxValue || Math.Abs(client.Y) > short.MaxValue))
        {
            _patch.BringIntoView(new PointF(place.X, place.Y));
            client = ToClient(place);
        }
        if (!IsAiming)
        {
            Cursor.Position = _patch.Control.PointToScreen(client);
        }
        Send(WM_MOUSEMOVE, 0, client);
    }

    Point ToClient(SKPoint place) => _patch.ToClient(new PointF(place.X, place.Y));

    static SKPoint ToPoint(PointF p) => new(p.X, p.Y);

    /// <summary>Sees the keys before vvvv does, but only while a link is drawn.</summary>
    public bool PreFilterMessage(ref Message m)
    {
        if (_link == null) return false;
        if (m.HWnd != _patch.Control.Handle)
            return m.Msg is WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_LBUTTONUP or WM_LBUTTONDBLCLK && m.HWnd == Map?.Surface?.Handle && SeeMap(m);
        if (m.Msg == WM_MOUSELEAVE && IsAiming)
        {
            _left = true; // the link stays at its pin while the mouse is on the way to the map
            return true;
        }
        if (m.Msg is WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_LBUTTONUP) return SeeMouse(m);
        if (MinimapShortcuts.KeyOf(m, out var isDown) is not { } keys) return false;
        // The link may be gone since the last frame
        if (PendingLink.Current?.Handler != _link.Value.Handler) return false;
        if (IsAiming != MinimapShortcuts.Aim.IsHeld) SwitchAim();
        if (IsAiming)
        {
            if (isDown && (keys & Keys.KeyCode) is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) return true; // they repeat
            keys &= ~MinimapShortcuts.Aim.Keys;
        }
        // Alt may still be down from the shortcut that was used last
        if (Is(MinimapShortcuts.NextPin)) { if (isDown) Jump(1); return true; }
        if (Is(MinimapShortcuts.PreviousPin)) { if (isDown) Jump(-1); return true; }
        if (Is(MinimapShortcuts.Connect)) { if (isDown) Connect(); return true; }
        if (keys == Keys.Escape) _escaped |= isDown; // vvvv cancels the link
        return false;

        bool Is(KeyShortcut shortcut) => shortcut.Is(keys) || shortcut.Is(keys & ~Keys.Alt);
    }

    /// <summary>While aiming, vvvv must not see where the mouse really is.</summary>
    bool SeeMouse(in Message m)
    {
        _mouse = new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF));
        if (PendingLink.Current?.Handler != _link!.Value.Handler) return false;
        if (IsAiming != MinimapShortcuts.Aim.IsHeld) SwitchAim();
        if (!IsAiming) return false;
        if (m.Msg == WM_MOUSEMOVE)
        {
            _onMap = _patch.Control.ClientRectangle.Contains(_mouse.Value) ? null : FindOnMap(_patch.Control.PointToScreen(_mouse.Value));
            if (_onMap == null) _left = false;
            TakeAim();
            return true;
        }
        if (_last < 0) return false; // nothing there, so it is an ordinary click
        if (m.Msg == WM_LBUTTONDOWN)
        {
            _pressed = true;
            return true;
        }
        _dragged = !_pressed;
        _pressed = false;
        Connect();
        return true;
    }

    /// <summary>The mouse is on the map. Without the keys it does there what it always does.</summary>
    bool SeeMap(in Message m)
    {
        if (PendingLink.Current?.Handler != _link!.Value.Handler) return false;
        if (IsAiming != MinimapShortcuts.Aim.IsHeld) SwitchAim();
        var wasPressed = _pressed;
        if (m.Msg == WM_LBUTTONUP) _pressed = false;
        if (!IsAiming) return false;
        if (m.Msg == WM_LBUTTONUP && !wasPressed) return false; // began before the keys were held
        var isOnMap = Map!.TryAim(new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF)), out var place, out var pixel);
        if (!isOnMap) return wasPressed; // a button
        _onMap = (place, pixel);
        TakeAim();
        if (m.Msg is WM_LBUTTONDOWN or WM_LBUTTONDBLCLK) _pressed = true;
        else if (m.Msg == WM_LBUTTONUP && _last >= 0) Connect();
        return true;
    }

    const int WM_LBUTTONDBLCLK = 0x203, WM_MOUSELEAVE = 0x2A3;
    const int WM_KEYUP = 0x101, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202;

    static readonly nint Released = unchecked((nint)0xC0000001);

    void Send(int message, nint keys, Point place) => Send(message, keys, (nint)((place.Y << 16) | (place.X & 0xFFFF)));

    void Send(int message, nint keys, nint details)
    {
        if (!IsAiming)
        {
            SendMessage(_patch.Control.Handle, message, keys, details);
            return;
        }
        // This doesn't touch the keyboard, only what this thread believes about it, and only until vvvv handled the message
        var state = new byte[256];
        GetKeyboardState(state);
        var released = (byte[])state.Clone();
        foreach (var key in s_modifiers) released[(int)key] = 0;
        SetKeyboardState(released);
        try
        {
            SendMessage(_patch.Control.Handle, message, keys, details);
        }
        finally
        {
            SetKeyboardState(state);
        }
    }

    static readonly Keys[] s_modifiers = [Keys.ShiftKey, Keys.LShiftKey, Keys.RShiftKey, Keys.ControlKey, Keys.LControlKey, Keys.RControlKey, Keys.Menu, Keys.LMenu, Keys.RMenu];

    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint w, nint l);

    public void Dispose()
    {
        if (_link != null) End();
    }
}
