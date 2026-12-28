using System.Diagnostics;
using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;
using VL.Skia;

namespace VL.PowerUps.Cooldown;

/// <summary>
/// The loud ones. A stage covers the patch, and the patch itself isn't touched. Fun: pictures of the nodes do something silly and tell jokes,
/// the first click or key only ends the show and doesn't get to vvvv. Forced: until the break is over, with nothing but the time or with the silly nodes.
/// Who has to go back earlier holds Escape or the mouse button.
/// The stage is a window of its own. So vvvv doesn't draw the patch below again with each frame, in a large one that alone takes too long.
/// </summary>
sealed class Show : IMessageFilter, IDisposable
{
    enum Act { Fall, Sleep, Float, Flee, Dance, Breathe }

    sealed class Actor
    {
        public required SKRect Home; // in the pixels of the editor
        public string? Name; // null if it is too small to read
        public required SKColor Color;
        public SKPoint Place; // of its center
        public SKPoint Speed;
        public float Angle, Spin, Phase;
        public bool IsResting, Snores;
    }

    const int MaxActors = 4000, MaxSnorers = 40;
    const double AppearSeconds = 0.7, ReturnSeconds = 0.45, QuickSeconds = 10, TurnsOffAfter = 20 * 60, HoldSeconds = 3, JokeSeconds = 24, AnswerAfter = 4;
    readonly SKPaint _paint = new() { IsAntialias = true };
    readonly SKFont _font = new(SKTypeface.Default, 11), _large = new(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 18);
    readonly List<Actor> _actors = new();
    readonly float[] _ground = new float[4096]; // how high the pile is, for each 4 pixels
    readonly SKPath _moon = Crescent();
    SKPoint[] _corners = []; // of those without a name, two triangles each: drawn all at once
    SKColor[] _colors = [];
    SkiaControl? _surface; // of the patch
    Overlay? _stage; // null until there is a picture of the patch
    SKImage? _picture; // what the patch looks like, to fade from and to
    Act _act;
    int _last = Random.Shared.Next(5);
    Func<BreakNews> _news = () => default;
    readonly Pen _pen = new();
    (string Question, string Answer) _joke;
    long _jokeAt, _over, _held; // since when Escape or the mouse button is down
    long _started, _ended, _lastFrame, _nextFrame;

    public bool IsOn => _surface != null;
    /// <summary>After it ended: whether it was clicked away at once.</summary>
    public bool? WasSkipped { get; set; }

    bool _isForced; // a click isn't enough to end it

