using SkiaSharp;

namespace VL.PowerUps.Core;

/// <summary>
/// Everything one can click, without the mouse: the arrow keys or WASD go from one place to the next, Enter or E clicks, F opens the menu, Q or Escape leads back to the patch.
/// A window only has to tell its places. Until a key is pressed in it, this does nothing.
/// </summary>
public abstract partial class PowerUpWindow
{
    /// <param name="Area">In the pixels of the window.</param>
    protected readonly record struct ClickPlace(SKRect Area, object Target);

    /// <summary>What can be clicked, as it was drawn the last time. What lies on something else comes later.</summary>
    protected virtual IEnumerable<ClickPlace> ClickPlaces => [];
    /// <summary>The parts that can be scrolled, in pixels. Filled while drawing.</summary>
    protected List<SKRect> Scrolled { get; } = [];
    /// <summary>Where it starts, or null for the first place.</summary>
    protected virtual object? StartPlace => null;
    /// <summary>Buttons on top of something else are left out. Then the window has keys for them.</summary>
    protected virtual bool SkipsInner => false;
    /// <summary>What F1 says about the keys only this window has, one per line.</summary>
    protected virtual string OwnKeys => "";

    /// <summary>As if the mouse was there. Null: it left.</summary>
    protected virtual void PointAt(object? target) { }
    protected virtual void Press(object target, Point at) { }
    protected virtual void OpenMenu(object? target, Point at) { }
    /// <param name="by">In pixels, positive is down.</param>
    protected virtual void ScrollBy(SKPoint at, float by) { }
    /// <summary>What the tooltip says about the current place.</summary>
    protected virtual string? Hint => null;
    /// <summary>Keys only this window has. Comes before all others.</summary>
    /// <param name="isByKeys">Whether the user works in here with the keyboard. Otherwise the keys are most likely meant for the patch.</param>
    protected virtual bool PressKey(Keys keys, bool isByKeys) => false;

    /// <summary>False for a window that has its own way with the keyboard.</summary>
    protected virtual bool TakesKeys => true;

    protected bool IsByKeys { get; private set; }

    object? _place;
    SKRect _placeArea;
    Point? _lastMouse;
    Keys _down; // only what was pressed in here may repeat
    ToolTip? _keyTip;
    System.Windows.Forms.Timer? _tipTimer;

    /// <summary>The keyboard goes into the window.</summary>
    public void Begin()
    {
        Activate();
        if (DockState == WeifenLuo.WinFormsUI.Docking.DockState.Float) Pane?.FloatWindow?.BringToFront();
        Surface.Focus();
        _down = Keys.None;
        Start();
    }

    void Start()
    {
        IsByKeys = true;
        Look();
        Surface.Refresh(); // the places are known after that
        var places = ShownPlaces();
        var start = StartPlace ?? _place;
        var index = start == null ? -1 : places.FindIndex(p => p.Target.Equals(start));
        if (places.Count > 0) Select(places[Math.Max(0, index)]);
    }

    /// <summary>The mouse has it again, or another window.</summary>
    void EndKeys()
    {
        if (!IsByKeys) return;
        IsByKeys = false;
        HideTip();
        PointAt(null);
        Look();
        Repaint();
    }

    void OnMouse(Point at)
    {
        var isMoved = _lastMouse is { } last && last != at; // Windows also sends it when only the window changed
        _lastMouse = at;
        if (isMoved) EndKeys();
    }

    /// <summary>Does something that may open another patch, and stays in this window.</summary>
    protected void Stay(System.Action action)
    {
        if (IsByKeys) _staysUntil = Environment.TickCount64 + 800; // vvvv shows it a moment later
        action();
        if (IsByKeys && !Surface.Focused) BeginInvoke(Return);
    }
    long _staysUntil;

    void OnLostFocus()
    {
        if (IsByKeys && Environment.TickCount64 < _staysUntil) BeginInvoke(Return);
        else EndKeys();
    }

    void Return()
    {
        if (!Visible || IsDisposed || Surface.Focused) return;
        Activate();
        Surface.Focus();
        Repaint();
    }

