using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using VL.Core;
using VL.Core.Import;
using VL.Core.View;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;
using VL.Skia;

namespace VL.PowerUps.Combo;

/// <summary>
/// A tool for a link in the hand: hold its key, and around the mouse appears what usually comes next in vvvv's own patches. Move towards one and let go,
/// and it is placed there with the link connected. Only the direction counts. What a node offers is always in the same places, so after a while one doesn't have to read.
/// As long as no link is drawn, this costs two property reads per frame.
/// </summary>
[ProcessNode(Name = "Combo")]
public sealed class ComboPowerUp : IMessageFilter, IDisposable
{
    const int Slots = 6, MaxTried = 60;
    const float Radius = 82, DeadZone = 26, TapSeconds = 0.25f;
    // The most frequent one lies where the data flows to. Then its neighbors, so that the first three are close together.
    static readonly float[] s_angles = [90, 30, 150, -30, -150, -90];

    internal static readonly KeyShortcut RingKey = KeyShortcut.Define("Combo.Ring", "Combo", "What comes next, while drawing a link (hold)", Keys.Tab);

    sealed record Suggestion(Move Move, INodeDefinitionSymbol Definition, string Label, string Detail);

    readonly CancellationTokenSource _closing = new();
    Task<Habits>? _learning;
    Habits? _habits; // read when it is needed for the first time
    int _version;

    readonly List<Suggestion> _slots = new();
    object? _handler; // vvvv's link
    SkiaControl? _surface; // null: closed
    Pin? _start;
    Point _center, _mouse;
    long _opened;
    int _current = -1;
    bool _isFiltering, _stays, _isLearning, _swallowsUp;
    string? _message;
    long _saidAt;

    public void Update()
    {
        if (!PowerUpInfo.Combo.IsOn)
        {
            End();
            _habits = null;
            return;
        }
        if (_learning is { IsCompleted: true }) OnLearned();
        var link = PendingLink.Current;
        if (link?.Handler != _handler)
        {
            Close();
            _handler = link?.Handler;
        }
        // Only now: at any other time the key belongs to vvvv. A moment longer, for the button that is still down after a node was placed.
        var listens = _handler != null || _swallowsUp;
        if (listens != _isFiltering)
        {
            if (listens) Application.AddMessageFilter(this);
            else Application.RemoveMessageFilter(this);
            _isFiltering = listens;
        }
        if (_swallowsUp && !Control.MouseButtons.HasFlag(MouseButtons.Left)) _swallowsUp = false;
        if (_message != null && Stopwatch.GetElapsedTime(_saidAt).TotalSeconds > 2.5) StopSaying();
    }

    void End()
    {
        Close();
        StopSaying();
        if (_isFiltering) Application.RemoveMessageFilter(this);
        _isFiltering = _swallowsUp = false;
        _handler = null;
    }

    /// <summary>Returns false if there is nothing to suggest. Then vvvv gets the key and opens the node browser.</summary>
    bool Open()
    {
        if (ActivePatch.Current is not { } patch || patch.Control is not SkiaControl surface || PendingLink.Current is not { IsUpwards: false } link) return false;
        if (VLSession.Instance?.CurrentSolution?.GetNewElement(link.Start.DataHub) is not Pin { ParentNode.IsAnyDefinition: false, IsInput: false } start) return false;
        _start = start;
        if (_version != Habits.Version) _habits = null; // the user added something
        _isLearning = _habits == null;
        if (_habits == null) StartLearning();
        else if (!Suggest()) return false;
        StopSaying();
        (_surface, _opened, _stays, _current) = (surface, Stopwatch.GetTimestamp(), false, -1);
        _center = _mouse = surface.PointToClient(Cursor.Position);
        surface.OnRender += Render;
        surface.Invalidate();
        return true;
    }

    void Close()
    {
        if (_surface is not { } surface) return;
        surface.OnRender -= Render;
        if (!surface.IsDisposed) surface.Invalidate();
        _surface = null;
        _start = null;
        _current = -1;
        _slots.Clear();
    }

