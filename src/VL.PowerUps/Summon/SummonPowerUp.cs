using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using VL.Core;
using VL.Core.Import;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Combo;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Summon;

/// <summary>
/// A fast way to place nodes: a key, a few letters, Enter. It is drawn into the patch, so nothing has to open, and a link in the hand stays there.
/// A library or category can be made a filter, and everything in it can be placed at once. vvvv's own node browser stays as it is, and one key hands over to it.
/// As long as it is closed, it only looks at keys that go to the patch.
/// </summary>
[ProcessNode(Name = "Summon")]
public sealed class SummonPowerUp : IMessageFilter, IDisposable
{
    const int MaxRows = 11, MaxTried = 400, MaxAtOnce = 200;
    const float Width = 380, RowHeight = 21, FieldHeight = 30, KindsHeight = 20, HeadHeight = FieldHeight + KindsHeight, InfoHeight = 58;

    internal static readonly KeyShortcut OpenKey = KeyShortcut.Define("Summon.Open", "Summon", "Type a node", Keys.Tab);

    internal static SummonPowerUp? Instance { get; private set; }

    enum RowKind { Node, Filter, All }
    readonly record struct Row(RowKind Kind, NodeEntry? Entry = null, Filter Filter = default, string? Note = null);

    readonly PatchSelection _selection = new();
    readonly List<Filter> _filters = new(); // they stay when it closes
    readonly Dictionary<NodeEntry, string?> _inputs = new(); // where the link would go. Null: nowhere
    Usage? _usage;

    SkiaControl? _surface; // null: closed
    object? _handler; // vvvv's link, if there is one
    Pin? _start;
    Patch? _patch;
    Canvas? _canvas;
    Point _center;
    PointF _place;
    string _text = "";
    Task<NodeIndex>? _reading;
    Task<Habits>? _learning;
    NodeIndex? _index;
    Search? _search;
    string? _above; // the node whose usual followers come first
    List<NodeName> _following = [];
    List<NodeEntry> _found = [];
    readonly List<Row> _rows = new();
    int _current, _first;
    bool _isFiltering;
    string? _message;
    SKRect _box;

    public SummonPowerUp() => Instance = this;

    public void Update()
    {
        var isOn = PowerUpInfo.Summon.IsOn;
        if (isOn != _isFiltering)
        {
            if (isOn) Application.AddMessageFilter(this);
            else Application.RemoveMessageFilter(this);
            _isFiltering = isOn;
            Close();
        }
        if (_surface is not { } surface) return;
        if (surface.IsDisposed || !surface.Focused || ActivePatch.Current?.Control != surface || PendingLink.Current?.Handler != _handler) Close();
        else if (_search == null) Prepare();
    }

    /// <summary>vvvv edits labels and values in the same window, then the key belongs to the text.</summary>
    static bool IsEditingText(Control surface) => surface.GetType().GetProperty("HasFocus")?.GetValue(surface) is not false;

    bool Open(SkiaControl surface, Pin? start, Point place)
    {
        if (ActivePatch.Current is not { } active || active.Control != surface || VLSession.Instance?.CurrentSolution is not { } solution) return false;
        var at = active.ToPatch(place);
        if (solution.GetNewElement(active.Canvas) is not { } canvas || (start?.ParentNode?.ParentPatch ?? ActivePatch.PatchAt(at)) is not { IsDataflow: true } patch) return false; // only definitions there, that's for vvvv
        Close();
        (_surface, _start, _patch, _canvas, _center, _place) = (surface, start, patch, canvas, place, at);
        _handler = PendingLink.Current?.Handler;
        (_text, _current, _first, _message, _search, _index, _kind) = ("", 0, 0, null, null, null, NodeKind.All);
        _isPressed = _takesSoon = false;
        _inputs.Clear();
        _rows.Clear();
        _found = [];
        _usage ??= new();
        FindAbove(solution);
        var scope = patch.GetResolver().Scope;
        _reading = Task.Run(() => NodeIndex.Of(scope));
        _learning = Habits.Get();
        surface.OnRender += Render;
        surface.Invalidate();
        return true;
    }