    bool PressAnyKey(Keys keys, bool isRepeated)
    {
        if (!TakesKeys) return false;
        if (!isRepeated) _down = keys;
        else if (_down != keys) return IsByKeys; // held since before the window was there
        if (PressKey(keys, IsByKeys)) return true;
        switch (keys)
        {
            case Keys.Up or Keys.W: MoveTo(0, -1); return true;
            case Keys.Down or Keys.S: MoveTo(0, 1); return true;
            case Keys.Left or Keys.A: MoveTo(-1, 0); return true;
            case Keys.Right or Keys.D: MoveTo(1, 0); return true;
            case Keys.Tab: Cycle(1); return true;
            case Keys.Tab | Keys.Shift: Cycle(-1); return true;
        }
        if (!IsByKeys) return false;
        switch (keys)
        {
            case Keys.PageUp: Page(-0.8f); return true;
            case Keys.PageDown: Page(0.8f); return true;
            case Keys.Home: Page(-10000); return true;
            case Keys.End: Page(10000); return true;
        }
        if (isRepeated) return IsPlain(keys);
        switch (keys)
        {
            case Keys.Return or Keys.Space or Keys.E:
                if (_place is { } target) Press(target, PressPoint);
                return true;
            case Keys.F or Keys.Apps or Keys.F10 | Keys.Shift:
                HideTip();
                OpenMenu(_place, PressPoint);
                return true;
            case Keys.Q: BackToPatch(); return true;
            case Keys.F1:
                ShowTip("Arrows or WASD: move\nEnter or E: click\nF: menu\nQ or Esc: back to the patch" + (OwnKeys.Length > 0 ? "\n\n" + OwnKeys : ""), 10000);
                return true;
        }
        return IsPlain(keys); // Delete and the like would do something in the patch

        static bool IsPlain(Keys keys) => (keys & (Keys.Control | Keys.Alt)) == 0 && (keys & Keys.KeyCode) is not (>= Keys.F1 and <= Keys.F24);
    }

    Point PressPoint => _place == null ? new Point(8, 8) : new Point((int)Math.Min(_placeArea.Left + 16, _placeArea.MidX), (int)_placeArea.Bottom - 2);

    List<ClickPlace> ShownPlaces()
    {
        var places = ClickPlaces.ToList();
        if (SkipsInner) places = places.Where((p, i) => !places.Take(i).Any(o => IsIn(p.Area, o.Area))).ToList();
        return places;
    }

    static bool IsIn(SKRect inner, SKRect outer) => inner != outer && inner.Left >= outer.Left - 1 && inner.Right <= outer.Right + 1 && inner.Top >= outer.Top - 1 && inner.Bottom <= outer.Bottom + 1;

    void MoveTo(int x, int y)
    {
        if (!IsByKeys || _place == null)
        {
            Start();
            return;
        }
        Find();
        if (y != 0 && Scrolled.Find(a => a.Contains(_placeArea.MidX, Math.Clamp(_placeArea.MidY, a.Top + 1, a.Bottom - 1))) is { Height: > 0 } part)
        {
            // What comes next should be seen completely
            var ahead = Math.Min(_placeArea.Height * 1.3f, part.Height / 2);
            var missing = y > 0 ? _placeArea.Bottom + ahead - part.Bottom : part.Top - _placeArea.Top + ahead;
            if (missing > 0)
            {
                ScrollBy(new(_placeArea.MidX, part.MidY), y * missing);
                Surface.Refresh();
                Find();
            }
        }
        var (from, best, least) = (_placeArea, default(ClickPlace?), float.MaxValue);
        foreach (var place in ShownPlaces())
        {
            var area = place.Area;
            if (place.Target.Equals(_place)) continue;
            if (y != 0 && (IsIn(area, from) || IsIn(from, area))) continue;
            var (dx, dy) = (area.MidX - from.MidX, area.MidY - from.MidY);
            var way = x != 0 ? dx * x : dy * y;
            if (way < 2) continue;
            var (gapX, gapY) = (Math.Max(0, Math.Max(area.Left - from.Right, from.Left - area.Right)), Math.Max(0, Math.Max(area.Top - from.Bottom, from.Top - area.Bottom)));
            // Straight on first
            var distance = x != 0 ? way + gapY * 4 + Math.Abs(dy) * 0.5f : way + gapX * 3 + Math.Abs(dx) * 0.1f;
            if (x != 0 && gapY > 0) distance += 10000;
            if (distance < least) (best, least) = (place, distance);
        }
        if (best is { } next) Select(next);
        else if (y != 0) ScrollBy(new(from.MidX, from.MidY), y * LogicalToDeviceUnits(60));
    }