    /// <summary>Returns false if there is no patch for it now.</summary>
    /// <param name="isForced">It stays until the break is over.</param>
    /// <param name="isFun">Silly nodes and jokes, otherwise a circle to breathe with.</param>
    public bool Start(bool isForced, bool isFun, Func<BreakNews> news)
    {
        if (IsOn || ActivePatch.Current is not { } patch || patch.Control is not SkiaControl surface) return false;
        _news = news;
        _isForced = isForced;
        _act = !isFun ? Act.Breathe : (Act)(_last = (_last + 1 + Random.Shared.Next(4)) % 5); // never the same twice in a row
        _joke = Jokes.Next();
        (_jokeAt, _over, _held) = (0, 0, 0);
        _actors.Clear();
        Array.Fill(_ground, 0);
        var bounds = new SKRect(0, 0, surface.ClientSize.Width, surface.ClientSize.Height);
        var dpi = patch.Control.DeviceDpi / 96f;
        var scale = patch.View.ZoomFactor * dpi;
        var area = patch.VisibleArea;
        var visible = new List<(Element Element, SKRect Home)>();
        foreach (var element in !isFun ? [] : PatchShapes.SourceOf(patch.Canvas).GetVisibleDescendents())
        {
            if (element is not (Node { IsAnyRegion: false, IsAnyDefinition: false } or Pad)) continue;
            var box = element is Node node ? node.Bounds : ((Pad)element).Bounds;
            var home = SKRect.Create((box.Position.X - area.X) * scale, (box.Position.Y - area.Y) * scale,
                Math.Max(3, (box.Size.Width > 0 ? box.Size.Width : 65) * scale), Math.Max(2, (box.Size.Height > 0 ? box.Size.Height : 19) * scale));
            if (bounds.IntersectsWith(home)) visible.Add((element, home));
        }
        var (padColor, nodeColor, random) = (EditorTheme.Pad, EditorTheme.Fill(".node"), Random.Shared);
        // If there are too many, every other one, so that none of the places stays empty
        var step = Math.Max(1, visible.Count / (float)MaxActors);
        for (var i = 0f; i < visible.Count; i += step)
        {
            var (element, home) = visible[(int)i];
            _actors.Add(new Actor
            {
                Home = home,
                Name = TextSize(home, dpi) >= 5 ? ElementNames.Of(element).Name : null,
                Color = element is Pad ? padColor : nodeColor,
                Place = new SKPoint(home.MidX, home.MidY),
                Spin = (random.NextSingle() - 0.5f) * 1.6f,
                Phase = random.NextSingle(),
            });
        }
        // Every few of them, but not a whole choir
        for (var i = Math.Min(MaxSnorers, _actors.Count * 0.35f); i > 0; i--) _actors[random.Next(_actors.Count)].Snores = true;
        _corners = new SKPoint[_actors.Count(a => a.Name == null) * 6];
        _colors = new SKColor[_corners.Length];
        // The lowest ones land first, so the others fall on top of them
        _actors.Sort((a, b) => b.Home.Bottom.CompareTo(a.Home.Bottom));
        _started = _lastFrame = Stopwatch.GetTimestamp();
        _ended = _nextFrame = 0;
        _surface = surface;
        surface.OnRender += TakePicture;
        Application.AddMessageFilter(this);
        surface.Invalidate();
        return true;
    }

    static float TextSize(SKRect home, float dpi) => Math.Min(11 * dpi, home.Height * 0.62f);

    /// <summary>vvvv just drew the patch.</summary>
    void TakePicture(CallerInfo caller)
    {
        if (_surface is not { } surface) return;
        surface.OnRender -= TakePicture;
        try
        {
            using var picture = caller.Surface.Snapshot();
            _picture = picture.ToRasterImage(true);
        }
        catch (Exception e)
        {
            Trace.TraceError($"VL.PowerUps, Cooldown: {e}"); // then it just doesn't fade
        }
        surface.BeginInvoke(() => { if (_surface == surface && _stage == null) OpenStage(surface); });
    }

    void OpenStage(SkiaControl surface)
    {
        _stage = new Overlay(surface) { Bounds = surface.ClientRectangle, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom };
        _stage.OnRender += Render;
        _started = _lastFrame = Stopwatch.GetTimestamp();
        surface.Controls.Add(_stage);
        _stage.BringToFront();
        _stage.Update(); // draws it right now, so nothing flickers
    }

    /// <summary>Call each frame.</summary>
    public void Tick()
    {
        if (_surface == null) return;
        var now = Stopwatch.GetTimestamp();
        var news = _news();
        if (news.Stand == Stand.Over && _over == 0) _over = now;
        if (news.Stand == Stand.Gone || _isForced && news.Stand == Stand.Over) End(false);
        if (_held != 0 && Form.ActiveForm == null) _held = 0; // the button or key goes up somewhere else
        if (_held != 0 && Since(_held) > HoldSeconds) End(true);
        // Another tab, closed, or nobody came back
        if (_surface.IsDisposed || !_surface.Visible || ActivePatch.Current?.Control != _surface || _ended != 0 && Since(_ended) > ReturnSeconds || _over != 0 && Since(_over) > TurnsOffAfter)
        {
            Stop();
            return;
        }
        if (_stage == null)
        {
            if (Since(_started) > 2) Stop(); // vvvv doesn't draw this patch now
            return;
        }
        if (now < _nextFrame) return;
        // Who sleeps doesn't need many frames, and who lies still only for the words
        var isSlow = _ended == 0 && Since(_started) > AppearSeconds && (_act == Act.Sleep || Since(_started) > 60);
        _nextFrame = now + (long)(Stopwatch.Frequency * (_ended != 0 ? 0.015 : _act == Act.Breathe ? 0.03 : _held != 0 ? 0.015 : IsAllResting && Since(_jokeAt) is > 1 and < JokeSeconds ? 0.5 : isSlow ? 0.1 : 0.015));
        _stage.Invalidate();
    }