    /// <summary>Someone starts to type while the ring of <see cref="ComboPowerUp"/> is open.</summary>
    internal bool Continue(Pin start, ref Message m)
    {
        if (!_isFiltering || !IsText(m) || ActivePatch.Current?.Control is not SkiaControl surface) return false;
        if (!Open(surface, start, surface.PointToClient(Cursor.Position))) return false;
        Translate(m);
        return true;
    }

    void Close()
    {
        if (_surface is not { } surface) return;
        surface.OnRender -= Render;
        if (!surface.IsDisposed) surface.Invalidate();
        (_surface, _start, _patch, _canvas, _handler, _search, _index, _reading) = (null, null, null, null, null, null, null, null);
        _inputs.Clear();
        _rows.Clear();
        _found = [];
    }

    /// <summary>The nodes are read in the background. Nearly always that's done in the next frame.</summary>
    void Prepare()
    {
        if (_reading is not { IsCompleted: true } reading || _learning is not { IsCompleted: true } learning) return;
        if (!reading.IsCompletedSuccessfully)
        {
            Trace.TraceError($"VL.PowerUps, Summon: {reading.Exception}");
            Close();
            return;
        }
        _index = reading.Result;
        StartSearch();
        if (_takesSoon && _text.Length > 0) Take(_staysOpen);
        _takesSoon = false;
    }

    void StartSearch()
    {
        var habits = _learning is { IsCompletedSuccessfully: true } learned ? learned.Result : null;
        var after = new Dictionary<NodeName, int>();
        if (habits != null && _aboveName is { } above)
            foreach (var move in habits.After(above).OrderByDescending(m => _start != null && m.Output == _start.Name.ToString())) after.TryAdd(move.Node, after.Count);
        _following = after.OrderBy(a => a.Value).Select(a => a.Key).ToList();
        _search = new Search(_index!, habits, _usage!, after, _filters) { Kind = _kind };
        Refresh();
    }

    NodeName? _aboveName;

    /// <summary>The node the link comes from, or the only one that is selected.</summary>
    void FindAbove(Solution solution)
    {
        (_above, _aboveName) = (null, null);
        var node = _start?.ParentNode;
        if (node == null)
        {
            _selection.Update();
            if (_selection.Elements.Take(2).ToList() is [Node selected]) node = solution.GetNewElement(selected);
        }
        if (node == null || node.IsAnyDefinition) return;
        _aboveName = ComboPowerUp.NameOf(node);
        _above = _aboveName.Value.Name;
    }

    // ---- The list

    void Refresh()
    {
        if (_search == null || _index == null) return;
        (_current, _first) = (0, 0);
        _rows.Clear();
        _found = _search.Find(_text);
        var isBrowsing = _text.Trim().Length == 0;
        if (isBrowsing && _filters.Count == 0)
        {
            // Nothing typed yet: what usually comes next, then what was taken lately
            foreach (var (names, note) in new[] { (_following, _above == null ? "" : $"often after {_above}"), (_usage!.Recent.ToList(), "recent") })
            {
                var count = 0;
                foreach (var name in names)
                {
                    if (count == 6 || _rows.Count == MaxRows) break;
                    if (_index.Find(name) is not { } entry || _rows.Exists(r => r.Entry == entry) || _kind != NodeKind.All && entry.Kind != _kind || !Fits(entry)) continue;
                    _rows.Add(new Row(RowKind.Node, entry, Note: note));
                    count++;
                }
            }
        }
        else
        {
            if (_start != null)
            {
                // Only as many as can be looked at. Whether types fit takes longer than all the rest.
                var fitting = new List<NodeEntry>();
                foreach (var entry in _found.Take(MaxTried))
                {
                    if (Fits(entry)) fitting.Add(entry);
                    if (fitting.Count == 60) break;
                }
                _found = fitting;
            }
            _rows.AddRange(_found.Select(e => new Row(RowKind.Node, e)));
            // One place below the best node, so that Enter still takes that one. But whoever types the name of a library means it.
            var filters = isBrowsing ? [] : _search.FiltersFor(_text).Where(f => f.Count > 1).Select(f => new Row(RowKind.Filter, Filter: f)).ToList();
            var text = _text.Trim();
            var isMeant = filters is [{ Filter: { IsLibrary: true, Name: var library } }, ..] && (library.Equals(text, StringComparison.OrdinalIgnoreCase) || library.EndsWith("." + text, StringComparison.OrdinalIgnoreCase))
                && _found.FirstOrDefault()?.Name.Equals(text, StringComparison.OrdinalIgnoreCase) != true;
            _rows.InsertRange(isMeant ? 0 : Math.Min(1, _rows.Count), filters);
            if (_start == null && _filters.Exists(f => !f.IsLibrary) && Together.Count() is > 1 and <= MaxAtOnce)
            {
                _rows.Insert(0, new Row(RowKind.All));
                _current = 1; // seen, but not what Enter takes
            }
        }
        _surface?.Invalidate();
    }

