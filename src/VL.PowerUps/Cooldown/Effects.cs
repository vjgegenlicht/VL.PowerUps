using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Cooldown;

enum Stand { Gone, Waiting, Running, Over }

/// <summary>How the break is going, for the effects.</summary>
/// <param name="Stand">Waiting: the work time is up, but the break didn't start. Gone: back to work, or stopped.</param>
/// <param name="Work">The minutes one worked.</param>
/// <param name="Break">The minutes of the break, also before it starts.</param>
readonly record struct BreakNews(Stand Stand, TimeSpan Left, int Work, int Break)
{
    public static BreakNews Of(RoundTimer timer) => new(
        timer.Phase == Phase.Break ? timer.IsOver ? Stand.Over : timer.IsRunning || timer.IsPaused ? Stand.Running : Stand.Gone : timer.IsOver ? Stand.Waiting : Stand.Gone,
        timer.Left, timer.MinutesOf(Phase.Work), timer.MinutesOf(Phase.Break));

    public string Clock => $"{(int)Left.TotalMinutes}:{Left.Seconds:00}";
}

/// <summary>A Skia surface on top of the patch. It doesn't take the focus from it.</summary>
class Overlay : SkiaControl
{
    public Overlay(SkiaControl patch)
    {
        SetStyle(ControlStyles.Selectable, false);
        RenderContextProvider = patch.RenderContextProvider;
        DirectCompositionEnabled = patch.DirectCompositionEnabled;
    }
}

/// <summary>
/// The quiet ones. Subtle: a thin line around the patch glows for a few seconds. Mild: a note at the top of the patch until the break is over.
/// Both are little windows of their own, so the patch isn't drawn again for them, and one can go on patching.
/// </summary>
sealed class Nudge(Action click) : IDisposable
{
    const double GlowSeconds = 9, LeavesAfter = 120;

    readonly Pen _pen = new();
    readonly List<Overlay> _parts = new();
    Func<BreakNews>? _news;
    SkiaControl? _patch;
    bool _isNote;
    Stand _first;
    long _started, _over;
    string _shown = "";

    public bool IsOn => _news != null;

    public void Start(bool isNote, Func<BreakNews> news)
    {
        Stop();
        (_isNote, _news, _started, _over, _first) = (isNote, news, Environment.TickCount64, 0, news().Stand);
    }

    double Seconds => (Environment.TickCount64 - _started) / 1000.0;

    /// <summary>Call each frame.</summary>
    public void Tick()
    {
        if (_news is not { } getNews) return;
        var news = getNews();
        if (news.Stand == Stand.Over && _over == 0) _over = Environment.TickCount64;
        if (_isNote ? news.Stand == Stand.Gone || _over != 0 && Environment.TickCount64 - _over > LeavesAfter * 1000 : Seconds > GlowSeconds || news.Stand != _first) // someone started the next one: they know
        {
            Stop();
            return;
        }
        // It goes along to another tab
        var patch = ActivePatch.Current?.Control as SkiaControl;
        if (patch != _patch || _parts.Count == 0 || _parts[0].IsDisposed) Attach(patch);
        if (_isNote)
        {
            var text = $"{news.Stand}{news.Clock}";
            if (text == _shown) return;
            _shown = text;
        }
        foreach (var part in _parts) part.Invalidate();
    }

    void Attach(SkiaControl? patch)
    {
        Detach();
        _patch = patch;
        if (patch == null) return;
        var (width, height, dpi) = (patch.ClientSize.Width, patch.ClientSize.Height, patch.DeviceDpi / 96f);
        if (_isNote)
        {
            var size = new Size((int)Math.Min(width - 16 * dpi, 330 * dpi), (int)(54 * dpi));
            if (size.Width < 40 * dpi) return;
            Add(new Rectangle((width - size.Width) / 2, (int)(10 * dpi), size.Width, size.Height), AnchorStyles.Top, DrawNote).MouseUp += (_, e) =>
            {
                var stand = _news?.Invoke().Stand;
                Stop();
                // The note says what the click does
                if (e.Button == MouseButtons.Left && stand is Stand.Waiting or Stand.Over) click();
            };
            _parts[0].Cursor = Cursors.Hand;
        }
        else
        {
            var line = (int)Math.Max(3, 4 * dpi);
            Add(new Rectangle(0, 0, width, line), AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, DrawGlow);
            Add(new Rectangle(0, height - line, width, line), AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, DrawGlow);
            Add(new Rectangle(0, line, line, height - 2 * line), AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left, DrawGlow);
            Add(new Rectangle(width - line, line, line, height - 2 * line), AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Right, DrawGlow);
        }

        Overlay Add(Rectangle bounds, AnchorStyles anchor, Action<CallerInfo, Overlay> draw)
        {
            var part = new Overlay(patch) { Bounds = bounds, Anchor = anchor };
            part.OnRender += caller => draw(caller, part);
            patch.Controls.Add(part);
            part.BringToFront();
            _parts.Add(part);
            return part;
        }
    }

    void DrawGlow(CallerInfo caller, Overlay part)
    {
        _pen.Begin(caller.Canvas);
        var glow = (1 - (float)Math.Cos(Seconds / GlowSeconds * 3 * Math.PI * 2)) / 2; // three breaths
        caller.Canvas.Clear(Painter.Mix(_pen.Back, _news?.Invoke().Stand == Stand.Over ? _pen.Break : _pen.Over, glow));
    }

    void DrawNote(CallerInfo caller, Overlay part)
    {
        if (_news is not { } getNews) return;
        var (news, dpi) = (getNews(), part.DeviceDpi / 96f);
        var (width, height) = ((float)part.ClientSize.Width, (float)part.ClientSize.Height);
        _pen.Begin(caller.Canvas);
        var color = news.Stand == Stand.Waiting ? _pen.Over : _pen.Break;
        caller.Canvas.Clear(Painter.Mix(_pen.Back, color, 0.16f));
        _pen.Fill(new(0, 0, 4 * dpi, height), color);
        var (title, below) = news.Stand switch
        {
            Stand.Waiting => ($"{news.Work} minutes are over", (string[])[$"Click to start a break of {news.Break} minutes", $"Click: {news.Break} minutes break"]),
            Stand.Running => ($"Break, {news.Clock} left", ["Click to hide this. The break goes on", "Click to hide"]),
            _ => ("The break is over", [$"Click to start the next {news.Work} minutes", $"Click: {news.Work} minutes work"]),
        };
        var space = width - 24 * dpi;
        var size = Math.Min(15 * dpi, 15 * dpi * space / _pen.Measure(title, 15 * dpi, true));
        _pen.Words(title, 14 * dpi, 23 * dpi, size, _pen.Text, true);
        var line = Fit.First(s => _pen.Measure(s, 11 * dpi), space, below);
        _pen.Words(line, 14 * dpi, 41 * dpi, Math.Min(11 * dpi, 11 * dpi * space / _pen.Measure(line, 11 * dpi)), _pen.Text.WithAlpha(180));
    }

    void Detach()
    {
        foreach (var part in _parts)
        {
            part.Parent?.Controls.Remove(part);
            part.Dispose();
        }
        _parts.Clear();
        _patch = null;
        _shown = "";
    }

    public void Stop()
    {
        if (_news == null) return;
        _news = null;
        Detach();
    }

    public void Dispose()
    {
        Stop();
        _pen.Dispose();
    }
}