    bool IsAllResting => _act == Act.Fall && _jokeAt != 0 && _actors.TrueForAll(a => a.IsResting);

    static double Since(long time) => Stopwatch.GetElapsedTime(time).TotalSeconds;

    public void Stop()
    {
        if (_surface is not { } surface) return;
        WasSkipped ??= false;
        Application.RemoveMessageFilter(this);
        surface.OnRender -= TakePicture;
        _surface = null;
        if (_stage is { } stage)
        {
            stage.OnRender -= Render;
            if (!surface.IsDisposed) surface.Controls.Remove(stage);
            stage.Dispose();
        }
        _stage = null;
        _picture?.Dispose();
        _picture = null;
        _actors.Clear();
        (_corners, _colors) = ([], []);
        if (!surface.IsDisposed) surface.Invalidate();
    }

    public bool PreFilterMessage(ref Message m)
    {
        const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_LBUTTONDOWN = 0x201, WM_LAST = 0x20E, WM_LBUTTONUP = 0x202;
        if (_surface is not { } surface || m.HWnd != surface.Handle && m.HWnd != _stage?.Handle) return false;
        if (m.Msg is WM_KEYDOWN or WM_SYSKEYDOWN)
        {
            var key = (Keys)(int)(long)m.WParam;
            if (_isForced && _ended == 0)
            {
                if (key == Keys.Escape && _held == 0) _held = Stopwatch.GetTimestamp();
                // Saving works, and what belongs to Windows. Nothing else, because one can't see what it does.
                return !(m.Msg == WM_SYSKEYDOWN || key is Keys.ControlKey or Keys.ShiftKey || key == Keys.S && (Control.ModifierKeys & Keys.Control) != 0);
            }
            var isLater = _ended != 0;
            End(Since(_started) < QuickSeconds);
            // Shortcuts like Save get through. A plain key could change what one can't see.
            return !isLater && Control.ModifierKeys is Keys.None or Keys.Shift && key is not (Keys.ShiftKey or Keys.ControlKey or Keys.Menu);
        }
        if (m.Msg == WM_KEYUP && (Keys)(int)(long)m.WParam == Keys.Escape) _held = 0;
        if (m.Msg == WM_KEYUP || m.Msg is < WM_LBUTTONDOWN or > WM_LAST) return false;
        if (_isForced && _ended == 0)
        {
            // Captured, so that it also notices when the button goes up outside
            if (m.Msg == WM_LBUTTONDOWN && _stage != null) (_held, _stage.Capture) = (Stopwatch.GetTimestamp(), true);
            else if (m.Msg == WM_LBUTTONUP) Release();
        }
        else if (m.Msg is 0x201 or 0x204 or 0x207 or 0x203) End(Since(_started) < QuickSeconds);
        return true; // as long as the picture is there, the mouse doesn't get to the patch
    }

    void Release()
    {
        _held = 0;
        if (_stage != null) _stage.Capture = false;
    }

    void End(bool wasSkipped)
    {
        if (_ended != 0) return;
        Release();
        WasSkipped = wasSkipped;
        _ended = Stopwatch.GetTimestamp();
        _nextFrame = 0;
    }