    bool Fits(NodeEntry entry)
    {
        if (_start == null) return true;
        if (!_inputs.TryGetValue(entry, out var input)) _inputs[entry] = input = InputFor(entry.Definition);
        return input != null;
    }

    static bool IsShown(IPinDefinitionSymbol pin) => pin.Visibility == PinVisibility.Visible && pin.Name != "Node Context";

    string? InputFor(INodeDefinitionSymbol definition)
    {
        var inputs = definition.Inputs.Where(IsShown).ToList();
        // The one with the same name first, like Layer to Layer
        var name = _start!.Name.ToString();
        return inputs.OrderByDescending(i => i.Name == name).FirstOrDefault(i => Planting.Fits(_start, i) ?? i.Name == name)?.Name;
    }

    void Move(int by)
    {
        if (_rows.Count == 0) return;
        _current = Math.Abs(by) == 1 ? (_current + by + _rows.Count) % _rows.Count : Math.Clamp(_current + by, 0, _rows.Count - 1);
        _surface?.Invalidate();
    }

    void SetText(string text)
    {
        (_text, _message) = (text, null);
        Refresh();
        _surface?.Invalidate();
    }

    void AddFilter(Filter filter)
    {
        // A category replaces another one: only one of them can be meant
        _filters.RemoveAll(f => f.IsLibrary == filter.IsLibrary);
        _filters.Add(filter);
        _text = "";
        Show(NodeKind.All); // maybe there is none of that kind in it
    }

    void RemoveFilter()
    {
        _filters.RemoveAt(_filters.Count - 1);
        SetText("");
    }

    // ---- Placing