    void StartLearning()
    {
        if (_learning != null) return;
        _version = Habits.Version;
        _learning = Task.Run(Habits.Load, _closing.Token);
    }

    void OnLearned()
    {
        var learning = _learning!;
        _learning = null;
        if (learning.IsCompletedSuccessfully) _habits = learning.Result;
        else if (learning.Exception is { } e) Trace.TraceError($"VL.PowerUps, Combo: {e}");
        if (_surface is not { } surface || _start == null) return;
        _isLearning = false;
        if (_habits == null || !Suggest())
        {
            Close();
            Say(surface, _habits == null ? "The dictionary couldn't be read" : "No example has anything below this one");
        }
        else surface.Invalidate();
    }

    static NodeName NameOf(Node node) => new(node.NodeReference.Name.ToString(),
        node.NodeReference.LastCategoryFullName is { Length: > 0 } category ? category : (node.GetSymbol() as INodeSymbol)?.NodeDefinition?.ParentCategory?.Category.FullName ?? "");

    bool Suggest()
    {
        _slots.Clear();
        var node = _start!.ParentNode;
        var resolver = node.GetResolver();
        var output = _start.Name.ToString();
        var tried = 0;
        // What is connected to this output, then what is connected to any other one of the node, then what others connect to an output with this name
        foreach (var move in _habits!.After(NameOf(node)).OrderByDescending(m => m.Output == output).Concat(_habits.AfterAny(output)))
        {
            if (_slots.Count == Slots || tried++ == MaxTried) break;
            if (_slots.Exists(s => s.Move.Node == move.Node)) continue; // the same with another input
            // Only what this document knows, and where the types fit
            var resolved = ReferenceTo(move).Resolve(resolver);
            if (!resolved.Success || resolved.ResolvedSymbol is not { } definition || !Fits(_start, move, definition)) continue;
            _slots.Add(new Suggestion(move, definition, move.Node.Name, move.Node.Category[(move.Node.Category.LastIndexOf('.') + 1)..]));
        }
        return _slots.Count > 0;
    }

    static ChoiceBasedNodeReference ReferenceTo(Move move) =>
        new(NameOf(move.Node.Name), Enum.Parse<ElementKind>(move.Kind), new FullNameCategoryReference(move.Node.Category));

    static NameAndVersion NameOf(string name) => (NameAndVersion)name;

    static bool Fits(Pin output, Move move, INodeDefinitionSymbol definition)
    {
        if (definition.Inputs.FirstOrDefault(i => i.Name.ToString() == move.Input) is not { } input) return false;
        if (output.DataHubSymbol() is not { SourceType: { } source } symbol || input.Type is not { } sink) return output.Name.ToString() == move.Output; // vvvv doesn't know yet
        return source.Equals(sink) || source.CanConnectToSink(sink, allowAdditionalConstraints: true, (symbol.SymbolSource as DocSymbols)?.DefaultScope);
    }

    void Point(Point mouse)
    {
        _mouse = mouse;
        var (x, y) = ((float)(mouse.X - _center.X), (float)(mouse.Y - _center.Y));
        var current = -1;
        if (MathF.Sqrt(x * x + y * y) > DeadZone * _surface!.DeviceDpi / 96f)
        {
            var angle = MathF.Atan2(y, x) * 180 / MathF.PI;
            current = Enumerable.Range(0, Slots).MinBy(i => MathF.Abs(MathF.IEEERemainder(angle - s_angles[i], 360)));
            if (current >= _slots.Count) current = -1;
        }
        if (current == _current) return;
        _current = current;
        _surface.Invalidate();
    }

    /// <summary>The key was released, or the button pressed.</summary>
    void Take()
    {
        if (_surface is not { } surface) return;
        var (slot, start) = (_current >= 0 ? _slots[_current] : null, _start);
        var mouse = _mouse;
        Close();
        if (slot == null || start == null)
        {
            Send(surface, WM_MOUSEMOVE, 0, At(mouse)); // vvvv goes on with the link where the mouse is
            return;
        }
        Place(surface, start, slot);
    }