    void Render(CallerInfo caller)
    {
        if (_stage is not { } stage) return;
        var canvas = caller.Canvas;
        var saved = canvas.Save();
        try
        {
            canvas.ResetMatrix();
            var now = Stopwatch.GetTimestamp();
            var step = (float)Math.Min(0.05, Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds);
            _lastFrame = now;
            var (width, height) = ((float)stage.ClientSize.Width, (float)stage.ClientSize.Height);
            var time = (float)Since(_started);
            var back = _ended == 0 ? 0 : (float)Math.Clamp(Since(_ended) / ReturnSeconds, 0, 1);
            back = back * back * (3 - 2 * back);
            var veil = Math.Clamp(time / 0.15f, 0, 1) * (1 - Math.Max(0, back - 0.6f) / 0.4f);
            var dpi = stage.DeviceDpi / 96f;
            _pen.Begin(canvas);
            var night = _act == Act.Sleep ? Math.Clamp(time / 2, 0, 1) * (1 - back) : 0;

            canvas.Clear(EditorTheme.Background);
            if (_picture != null && veil < 1) canvas.DrawImage(_picture, 0, 0);
            _paint.IsStroke = false;
            _paint.Color = Mix(EditorTheme.Background, new SKColor(0x12, 0x14, 0x24), night).WithAlpha((byte)(255 * veil));
            canvas.DrawRect(0, 0, width, height, _paint);
            if (night > 0) DrawMoon(canvas, width, dpi, night);

            if (_act == Act.Breathe)
            {
                DrawBreath(width, height, dpi, time, Math.Clamp((time - 0.2f) / 0.8f, 0, 1) * (1 - back));
                return;
            }
            var mouse = stage.PointToClient(Control.MousePosition);
            var corner = 0;
            foreach (var actor in _actors)
            {
                if (_ended == 0 && time > 0.4f) Move(actor, step, time, width, height, new SKPoint(mouse.X, mouse.Y), dpi);
                var place = new SKPoint(actor.Place.X + (actor.Home.MidX - actor.Place.X) * back, actor.Place.Y + (actor.Home.MidY - actor.Place.Y) * back);
                if (actor.Name != null) Draw(canvas, actor, place, actor.Angle * (1 - back), veil, night, dpi);
                else corner = AddCorners(corner, actor, place, actor.Angle * (1 - back), night);
                if (actor.Snores && _act == Act.Sleep && _ended == 0 && time > 1.5f) DrawSnore(canvas, actor, place, time, dpi);
            }
            if (corner > 0)
            {
                _paint.Color = SKColors.White.WithAlpha((byte)(255 * veil));
                canvas.DrawVertices(SKVertexMode.Triangles, _corners, _colors, _paint);
            }
            var words = Math.Clamp((time - 1) / 0.5f, 0, 1) * (1 - back);
            if (words > 0) DrawWords(canvas, width, height, dpi, words, night);
        }
        catch (Exception e)
        {
            Trace.TraceError($"VL.PowerUps, Cooldown: {e}");
        }
        finally
        {
            canvas.RestoreToCount(saved);
        }
    }

