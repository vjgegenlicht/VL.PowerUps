using System.Diagnostics;
using SkiaSharp;
using Stride.Core.Mathematics;
using VL.HDE;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Cooldown;

/// <summary>A watch face. With the mouse on it there are the controls, see <see cref="Dial"/>.</summary>
public sealed class CooldownWindow : PowerUpWindow
{
    const double RestSeconds = 2.5; // after that the controls leave, also if the mouse stays
    const double TellSeconds = 1.2; // how long the mouse wheel shows what it did
    const double PulseSeconds = 0.35;

    readonly RoundTimer _timer;
    readonly Action _preview;
    readonly Pen _pen = new();
    readonly SKPaint _fade = new();
    WatchFace _face;
    string _faceName;
    Spot _spot;
    Spot? _held; // where the button went down, until it goes up
    Spot? _told;
    System.Drawing.Point _mouse;
    long _moved, _toldAt, _pulsed, _lastFrame;
    Spot _pulse;
    float _overlay; // 0 to 1, how visible the controls are
    (Moment, bool) _shown;

    internal CooldownWindow(WindowContext context, Int2 size, RoundTimer timer, Action preview) : base(context, "Cooldown", size)
    {
        _timer = timer;
        _preview = preview;
        _face = WatchFace.Create(_faceName = Options.Face.Value);
        Surface.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            _held = At(e.Location);
            _told = null;
            Moved(e.Location, true);
        };
        Surface.MouseMove += (_, e) => Moved(e.Location, false);
        Surface.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) ShowMenu(e.Location);
            else if (e.Button == MouseButtons.Left && _held is { } held)
            {
                _held = null;
                var spot = At(e.Location);
                // Along the times one can slide. Anything else has to be meant, so who leaves it, changes their mind.
                if (held.IsTime ? spot.IsTime : spot == held) Do(spot);
                Repaint();
            }
        };
        Surface.MouseLeave += (_, _) => _held = null;
        Surface.MouseWheel += (_, e) =>
        {
            var phase = Dial.IsLeft(e.X) ? Phase.Break : Phase.Work;
            var index = Math.Clamp(_timer.IndexOf(phase) + Math.Sign(e.Delta), 0, RoundTimer.StepsOf(phase).Length - 1);
            _told = new Spot(phase == Phase.Break ? Zone.Break : Zone.Work, index);
            _toldAt = _moved = Stopwatch.GetTimestamp();
            Do(_told.Value);
        };
        VL.Core.Viewer.Styles.Instance.OnStyleChanged += OnThemeChanged;
    }

    Dial Dial => new(Surface.ClientSize.Width, Surface.ClientSize.Height, DeviceDpi / 96f);
    Spot At(System.Drawing.Point point) => Dial.At(point.X, point.Y);

    void Moved(System.Drawing.Point point, bool isPressed)
    {
        if (point == _mouse && !isPressed) return; // Windows also sends it when only the window changed
        _mouse = point;
        var isAsleep = !IsAwake;
        _moved = Stopwatch.GetTimestamp();
        Surface.Cursor = Cursors.Hand;
        var spot = At(point);
        if (spot != _spot || isPressed || isAsleep) Repaint();
        _spot = spot;
    }

    protected override void OpenMenu(object? target, System.Drawing.Point at) => ShowMenu(at);
    protected override string OwnKeys => "Space or E: start, pause, go on\nRight or D: work\nLeft or A: break\nUp and down, or W and S: longer, shorter\nR: the full time again\nX: stop";

    protected override bool PressKey(Keys keys, bool isByKeys)
    {
        switch (keys)
        {
            case Keys.Space or Keys.Return or Keys.E: Take(new(Zone.Play)); return true;
            case Keys.Right or Keys.D: Take(new(Zone.Work, _timer.IndexOf(Phase.Work))); return true;
            case Keys.Left or Keys.A: Take(new(Zone.Break, _timer.IndexOf(Phase.Break))); return true;
            case Keys.Up or Keys.W: Turn(1); return true;
            case Keys.Down or Keys.S: Turn(-1); return true;
            case Keys.R or Keys.Back: Take(new(Zone.Reset)); return true;
            case Keys.X or Keys.Delete: Take(new(Zone.Stop)); return true;
        }
        return false;

        void Turn(int by) => Take(new(_timer.Phase == Phase.Break ? Zone.Break : Zone.Work, Math.Clamp(_timer.IndexOf(_timer.Phase) + by, 0, RoundTimer.StepsOf(_timer.Phase).Length - 1)));

        void Take(Spot spot)
        {
            _told = spot.IsTime ? spot : null;
            _toldAt = _moved = Stopwatch.GetTimestamp();
            _spot = spot;
            Do(spot);
        }
    }

    void Do(Spot spot)
    {
        switch (spot.Zone)
        {
            case Zone.Play: _timer.Press(); break;
            case Zone.Reset: _timer.Reset(); break;
            case Zone.Stop: _timer.Stop(); break;
            case Zone.Work or Zone.Break: _timer.Start(spot.Phase, spot.Index); break;
        }
        (_pulse, _pulsed) = (spot, Stopwatch.GetTimestamp());
        Repaint();
    }

    void ShowMenu(System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        Add(Options.Face);
        menu.Items.Add(new ToolStripSeparator());
        Add(Options.BreakEffect);
        menu.Items.Add("Show me this effect", null, (_, _) => _preview());
        menu.Items.Add(new ToolStripSeparator());
        Add(Options.BreakStart);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(this, PowerUpInfo.Cooldown));
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Surface, location);

        void Add(Option option)
        {
            menu.Items.Add(new ToolStripMenuItem(option.Label) { Enabled = false });
            foreach (var choice in option.Choices)
                menu.Items.Add(new ToolStripMenuItem(choice.Text, null, (_, _) => { option.Set(choice.Value); OnOptionsChanged(); }) { Checked = option.Value == choice.Value });
        }
    }

    public override void OnOptionsChanged()
    {
        if (_faceName != Options.Face.Value) _face = WatchFace.Create(_faceName = Options.Face.Value);
        Repaint();
    }

    bool IsAwake => IsPointed && (_held != null || _moved != 0 && Stopwatch.GetElapsedTime(_moved).TotalSeconds < RestSeconds);
    bool IsPulsing => _pulsed != 0 && Stopwatch.GetElapsedTime(_pulsed).TotalSeconds < PulseSeconds + 0.05;

    /// <summary>What can be seen of the time. The face is drawn again only when it changes, once per second.</summary>
    (Moment, bool) Look
    {
        get
        {
            var moment = Moment.Of(_timer);
            return (moment with { Time = TimeSpan.FromSeconds(Math.Floor(moment.Time.TotalSeconds)) }, moment.IsBlinkedOff);
        }
    }

    public override void Tick()
    {
        if (_told != null && Stopwatch.GetElapsedTime(_toldAt).TotalSeconds > TellSeconds)
        {
            _told = null;
            Repaint();
        }
        var isShaking = _timer.IsOver && _timer.Since.TotalSeconds < 3;
        if (_overlay != (IsAwake ? 1 : 0) || _face.IsMoving || IsPulsing || isShaking || Look != _shown) Repaint();
    }

    protected override void Render(CallerInfo caller)
    {
        _shown = Look;
        var (width, height) = ((float)Surface.ClientSize.Width, (float)Surface.ClientSize.Height);
        var canvas = caller.Canvas;
        _pen.Begin(canvas);
        canvas.Clear(_pen.Back);
        var step = _lastFrame == 0 ? 0.03 : Math.Min(0.05, Stopwatch.GetElapsedTime(_lastFrame).TotalSeconds);
        _lastFrame = Stopwatch.GetTimestamp();
        // Comes at once, leaves slowly
        _overlay = IsAwake ? Math.Min(1, _overlay + (float)step / 0.1f) : Math.Max(0, _overlay - (float)step / 0.3f);

        var area = new SKRect(0, 0, width, height);
        var moment = Moment.Of(_timer);
        if (_overlay > 0)
        {
            // While the cube turns one wants to see it
            _fade.Color = SKColors.White.WithAlpha((byte)(255 * (1 - _overlay * (_face.IsMoving ? 0.35f : 0.8f))));
            canvas.SaveLayer(_fade);
            _face.Draw(_pen, area, moment);
            canvas.Restore();
        }
        else _face.Draw(_pen, area, moment);
        if (IsPulsing) DrawPulse(width, height);
        if (_overlay > 0)
        {
            var told = _told ?? (_held is { IsTime: true } && _spot.IsTime ? _spot : null);
            Dial.Draw(_pen, _timer, _spot, told, _overlay * (_face.IsMoving ? 0.55f : 1));
        }
    }

    /// <summary>A wave from the center: something happened, visible without looking at it.</summary>
    void DrawPulse(float width, float height)
    {
        var t = (float)Math.Clamp(Stopwatch.GetElapsedTime(_pulsed).TotalSeconds / PulseSeconds, 0, 1);
        var color = _pulse.Zone == Zone.Break ? _pen.Break : _pulse.Zone == Zone.Stop ? _pen.Over : _pen.Text;
        _pen.Dot(new(width / 2, height / 2), Math.Max(width, height) * 0.7f * MathF.Sqrt(t), color.WithAlpha((byte)(90 * (1 - t))));
    }

    void OnThemeChanged(object? sender, EventArgs e) => Repaint();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VL.Core.Viewer.Styles.Instance.OnStyleChanged -= OnThemeChanged;
            _pen.Dispose();
            _fade.Dispose();
        }
        base.Dispose(disposing);
    }
}