    void Cycle(int step)
    {
        var places = ShownPlaces();
        if (!IsByKeys || _place == null || places.Count == 0)
        {
            Start();
            return;
        }
        var index = places.FindIndex(p => p.Target.Equals(_place));
        Select(places[(index + step + places.Count) % places.Count]);
    }

    void Page(float by)
    {
        var part = Scrolled.Find(a => a.Contains(_placeArea.MidX, Math.Clamp(_placeArea.MidY, a.Top + 1, a.Bottom - 1)));
        if (part.Height <= 0) return;
        ScrollBy(new(_placeArea.MidX, part.MidY), Math.Clamp(by * part.Height, -1_000_000, 1_000_000));
        Surface.Refresh();
        Surface.Refresh(); // some notice only then that it was too far
        var y = Math.Abs(by) < 10 ? Math.Clamp(_placeArea.MidY, part.Top, part.Bottom) : by < 0 ? part.Top : part.Bottom;
        var inside = ShownPlaces().Where(p => part.Contains(p.Area.MidX, p.Area.MidY)).ToList();
        if (inside.Count > 0) Select(inside.MinBy(p => Math.Abs(p.Area.MidY - y) + Math.Abs(p.Area.MidX - _placeArea.MidX) * 0.1f));
    }

    /// <summary>Where the current place is by now. If it is gone, the closest one takes over.</summary>
    void Find()
    {
        if (_place == null) return;
        var places = ShownPlaces();
        var index = places.FindLastIndex(p => p.Target.Equals(_place));
        if (index >= 0) _placeArea = places[index].Area;
        else if (places.Count > 0) Select(places.MinBy(p => Math.Abs(p.Area.MidX - _placeArea.MidX) + 2 * Math.Abs(p.Area.MidY - _placeArea.MidY)));
        // Nothing there right now. It may come back.
    }

    void Select(ClickPlace place)
    {
        (_place, _placeArea) = (place.Target, place.Area);
        HideTip();
        PointAt(place.Target);
        Surface.Refresh(); // there may be buttons now
        // Resting there tells more, as with the mouse
        if (_tipTimer == null)
        {
            _tipTimer = new() { Interval = 900 };
            _tipTimer.Tick += (_, _) =>
            {
                _tipTimer.Stop();
                if (IsByKeys && Surface.Focused && Hint is { Length: > 0 } hint) ShowTip(hint, 8000);
            };
        }
        _tipTimer.Start();
    }

    void ShowTip(string text, int milliseconds)
    {
        _keyTip ??= new ToolTip();
        _keyTip.Show(text, Surface, (int)Math.Min(_placeArea.Left + 16, _placeArea.MidX), (int)_placeArea.Bottom + 4, milliseconds);
    }

    void HideTip()
    {
        _tipTimer?.Stop();
        if (_keyTip != null && !Surface.IsDisposed) _keyTip.Hide(Surface);
    }

    /// <summary>After the window was drawn: a frame around the current place.</summary>
    void DrawPlace(SKCanvas canvas)
    {
        if (!IsByKeys) return;
        var places = ShownPlaces();
        if (_place == null)
        {
            // It was still reading when the user came
            if (places.Count > 0) BeginInvoke(() => { if (IsByKeys && _place == null) Start(); });
            return;
        }
        var index = places.FindLastIndex(p => p.Target.Equals(_place));
        if (index < 0)
        {
            // It was closed, saved or the like
            if (places.Count > 0) BeginInvoke(() => { if (IsByKeys) Find(); });
            return;
        }
        _placeArea = places[index].Area;
        var dpi = DeviceDpi / 96f;
        using var paint = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = 2 * dpi, Color = EditorTheme.Text };
        canvas.DrawRoundRect(SKRect.Inflate(_placeArea, -dpi, -dpi), 4 * dpi, 4 * dpi, paint);
    }

    void DisposeKeys()
    {
        _tipTimer?.Dispose();
        _keyTip?.Dispose();
    }
}