    void Move(Actor a, float step, float time, float width, float height, SKPoint mouse, float dpi)
    {
        switch (_act)
        {
            case Act.Fall:
                if (a.IsResting || time < 0.4f + a.Phase * 0.8f) return;
                a.Speed.Y += 1900 * dpi * step;
                a.Place.Y += a.Speed.Y * step;
                a.Angle += a.Spin * step;
                var (from, to) = (Math.Clamp((int)((a.Place.X - a.Home.Width / 2) / 4), 0, _ground.Length - 1), Math.Clamp((int)((a.Place.X + a.Home.Width / 2) / 4), 0, _ground.Length - 1));
                var pile = 0f;
                for (var i = from; i <= to; i++) pile = Math.Max(pile, _ground[i]);
                var floor = height - pile - a.Home.Height / 2;
                if (a.Place.Y < floor) return;
                a.Place.Y = floor;
                if (a.Speed.Y > 260 * dpi)
                {
                    a.Speed.Y *= -0.28f; // it bounces
                    a.Spin *= -0.5f;
                    return;
                }
                a.Angle = Math.Clamp(a.Angle, -0.12f, 0.12f);
                a.IsResting = true;
                for (var i = from; i <= to; i++) _ground[i] = pile + a.Home.Height;
                return;
            case Act.Sleep:
                a.Place.Y = a.Home.MidY + MathF.Sin(time * 1.6f + a.Phase * 6) * 1.5f * dpi;
                return;
            case Act.Float:
                if (time < 0.4f + a.Phase * 3) return;
                a.Speed.Y = Math.Max(a.Speed.Y - 60 * dpi * step, -(50 + a.Phase * 70) * dpi);
                a.Place.Y += a.Speed.Y * step;
                a.Place.X += MathF.Sin(time * 1.3f + a.Phase * 6) * 18 * dpi * step;
                a.Angle = MathF.Sin(time * 1.1f + a.Phase * 6) * 0.15f;
                if (a.Place.Y < -a.Home.Height * 2) (a.Place.Y, a.Speed.Y) = (height + a.Home.Height * 2, 0); // and around again
                return;
            case Act.Flee:
                var away = new SKPoint(a.Place.X - mouse.X, a.Place.Y - mouse.Y);
                var distance = Math.Max(1, MathF.Sqrt(away.X * away.X + away.Y * away.Y));
                var fear = Math.Max(0, 1 - distance / (170 * dpi));
                a.Speed.X = a.Speed.X * MathF.Exp(-3 * step) + (away.X / distance * fear * 5200 * dpi + (a.Home.MidX - a.Place.X) * 6) * step;
                a.Speed.Y = a.Speed.Y * MathF.Exp(-3 * step) + (away.Y / distance * fear * 5200 * dpi + (a.Home.MidY - a.Place.Y) * 6) * step;
                a.Place.X = Math.Clamp(a.Place.X + a.Speed.X * step, a.Home.Width / 2, Math.Max(a.Home.Width / 2, width - a.Home.Width / 2));
                a.Place.Y = Math.Clamp(a.Place.Y + a.Speed.Y * step, a.Home.Height / 2, Math.Max(a.Home.Height / 2, height - a.Home.Height / 2));
                a.Angle = Math.Clamp(a.Speed.X / (2500 * dpi), -0.4f, 0.4f);
                return;
            case Act.Dance:
                // A wave goes through the crowd
                var beat = time * MathF.PI * 2 - a.Home.MidX / (260 * dpi);
                a.Place.Y = a.Home.MidY - Math.Abs(MathF.Sin(beat)) * 16 * dpi;
                a.Place.X = a.Home.MidX + MathF.Sin(beat / 2) * 7 * dpi;
                a.Angle = MathF.Sin(beat / 2) * 0.14f;
                return;
        }
    }

    int AddCorners(int at, Actor a, SKPoint place, float angle, float night)
    {
        var (sin, cos) = MathF.SinCos(angle);
        var (x, y) = (a.Home.Width / 2, a.Home.Height / 2);
        var (right, down) = (new SKPoint(x * cos, x * sin), new SKPoint(-y * sin, y * cos));
        _corners[at] = place - right - down;
        _corners[at + 1] = _corners[at + 3] = place + right - down;
        _corners[at + 2] = _corners[at + 4] = place - right + down;
        _corners[at + 5] = place + right + down;
        Array.Fill(_colors, Dim(a.Color, night), at, 6);
        return at + 6;
    }

    static SKColor Dim(SKColor color, float night) => night > 0 ? Mix(color, new SKColor(0x3A, 0x3E, 0x5C), night * 0.8f) : color;