    void Place(SkiaControl surface, Pin start, Suggestion slot)
    {
        if (VLSession.Instance?.CurrentSolution is not { } solution || solution.GetNewElement(start) is not { ParentNode: { ParentPatch: { } parent } node } output || ActivePatch.Current is not { } patch || patch.Control != surface) return;
        var place = patch.ToPatch(_center);
        try
        {
            // Into the region at that place, if the link may go there
            if (ActivePatch.PatchAt(place) is { } there && solution.GetNewElement(there) is { } current && output.CanBeSource(current)) parent = current;
            var made = parent.AddNode(place, ReferenceTo(slot.Move), slot.Definition, node.ParentCanvas);
            var input = made.Solution.GetNewElement(made).GetOrAddPin(slot.Move.Input, true);
            var link = input.ParentDefinition.SinglePatch.GetOrAddLink(input.Solution.GetNewElement(output), input);
            _swallowsUp = Control.MouseButtons.HasFlag(MouseButtons.Left);
            Send(surface, WM_KEYDOWN, (nint)Keys.Escape, 1); // vvvv's own link did its part
            link.Solution.MakeCurrent(); // all in one, so one undo takes it back
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException)
        {
            Trace.TraceError($"VL.PowerUps, Combo: {e}");
            Say(surface, "That didn't work here. Nothing was changed");
        }
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (_swallowsUp && m.Msg == WM_LBUTTONUP)
        {
            _swallowsUp = false;
            return true;
        }
        if (_handler == null || ActivePatch.Current is not { } patch || m.HWnd != patch.Control.Handle || PendingLink.Current?.Handler != _handler) return false;
        if (MinimapShortcuts.KeyOf(m, out var isDown) is { } keys)
        {
            var isRing = (keys & Keys.KeyCode) == (RingKey.Keys & Keys.KeyCode);
            if (_surface == null) return isDown && RingKey.Is(keys) && Open();
            if (isRing && isDown)
            {
                // It repeats while it is held
                if (_stays && (m.LParam & (1 << 30)) == 0) Take();
                return true;
            }
            if (isRing)
            {
                // A short tap leaves the ring open, to look at it and click
                if (_current < 0 && !_stays && (_isLearning || Stopwatch.GetElapsedTime(_opened).TotalSeconds < TapSeconds)) _stays = true;
                else if (!_stays) Take();
                return true;
            }
            if (!isDown) return false;
            Close();
            return keys == Keys.Escape; // the link stays. Any other key does what it always does.
        }
        if (_surface == null) return false;
        switch (m.Msg)
        {
            case WM_MOUSEMOVE:
                Point(new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF)));
                return true; // the link waits where the node goes
            case WM_LBUTTONDOWN or WM_LBUTTONDBLCLK:
                return true;
            case WM_LBUTTONUP:
                Take();
                return true;
            case WM_RBUTTONDOWN:
                return true;
            case WM_RBUTTONUP:
                Close();
                return true;
        }
        return false;
    }

    void Say(SkiaControl surface, string message)
    {
        StopSaying();
        (_message, _saidAt, _saying) = (message, Stopwatch.GetTimestamp(), surface);
        surface.OnRender += RenderMessage;
        surface.Invalidate();
    }
    SkiaControl? _saying;

    void StopSaying()
    {
        if (_saying is { } surface)
        {
            surface.OnRender -= RenderMessage;
            if (!surface.IsDisposed) surface.Invalidate();
        }
        _saying = null;
        _message = null;
    }

    void Render(CallerInfo caller) => Draw(caller, _surface, DrawRing);
    void RenderMessage(CallerInfo caller) => Draw(caller, _saying, (_, painter, size) => { _size = size; Label(painter, new SKPoint(size.Width / 2, size.Height - 36), _message ?? "", "", false); });

    /// <summary>In device independent pixels. An exception in here must not reach vvvv, it would stop drawing the patch.</summary>
    static void Draw(CallerInfo caller, SkiaControl? surface, Action<SKCanvas, Painter, SKSize> draw)
    {
        if (surface == null) return;
        var canvas = caller.Canvas;
        var saved = canvas.Save();
        try
        {
            var dpi = surface.DeviceDpi / 96f;
            canvas.SetMatrix(SKMatrix.CreateScale(dpi, dpi));
            using var painter = new Painter(canvas);
            draw(canvas, painter, new SKSize(surface.ClientSize.Width / dpi, surface.ClientSize.Height / dpi));
        }
        catch (Exception e)
        {
            Trace.TraceError($"VL.PowerUps, Combo: {e}");
        }
        finally
        {
            canvas.RestoreToCount(saved);
        }
    }

    void DrawRing(SKCanvas canvas, Painter painter, SKSize size)
    {
        _size = size;
        var dpi = _surface!.DeviceDpi / 96f;
        var center = new SKPoint(_center.X / dpi, _center.Y / dpi);
        using var ring = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = 14, Color = painter.Back.WithAlpha(200) };
        canvas.DrawCircle(center, DeadZone - 6, ring);
        ring.StrokeWidth = 4;
        ring.Color = painter.Color.WithAlpha(90);
        canvas.DrawCircle(center, DeadZone - 6, ring);
        if (_isLearning)
        {
            Label(painter, new SKPoint(center.X, center.Y + 46), "Reading the dictionary\u2026", "", false);
            return;
        }
        if (_current >= 0)
        {
            // The part of the ring that points there
            ring.Color = EditorTheme.Match;
            canvas.DrawArc(SKRect.Create(center.X - DeadZone + 6, center.Y - DeadZone + 6, 2 * DeadZone - 12, 2 * DeadZone - 12), s_angles[_current] - 26, 52, false, ring);
        }
        for (var i = 0; i < _slots.Count; i++)
        {
            var (sin, cos) = MathF.SinCos(s_angles[i] * MathF.PI / 180);
            // Wider than high, because the names are
            var place = new SKPoint(center.X + cos * Radius * 1.25f, center.Y + sin * Radius * 0.85f);
            Label(painter, place, _slots[i].Label, _slots[i].Detail, i == _current, Math.Sign(MathF.Round(cos, 2)));
        }
    }

    SKSize _size;

    /// <param name="side">1: it starts at that place, -1: it ends there, 0: it lies around it.</param>
    void Label(Painter painter, SKPoint place, string text, string detail, bool isCurrent, int side = 0)
    {
        var textWidth = painter.Measure(text, 12, true);
        var width = textWidth + 20 + (detail.Length > 0 ? painter.Measure(detail, 10) + 8 : 0);
        var box = SKRect.Create(side > 0 ? place.X - 20 : side < 0 ? place.X - width + 20 : place.X - width / 2, place.Y - 13, width, 26);
        // At the edge of the patch it moves inwards: all of them can be read
        if (_size.Width > width + 8) box.Offset(Math.Clamp(box.Left, 4, _size.Width - width - 4) - box.Left, Math.Clamp(box.Top, 4, Math.Max(4, _size.Height - 30)) - box.Top);
        painter.Fill(box, isCurrent ? painter.Color : painter.Back.WithAlpha(240), 13);
        painter.Frame(box, isCurrent ? EditorTheme.Match : painter.Color.WithAlpha(110), 13, isCurrent ? 2 : 1);
        var color = isCurrent ? painter.Back : painter.Color;
        painter.Text(text, box.Left + 10, box.MidY + 4, textWidth + 2, 12, true, color: color);
        if (detail.Length > 0) painter.Text(detail, box.Left + 10 + textWidth + 8, box.MidY + 4, width, 10, alpha: 150, color: color);
    }

    const int WM_KEYDOWN = 0x100, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205;

    static nint At(Point place) => (place.Y << 16) | (place.X & 0xFFFF);
    static void Send(SkiaControl surface, int message, nint key, nint details) => SendMessage(surface.Handle, message, key, details);

    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint w, nint l);

    public void Dispose()
    {
        _closing.Cancel();
        End();
    }
}