    /// <param name="staysOpen">For several nodes in a row.</param>
    void Take(bool staysOpen)
    {
        if (_surface is not { } surface) return;
        if (_search == null) (_takesSoon, _staysOpen) = (true, staysOpen); // typed faster than the nodes were read
        if (_current >= _rows.Count) return;
        var row = _rows[_current];
        switch (row.Kind)
        {
            case RowKind.Filter:
                AddFilter(row.Filter);
                return;
            case RowKind.All:
                PlaceAll();
                return;
        }
        var entry = row.Entry!;
        try
        {
            var solution = VLSession.Instance!.CurrentSolution;
            var (patch, canvas, start) = (solution.GetNewElement(_patch!), solution.GetNewElement(_canvas!), _start == null ? null : solution.GetNewElement(_start));
            if (Resolve(entry, patch) is not { } resolved) return;
            var input = start == null ? null : InputFor(resolved.Definition);
            var changed = Planting.Add(solution, canvas, patch, _place, resolved.Reference, resolved.Definition, start, input);
            _usage!.Add(entry.Id);
            staysOpen &= start == null;
            if (!staysOpen) Close();
            if (start != null) SendMessage(surface.Handle, WM_KEYDOWN, (nint)Keys.Escape, 1); // vvvv's own link did its part
            changed.MakeCurrent();
            if (staysOpen)
            {
                _place.Y += 40;
                (_message, _text) = ($"{entry.Name} placed", "");
                Refresh();
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException)
        {
            Trace.TraceError($"VL.PowerUps, Summon: {e}");
            _message = "That didn't work here. Nothing was changed";
            surface.Invalidate();
        }
    }

    (ChoiceBasedNodeReference Reference, INodeDefinitionSymbol Definition)? Resolve(NodeEntry entry, Patch patch)
    {
        var resolver = patch.GetResolver();
        var reference = entry.Definition.ToNodeReference(resolver);
        // With overloads vvvv takes the shortest one
        if (reference.Resolve(resolver) is { Success: true, ResolvedSymbol: { } definition }) return (reference, definition);
        _message = $"vvvv doesn't find {entry.Name} from here";
        _surface?.Invalidate();
        return null;
    }

    /// <summary>What "Place all" means. A member of a type can't do anything without one, so it is only there if the user looks at those.</summary>
    IEnumerable<NodeEntry> Together => _kind == NodeKind.Type ? _found : _found.Where(e => e.Kind != NodeKind.Type);

    /// <summary>All that is listed, in rows like a text, one block for each category.</summary>
    void PlaceAll()
    {
        const float RowWidth = 900, Gap = 20, RowGap = 41;
        if (_surface is not { } surface || VLSession.Instance?.CurrentSolution is not { } solution) return;
        var entries = Together.OrderBy(e => e.Category, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var (x, y, height, count, category) = (0f, 0f, 0f, 0, (string?)null);
        try
        {
            foreach (var entry in entries)
            {
                var patch = solution.GetNewElement(_patch!);
                if (Resolve(entry, patch) is not { } resolved) continue;
                if (x > RowWidth || category != null && category != entry.Category)
                {
                    y += height + RowGap + (category != entry.Category ? RowGap : 0);
                    (x, height) = (0, 0);
                }
                category = entry.Category;
                var made = patch.AddNode(new PointF(_place.X + x, _place.Y + y), resolved.Reference, resolved.Definition, solution.GetNewElement(_canvas!));
                var bounds = made.Bounds;
                // How wide it is, vvvv only knows after drawing it: by its name or by its pins
                var pins = Math.Max(resolved.Definition.Inputs.Count(IsShown), resolved.Definition.Outputs.Count(IsShown));
                x += Math.Max(bounds.Size.Width, Math.Max(entry.Name.Length * 6.5f + 16, pins * 20)) + Gap;
                height = Math.Max(height, bounds.Size.Height);
                solution = made.Solution;
                count++;
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException)
        {
            Trace.TraceError($"VL.PowerUps, Summon: {e}");
            _message = "That didn't work here. Nothing was changed";
            surface.Invalidate();
            return;
        }
        if (count == 0) return;
        Close();
        solution.MakeCurrent(); // all in one, so one undo takes them back
    }

    /// <summary>For what this one can't do, like IO boxes, new definitions and choosing an overload. The text goes along.</summary>
    void HandOver()
    {
        if (_surface is not { } surface || ActivePatch.CurrentView is not { } view) return;
        var (text, place, isLinking) = (_text, _center, _handler != null);
        Close();
        if (isLinking) SendMessage(surface.Handle, WM_KEYDOWN, (nint)Keys.Tab, 1);
        else
        {
            foreach (var message in new[] { WM_LBUTTONDOWN, WM_LBUTTONUP, WM_LBUTTONDBLCLK, WM_LBUTTONUP })
                SendMessage(surface.Handle, message, message == WM_LBUTTONUP ? 0 : 1, At(place));
        }
        if (HighScore.Counter.s_getBrowser?.Invoke(view) is not { } browser || text.Length == 0) return;
        // vvvv empties the field when the window appears, so afterwards
        browser.Shown += (_, _) => browser.BeginInvoke(() =>
        {
            if (browser.Controls.OfType<TextBox>().FirstOrDefault() is not { } field) return;
            field.Text = text;
            field.SelectionStart = text.Length;
        });
    }

    // ---- Keys and mouse

    public bool PreFilterMessage(ref Message m)
    {
        if (_surface is not { } surface)
        {
            // Every message of the editor comes along here: the cheap questions first
            if (m.Msg is not (WM_KEYDOWN or WM_SYSKEYDOWN) || (Keys)(int)m.WParam != (OpenKey.Keys & Keys.KeyCode) || !OpenKey.Is(KeyOf(m))) return false;
            if (ActivePatch.Current is not { Control: SkiaControl target } || m.HWnd != target.Handle) return false;
            if (Control.MouseButtons != MouseButtons.None || PendingLink.Current != null || IsEditingText(target)) return false;
            return Open(target, null, target.PointToClient(Cursor.Position));
        }
        if (m.HWnd != surface.Handle)
        {
            if (m.Msg is WM_LBUTTONDOWN or WM_NCLBUTTONDOWN) Close();
            return false;
        }
        switch (m.Msg)
        {
            case WM_KEYDOWN or WM_SYSKEYDOWN:
                return Press(ref m);
            case WM_KEYUP:
                return (Keys)(int)m.WParam is not (Keys.ShiftKey or Keys.ControlKey or Keys.Menu);
            case WM_CHAR:
                if ((char)m.WParam is >= ' ' and not '\x7f' and var letter) SetText(_text + letter);
                return true;
            case WM_DEADCHAR:
                return true;
            case WM_MOUSEMOVE:
                if (RowAt(m) is var row and >= 0 && row != _current)
                {
                    _current = row;
                    surface.Invalidate();
                }
                return true;
            case WM_LBUTTONDOWN:
                _isPressed = true;
                return true;
            case WM_LBUTTONDBLCLK or WM_RBUTTONDOWN:
                return true;
            case WM_LBUTTONUP:
                if (!_isPressed) return true; // the button the link was drawn with
                _isPressed = false;
                if (RowAt(m) is var clicked and >= 0)
                {
                    _current = clicked;
                    Take(Control.ModifierKeys == Keys.Shift);
                }
                else if (KindAt(m) is { } kind) Show(kind);
                else if (!IsInBox(m)) Close();
                return true;
            case WM_RBUTTONUP:
                Close();
                return true;
            case WM_MOUSEWHEEL:
                Scroll((short)(m.WParam >> 16) > 0 ? -3 : 3);
                return true;
        }
        return false;
    }
    bool _isPressed, _takesSoon, _staysOpen;

    bool Press(ref Message m)
    {
        var keys = KeyOf(m);
        var isRepeated = (m.LParam & (1 << 30)) != 0;
        if (OpenKey.Is(keys) && (keys & Keys.KeyCode) != Keys.Tab)
        {
            if (!isRepeated) Close();
            return true;
        }
        switch (keys)
        {
            case Keys.Escape: Close(); return true;
            case Keys.Enter: Take(false); return true;
            case Keys.Shift | Keys.Enter: Take(true); return true;
            case Keys.Control | Keys.Enter: HandOver(); return true;
            case Keys.Up: Move(-1); return true;
            case Keys.Down: Move(1); return true;
            case Keys.Left: Show(s_kinds[((int)_kind + s_kinds.Length - 1) % s_kinds.Length]); return true;
            case Keys.Right: Show(s_kinds[((int)_kind + 1) % s_kinds.Length]); return true;
            case Keys.PageUp: Move(-MaxRows); return true;
            case Keys.PageDown: Move(MaxRows); return true;
            case Keys.Tab:
                if (isRepeated) return true; // still held from opening it
                if (_rows.FindIndex(r => r.Kind == RowKind.Filter) is var filter and >= 0) AddFilter(_rows[filter].Filter);
                else if (_text.Length == 0) Close();
                return true;
            case Keys.Back:
                if (_text.Length > 0) SetText(_text[..^1]);
                else if (_filters.Count > 0 && !isRepeated) RemoveFilter();
                return true;
            case Keys.Control | Keys.Back: SetText(""); return true;
            case Keys.Control | Keys.V:
                if (System.Windows.Forms.Clipboard.ContainsText()) SetText(_text + System.Windows.Forms.Clipboard.GetText().Split('\n')[0].Trim());
                return true;
        }
        if ((keys & Keys.KeyCode) is Keys.ShiftKey or Keys.ControlKey or Keys.Menu) return false;
        if (!IsText(m)) return (keys & (Keys.Control | Keys.Alt)) == 0; // Ctrl+S and the like still work
        Translate(m);
        return true;
    }

    static bool IsText(in Message m)
    {
        if (m.Msg != WM_KEYDOWN && m.Msg != WM_SYSKEYDOWN) return false;
        var keys = KeyOf(m);
        var special = keys & (Keys.Control | Keys.Alt);
        return special is Keys.None or (Keys.Control | Keys.Alt) // AltGr
            && (keys & Keys.KeyCode) is Keys.Space or >= Keys.D0 and <= Keys.Z or >= Keys.NumPad0 and <= Keys.Divide or >= Keys.Oem1 and <= Keys.Oem102;
    }

    static Keys KeyOf(in Message m) => Minimap.MinimapShortcuts.KeyOf(m, out _) ?? Keys.None;

    /// <summary>Windows makes a letter of the key, for any keyboard layout. It arrives as the next message.</summary>
    static void Translate(in Message m)
    {
        var message = new MSG { Window = m.HWnd, Id = m.Msg, W = m.WParam, L = m.LParam };
        TranslateMessage(ref message);
    }

    void Scroll(int by)
    {
        _first = Math.Clamp(_first + by, 0, Math.Max(0, _rows.Count - Shown));
        _current = Math.Clamp(_current, _first, Math.Max(_first, Math.Min(_rows.Count, _first + Shown) - 1));
        _surface?.Invalidate();
    }

    int Shown => Math.Min(MaxRows, _rows.Count);

    SKPoint PlaceOf(in Message m) => new((short)(m.LParam & 0xFFFF) * 96f / _surface!.DeviceDpi, (short)(m.LParam >> 16 & 0xFFFF) * 96f / _surface.DeviceDpi);
    bool IsInBox(in Message m) => _box.Contains(PlaceOf(m));

    int RowAt(in Message m)
    {
        var place = PlaceOf(m);
        if (!_box.Contains(place)) return -1;
        var row = (int)MathF.Floor((place.Y - _box.Top - HeadHeight) / RowHeight);
        return row >= 0 && row < _visible && _first + row < _rows.Count ? _first + row : -1;
    }
    int _visible;

    static readonly NodeKind[] s_kinds = Enum.GetValues<NodeKind>();
    NodeKind _kind;
    readonly float[] _kindEnds = new float[s_kinds.Length];

    void Show(NodeKind kind)
    {
        _kind = kind;
        if (_search != null) _search.Kind = kind;
        Refresh();
        _surface?.Invalidate();
    }

    NodeKind? KindAt(in Message m)
    {
        var place = PlaceOf(m);
        if (!_box.Contains(place) || place.Y < _box.Top + FieldHeight || place.Y > _box.Top + HeadHeight) return null;
        var at = Array.FindIndex(_kindEnds, end => place.X < end);
        return at < 0 ? null : s_kinds[at];
    }

    // ---- Drawing

    void Render(CallerInfo caller)
    {
        if (_surface is not { } surface) return;
        var canvas = caller.Canvas;
        var saved = canvas.Save();
        try
        {
            var dpi = surface.DeviceDpi / 96f;
            canvas.SetMatrix(SKMatrix.CreateScale(dpi, dpi));
            using var painter = new Painter(canvas);
            Draw(painter, new SKSize(surface.ClientSize.Width / dpi, surface.ClientSize.Height / dpi), new SKPoint(_center.X / dpi, _center.Y / dpi));
        }
        catch (Exception e)
        {
            Trace.TraceError($"VL.PowerUps, Summon: {e}"); // it must not reach vvvv, that would stop drawing the patch
        }
        finally
        {
            canvas.RestoreToCount(saved);
        }
    }

    void Draw(Painter painter, SKSize size, SKPoint center)
    {
        var width = Math.Min(Width, size.Width - 8);
        var info = size.Height > 260 ? InfoHeight : 0;
        _visible = Math.Clamp((int)((size.Height - HeadHeight - info - 12) / RowHeight), 1, Math.Max(1, Shown));
        if (_current < _first) _first = _current;
        if (_current >= _first + _visible) _first = _current - _visible + 1;
        var height = HeadHeight + _visible * RowHeight + info + 6;
        _box = SKRect.Create(Math.Clamp(center.X - 12, 4, Math.Max(4, size.Width - width - 4)), Math.Clamp(center.Y - FieldHeight / 2, 4, Math.Max(4, size.Height - height - 4)), width, height);
        painter.Fill(SKRect.Inflate(_box, 1.5f, 1.5f), SKColors.Black.WithAlpha(45), 8);
        painter.Fill(_box, painter.Back, 7);
        painter.Frame(_box, painter.Color.WithAlpha(120), 7);

        // What is typed
        var x = _box.Left + 10;
        var line = _box.Top + FieldHeight / 2 + 4.5f;
        foreach (var filter in _filters)
        {
            var name = filter.IsLibrary ? filter.Name : filter.Name[(filter.Name.LastIndexOf('.') + 1)..];
            var chip = SKRect.Create(x, _box.Top + 6, Math.Min(painter.Measure(name, 11, true) + 14, width / 2 - 20), FieldHeight - 12);
            painter.Fill(chip, EditorTheme.Match.WithAlpha(60), 9);
            painter.Frame(chip, EditorTheme.Match, 9);
            painter.Text(name, chip.Left + 7, line - 0.5f, chip.Width - 12, 11, true);
            x = chip.Right + 6;
        }
        if (_text.Length > 0) x += painter.Text(_text, x, line, _box.Right - x - 60, 13, true, fromStart: true) + 1;
        painter.Fill(SKRect.Create(x, _box.Top + 7, 1.5f, FieldHeight - 14), EditorTheme.Match);
        var right = _message ?? (_search == null ? "reading\u2026" : _text.Length == 0 && _filters.Count == 0 ? _start == null ? "type a node, library or category" : $"type what comes after {_above}" : _found.Count == 0 ? "nothing found" : $"{_found.Count}");
        var rightWidth = painter.Measure(right, 10);
        if (_box.Right - 10 - rightWidth > x + 8) painter.Text(right, _box.Right - 10 - rightWidth, line - 0.5f, rightWidth + 2, 10, alpha: 140);
        x = _box.Left + 10;
        for (var i = 0; i < s_kinds.Length; i++)
        {
            var isOn = s_kinds[i] == _kind;
            var name = s_kinds[i].ToString();
            var length = painter.Text(name, x, _box.Top + FieldHeight + 12, 90, 10.5f, isOn, (byte)(isOn ? 255 : 130));
            if (isOn) painter.Fill(SKRect.Create(x, _box.Top + HeadHeight - 4, length, 2), EditorTheme.Match);
            _kindEnds[i] = x + length + 7;
            x += length + 14;
        }
        painter.Fill(SKRect.Create(_box.Left + 1, _box.Top + HeadHeight - 1, width - 2, 1), painter.Color.WithAlpha(40));

        for (var i = 0; i < _visible && _first + i < _rows.Count; i++)
            DrawRow(painter, _rows[_first + i], SKRect.Create(_box.Left + 3, _box.Top + HeadHeight + i * RowHeight, width - 6, RowHeight), _first + i == _current);
        if (_rows.Count > _visible)
        {
            var track = _visible * RowHeight - 4;
            var length = Math.Max(14, track * _visible / _rows.Count);
            painter.Fill(SKRect.Create(_box.Right - 4, _box.Top + HeadHeight + 2 + (track - length) * _first / (_rows.Count - _visible), 2, length), painter.Color.WithAlpha(110), 1);
        }
        if (info > 0) DrawInfo(painter, SKRect.Create(_box.Left + 10, _box.Bottom - info - 2, width - 20, info));
    }

    void DrawRow(Painter painter, Row row, SKRect area, bool isCurrent)
    {
        if (isCurrent) painter.Fill(area, painter.Color, 4);
        var color = isCurrent ? painter.Back : painter.Color;
        var line = area.MidY + 4;
        var x = area.Left + 7;
        switch (row.Kind)
        {
            case RowKind.Filter:
                x += painter.Text($"Only {row.Filter.Name}", x, line, area.Width - 120, 12, color: isCurrent ? color : EditorTheme.Match);
                painter.Text($"{(row.Filter.IsLibrary ? "library" : "category")}, {row.Filter.Count} nodes, Tab", x + 10, line, area.Right - x - 16, 10, alpha: 150, color: color);
                return;
            case RowKind.All:
                painter.Text($"Place all {Together.Count()}", x, line, area.Width - 14, 12, color: isCurrent ? color : EditorTheme.Match);
                return;
        }
        var entry = row.Entry!;
        byte alpha = (byte)(entry.Aside == null ? 255 : 150);
        // The part that was typed stands out
        var text = _text.Trim();
        var at = text.Length == 0 ? -1 : entry.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            var start = x + painter.Measure(entry.Name[..at], 12, true);
            painter.Fill(SKRect.Create(start, area.Bottom - 4, painter.Measure(entry.Name.Substring(at, text.Length), 12, true), 1.5f), EditorTheme.Match);
        }
        x += painter.Text(entry.Name, x, line, area.Width * 0.62f, 12, true, alpha, color) + 8;
        var detail = row.Note is { Length: > 0 } note ? note : entry.Aside is { } aside ? $"{entry.Category}, {aside}" : entry.Category;
        painter.Text(detail, x, line, area.Right - x - 8, 10, alpha: 150, color: color, fromStart: row.Note is null or "");
    }

    void DrawInfo(Painter painter, SKRect area)
    {
        painter.Fill(SKRect.Create(area.Left - 9, area.Top, area.Width + 18, 1), painter.Color.WithAlpha(40));
        var (first, second, third) = ("", "", "");
        var row = _current < _rows.Count ? _rows[_current] : default;
        if (row.Entry?.Definition is { } definition)
        {
            var kind = row.Entry.Kind == NodeKind.Type ? $"Belongs to {definition.ContainingType?.Name}," : row.Entry.Kind.ToString();
            first = $"{kind} from {row.Entry.Library}{(row.Entry.Variants > 1 ? $", {row.Entry.Variants} variants" : "")}";
            if (definition.Summary?.ReplaceLineEndings(" ").Trim() is { Length: > 0 } summary) first = summary;
            second = "In: " + Pins(definition.Inputs);
            third = "Out: " + Pins(definition.Outputs);
        }
        else if (row.Kind == RowKind.Filter && _rows.Count > 0) (first, second) = ("Stays on until you remove it with Backspace.", row.Filter.IsLibrary ? "" : "Then you can also place all of them.");
        else if (row.Kind == RowKind.All) (first, second) = ($"{string.Join(", ", _filters.Select(f => f.Name))}, one block for each category.", "They run as soon as they are placed. One undo takes them back.");
        else (first, second) = ("Enter places it, Shift+Enter and goes on.", "Ctrl+Enter opens vvvv's node browser.");
        painter.Text(first, area.Left, area.Top + 16, area.Width, 11);
        painter.Text(second, area.Left, area.Top + 32, area.Width, 10, alpha: 170);
        painter.Text(third, area.Left, area.Top + 47, area.Width, 10, alpha: 170);

        static string Pins(System.Collections.Immutable.ImmutableArray<IPinDefinitionSymbol> pins)
        {
            var names = pins.Where(IsShown).Select(p => p.Name).ToList();
            return names.Count == 0 ? "nothing" : string.Join(", ", names);
        }
    }

    const int WM_NCLBUTTONDOWN = 0xA1, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_CHAR = 0x102, WM_DEADCHAR = 0x103, WM_SYSKEYDOWN = 0x104, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201,
        WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A;

    static nint At(Point place) => (place.Y << 16) | (place.X & 0xFFFF);

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public nint Window;
        public int Id;
        public nint W, L;
        public int Time, X, Y;
    }

    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG message);
    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint w, nint l);

    public void Dispose()
    {
        Close();
        if (_isFiltering) Application.RemoveMessageFilter(this);
        _isFiltering = false;
        if (Instance == this) Instance = null;
    }
}