    void Draw(SKCanvas canvas, Actor a, SKPoint place, float angle, float veil, float night, float dpi)
    {
        canvas.Save();
        canvas.Translate(place);
        canvas.RotateRadians(angle);
        var box = SKRect.Create(-a.Home.Width / 2, -a.Home.Height / 2, a.Home.Width, a.Home.Height);
        var color = Dim(a.Color, night);
        _paint.IsStroke = false;
        _paint.Color = color.WithAlpha((byte)(255 * veil));
        canvas.DrawRoundRect(box, 2 * dpi, 2 * dpi, _paint);
        var size = TextSize(a.Home, dpi);
        var isDark = color.Red * 0.3f + color.Green * 0.6f + color.Blue * 0.1f < 128;
        _paint.Typeface = _font.Typeface;
        _paint.TextSize = size;
        _paint.Color = (isDark ? SKColors.White : SKColors.Black).WithAlpha((byte)(200 * veil));
        canvas.ClipRect(box);
        canvas.DrawText(a.Name, Math.Max(box.Left + 3 * dpi, -_paint.MeasureText(a.Name) / 2), size * 0.36f, _paint);
        canvas.Restore();
    }

    void DrawSnore(SKCanvas canvas, Actor a, SKPoint place, float snore, float dpi)
    {
        for (var i = 0; i < 3; i++)
        {
            var t = (snore * 0.35f + a.Phase * 7 + i / 3f) % 1;
            _paint.Typeface = _large.Typeface;
            _paint.TextSize = (8 + 9 * t) * dpi;
            _paint.Color = SKColors.White.WithAlpha((byte)(190 * MathF.Sin(t * MathF.PI)));
            canvas.DrawText("z", place.X + a.Home.Width / 2 + (t * 16 + MathF.Sin(t * 6) * 3) * dpi, place.Y - (4 + t * 34) * dpi, _paint);
        }
    }

    void DrawMoon(SKCanvas canvas, float width, float dpi, float night)
    {
        canvas.Save();
        canvas.Translate(width - 90 * dpi, 80 * dpi);
        canvas.Scale(dpi);
        _paint.Color = new SKColor(0xF4, 0xE7, 0xB0).WithAlpha((byte)(255 * night));
        canvas.DrawPath(_moon, _paint);
        canvas.Restore();
    }

    static SKPath Crescent()
    {
        using var moon = new SKPath();
        using var shadow = new SKPath();
        moon.AddCircle(0, 0, 30);
        shadow.AddCircle(14, -8, 27);
        return moon.Op(shadow, SKPathOp.Difference);
    }

    /// <summary>A joke, how the break is going, and how to get back.</summary>
    void DrawWords(SKCanvas canvas, float width, float height, float dpi, float alpha, float night)
    {
        if (_jokeAt == 0) _jokeAt = Stopwatch.GetTimestamp();
        if (Since(_jokeAt) > JokeSeconds) (_joke, _jokeAt) = (Jokes.Next(), Stopwatch.GetTimestamp());
        var news = _news();
        var below = _isForced ? $"{news.Clock} left. Really have to go back? Hold Esc or the mouse button for 3 seconds" : news.Stand switch
        {
            Stand.Waiting => $"{news.Work} minutes are over. Click to go back to your patch",
            Stand.Running => $"{news.Clock} left. Click to go back to your patch",
            _ => "The break is over. Click to go back to your patch",
        };
        var space = Math.Min(width - 44 * dpi, 480 * dpi);
        if (space < 60 * dpi) return;
        var (question, answer, info) = (Wrap(_joke.Question, 18 * dpi, true), Wrap(_joke.Answer, 18 * dpi, true), Wrap(below, 11 * dpi, false));
        // The answer has its place from the start, so nothing jumps
        var length = Math.Max(question.Concat(answer).Max(l => _pen.Measure(l, 18 * dpi, true)), info.Max(l => _pen.Measure(l, 11 * dpi)));
        var tall = (question.Count + answer.Count) * 25 * dpi + info.Count * 16 * dpi + 38 * dpi;
        var box = SKRect.Create(width / 2 - length / 2 - 18 * dpi, Math.Max(4 * dpi, Math.Min(height * 0.28f, height - tall - 4 * dpi)), length + 36 * dpi, tall);
        var (back, ink) = night > 0.5f ? (new SKColor(0x12, 0x14, 0x24), SKColors.White) : (_pen.Back, _pen.Text);
        _pen.Fill(box, back.WithAlpha((byte)(235 * alpha)), 8 * dpi);
        if (_held != 0) _pen.Fill(new(box.Left, box.Bottom - 5 * dpi, box.Left + box.Width * (float)Math.Clamp(Since(_held) / HoldSeconds, 0, 1), box.Bottom), _pen.Over.WithAlpha((byte)(255 * alpha)));
        var y = box.Top + 28 * dpi;
        foreach (var line in question) Line(line, 18, 25, ink.WithAlpha((byte)(255 * alpha)), true);
        y += 4 * dpi;
        var told = (float)Math.Clamp((Since(_jokeAt) - AnswerAfter) / 0.4, 0, 1);
        foreach (var line in answer) Line(line, 18, 25, _pen.Over.WithAlpha((byte)(255 * alpha * told)), true);
        y -= 2 * dpi;
        foreach (var line in info) Line(line, 11, 16, ink.WithAlpha((byte)(170 * alpha)), false);

        void Line(string text, float size, float down, SKColor color, bool isBold)
        {
            _pen.Words(text, width / 2 - _pen.Measure(text, size * dpi, isBold) / 2, y, size * dpi, color, isBold);
            y += down * dpi;
        }

        List<string> Wrap(string text, float size, bool isBold)
        {
            var lines = new List<string>();
            foreach (var word in text.Split(' '))
                if (lines.Count > 0 && _pen.Measure($"{lines[^1]} {word}", size, isBold) <= space) lines[^1] += " " + word;
                else lines.Add(word);
            return lines;
        }
    }

    /// <summary>The forced break: a circle to breathe with, and the time that is left.</summary>
    void DrawBreath(float width, float height, float dpi, float time, float alpha)
    {
        var news = _news();
        var center = new SKPoint(width / 2, height * 0.46f);
        var most = Math.Min(width, height) * 0.3f;
        // Four seconds in, six seconds out
        var t = time % 10;
        var breath = t < 4 ? (1 - MathF.Cos(t / 4 * MathF.PI)) / 2 : (1 + MathF.Cos((t - 4) / 6 * MathF.PI)) / 2;
        var radius = most * (0.62f + 0.38f * breath);
        _pen.Dot(center, radius, _pen.Break.WithAlpha((byte)(46 * alpha)));
        _pen.Circle(center, most, 1.5f * dpi, _pen.Break.WithAlpha((byte)(70 * alpha)));
        _pen.Centered(news.Clock, new(center.X, center.Y - most * 0.04f), most * 0.42f, _pen.Text.WithAlpha((byte)(255 * alpha)), true);
        _pen.Centered(t < 4 ? "breathe in" : "breathe out", new(center.X, center.Y + most * 0.3f), Math.Max(9 * dpi, most * 0.11f), _pen.Text.WithAlpha((byte)(160 * alpha)));
        var held = _held == 0 ? 0 : (float)Math.Clamp(Since(_held) / HoldSeconds, 0, 1);
        if (held > 0) _pen.Arc(center, most, -90, 360 * held, 5 * dpi, _pen.Over.WithAlpha((byte)(255 * alpha)));
        var hint = Fit.First(s => _pen.Measure(s, 11 * dpi), width - 16 * dpi, "Really have to go back? Hold Esc or the mouse button for 3 seconds", "Hold Esc for 3 seconds to go back", "Hold Esc");
        _pen.Centered(hint, new(center.X, Math.Min(height - 14 * dpi, center.Y + most + 40 * dpi)), 11 * dpi, _pen.Text.WithAlpha((byte)((held > 0 ? 255 : 130) * alpha)));
    }

    static SKColor Mix(SKColor a, SKColor b, float by) => new((byte)(a.Red + (b.Red - a.Red) * by), (byte)(a.Green + (b.Green - a.Green) * by), (byte)(a.Blue + (b.Blue - a.Blue) * by));

    public void Dispose()
    {
        Stop();
        _paint.Dispose();
        _font.Dispose();
        _large.Dispose();
        _moon.Dispose();
        _pen.Dispose();
    }
}
