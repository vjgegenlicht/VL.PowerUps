using System.Runtime.InteropServices;
using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Summon;

public sealed partial class SummonPowerUp
{
    bool _isPressed;

    public bool PreFilterMessage(ref Message m)
    {
        if (_surface is not { } surface) return Listen(ref m);
        if (m.HWnd != surface.Handle)
        {
            if (m.Msg is WM_LBUTTONDOWN or WM_NCLBUTTONDOWN) Close();
            return false;
        }
        switch (m.Msg)
        {
            case WM_KEYDOWN or WM_SYSKEYDOWN:
                return Press(ref m);
            case WM_KEYUP or WM_SYSKEYUP:
                if ((Keys)(int)m.WParam is Keys.ControlKey or Keys.Menu) surface.Invalidate(); // the numbers go
                return (Keys)(int)m.WParam is not (Keys.ShiftKey or Keys.ControlKey); // Alt alone would open the menu
            case WM_CHAR:
                if ((char)m.WParam is >= ' ' and not '\x7f' and var letter) SetText(_text + letter);
                return true;
            case WM_DEADCHAR or WM_SYSCHAR:
                return true;
            case WM_MOUSEMOVE:
                Hover(m);
                return true;
            case WM_LBUTTONDOWN:
                _isPressed = true;
                return true;
            case WM_LBUTTONDBLCLK or WM_RBUTTONDOWN:
                return true;
            case WM_LBUTTONUP:
                if (!_isPressed) return true; // the button the link was drawn with, or the second click that opened it
                _isPressed = false;
                Click(m);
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

    /// <summary>Closed. Every message of the editor comes along here, so the cheap questions first.</summary>
    bool Listen(ref Message m)
    {
        if (m.Msg is not (WM_KEYDOWN or WM_SYSKEYDOWN or WM_LBUTTONDBLCLK)) return false;
        var isDouble = m.Msg == WM_LBUTTONDBLCLK;
        if (_swallowed != Keys.None && !isDouble)
        {
            if ((Keys)(int)m.WParam == _swallowed && (m.LParam & (1 << 30)) != 0) return true;
            _swallowed = Keys.None;
        }
        var isKey = !isDouble && (Keys)(int)m.WParam == (OpenKey.Keys & Keys.KeyCode) && OpenKey.Is(KeyOf(m));
        var isAtSelection = !isDouble && !isKey && (Keys)(int)m.WParam == (SelectionKey.Keys & Keys.KeyCode) && SelectionKey.Is(KeyOf(m));
        if (!isKey && !isAtSelection && !Options.Replaces.IsOn) return false;
        if (ActivePatch.Current is not { Control: SkiaControl target } active || m.HWnd != target.Handle) return false;
        if (PendingLink.Current is { } link)
        {
            if (isDouble) return link.Candidate == null && Control.ModifierKeys == Keys.None && OpenWithLink();
            if (isKey) return (m.LParam & (1 << 30)) == 0 && OpenWithLink();
            return !isAtSelection && !IsShortcut(m) && Continue(ref m);
        }
        if (IsEditingText(target)) return false;
        if (isAtSelection) return Control.MouseButtons == MouseButtons.None && OpenAtSelection(target);
        var mouse = target.PointToClient(Cursor.Position);
        if (isKey) return Control.MouseButtons == MouseButtons.None && Open(target, null, mouse);
        if (!isDouble || Control.ModifierKeys != Keys.None) return false;
        // On a node it changes the node, as in vvvv. The rest that is there has its own double click.
        mouse = new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF));
        if (ActivePatch.ViewsAt(target, mouse) is not { } views || VLSession.Instance?.CurrentSolution?.GetNewElement(active.Canvas) is not { } canvas) return false;
        var isMine = views.TrueForAll(v => v == "LinkView")
            || views.Contains("NodeView") && views.TrueForAll(v => v is "NodeView" or "PinView") && Spot.ElementAt(canvas, active.ToPatch(mouse)) is Node { IsAnyDefinition: false };
        return isMine && Open(target, null, mouse);
    }

    /// <summary>While a link is drawn, vvvv has a use for these.</summary>
    static bool IsShortcut(in Message m) => (KeyOf(m) & Keys.KeyCode) == Keys.Space || (KeyOf(m) & (Keys.Control | Keys.Alt)) is Keys.Control or Keys.Alt;

    Point _mouse = new(-1, -1);

    void Hover(in Message m)
    {
        // Windows sends this without a move as well, for example when something was drawn. Then the choice made with the keys stays.
        var mouse = new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF));
        if (mouse == _mouse) return;
        _mouse = mouse;
        var place = PlaceOf(m);
        var hovered = _areas.Find(a => a.Box.Contains(place)) is { Hint: not null } area ? area.Key : null;
        if (hovered != _hovered)
        {
            _hovered = hovered;
            _surface!.Invalidate();
        }
        if (RowAt(m) is not (var row and >= 0) || row == _current) return;
        (_current, _asked) = (row, null);
        _surface!.Invalidate();
    }

    void Click(in Message m)
    {
        var place = PlaceOf(m);
        if (_areas.Find(a => a.Box.Contains(place)) is { Run: { } run }) run();
        else if (RowAt(m) is var clicked and >= 0)
        {
            if (clicked != _current) (_current, _asked) = (clicked, null);
            if (Control.ModifierKeys == Keys.Control) Choose(clicked);
            else Take(Control.ModifierKeys == Keys.Shift);
        }
        else if (!_box.Contains(place)) Close();
    }

    bool Press(ref Message m)
    {
        var keys = KeyOf(m);
        var isRepeated = (m.LParam & (1 << 30)) != 0;
        if (_isRemoving && !isRepeated && (keys & Keys.KeyCode) is not (Keys.ShiftKey or Keys.ControlKey or Keys.Menu))
        {
            (_isRemoving, _message) = (false, null);
            _surface!.Invalidate();
            var which = (keys & Keys.KeyCode) - Keys.D1;
            if (which >= 0 && which < _labels.Count) RemoveLabel(_labels[which]);
            if (which is >= 0 and < 9 || keys == Keys.Escape) return true;
        }
        if (OpenKey.Is(keys) && (keys & Keys.KeyCode) != Keys.Tab)
        {
            if (!isRepeated) Close();
            return true;
        }
        if (SelectionKey.Is(keys))
        {
            if (!isRepeated) Turn(1);
            return true;
        }
        switch (keys)
        {
            case Keys.Escape: Close(); return true;
            case Keys.Enter: Take(false); return true;
            case Keys.Shift | Keys.Enter: Take(true); return true;
            case Keys.Control | Keys.Enter: HandOver(); return true;
            case Keys.F1: Help(); return true;
            case Keys.Up:
                // At the top it brings back what was typed the last time, as in a terminal
                if (_text.Length == 0 && _last.Length > 0 && !isRepeated && _current <= Math.Max(0, _rows.FindIndex(r => r.Kind != RowKind.Title))) Recall();
                else Move(-1);
                return true;
            case Keys.Down: Move(1); return true;
            case Keys.Left: Step(-1); return true;
            case Keys.Right: Step(1); return true;
            case Keys.PageUp: Move(-MaxRows); return true;
            case Keys.PageDown: Move(MaxRows); return true;
            case Keys.Home: Move(-_rows.Count); return true;
            case Keys.End: Move(_rows.Count); return true;
            case Keys.Tab:
                if (isRepeated) return true; // still held from opening it
                if (_current < _rows.Count && _rows[_current] is { Thing.CanBeSpread: true }) SwitchSpread();
                else if (_current < _rows.Count && _rows[_current].Kind == RowKind.Filter) Keep(_rows[_current].Filter);
                else if (_text.Length > 0 && _rows.FindIndex(r => r.Kind == RowKind.Filter) is var filter and >= 0) Keep(_rows[filter].Filter);
                else if (_text.Length == 0) Close();
                return true;
            case Keys.Back:
                if (_text.Length > 0) SetText(_text[..^1]);
                else if (!isRepeated) GoBack();
                return true;
            case Keys.Control | Keys.Back: SetText(""); return true;
            case Keys.Control | Keys.D: SwitchStar(_current < _rows.Count ? _rows[_current].Entry : null); return true;
            case Keys.Control | Keys.F: SwitchFilters(); return true;
            case Keys.Control | Keys.Space: Choose(_current); return true;
            case Keys.Control | Keys.A: ChooseAll(); return true;
            case Keys.Control | Keys.Up: Jump(-1); return true;
            case Keys.Control | Keys.Down: Jump(1); return true;
            case Keys.F2 or Keys.F3 or Keys.F4:
                if (isRepeated || _shelf == null) return true;
                _hasFilters = true; // so that one sees what changed
                SwitchAspect(keys - Keys.F2 + Aspect.Advanced);
                return true;
            case Keys.Control | Keys.V:
                if (System.Windows.Forms.Clipboard.ContainsText()) SetText(_text + System.Windows.Forms.Clipboard.GetText().Split('\n')[0].Trim());
                return true;
        }
        if ((keys & Keys.KeyCode) is Keys.ShiftKey or Keys.ControlKey or Keys.Menu)
        {
            if (!isRepeated && (keys & Keys.KeyCode) is Keys.ControlKey or Keys.Menu) _surface!.Invalidate(); // the numbers appear
            return (keys & Keys.KeyCode) == Keys.Menu;
        }
        if ((keys & Keys.KeyCode) is >= Keys.D1 and <= Keys.D9 and var digit && (keys & ~Keys.KeyCode) == Keys.Control)
        {
            var index = digit - Keys.D1;
            for (var row = _first; row < Math.Min(_rows.Count, _first + _visible); row++)
            {
                if (_rows[row].Kind == RowKind.Title || index-- > 0) continue;
                _current = row;
                Take(false);
                break;
            }
            return true;
        }
        if (((int)m.LParam >> 16 & 0xFF) == BesideOne && (keys & ~Keys.KeyCode) == Keys.Alt)
        {
            if (!isRepeated) SwitchLabels();
            return true;
        }
        if (PressWithAlt(keys, isRepeated)) return true;
        if (!IsText(m)) return (keys & (Keys.Control | Keys.Alt)) == 0; // Ctrl+S and the like still work
        Translate(m);
        return true;
    }

    /// <summary>One value, or a spread of them.</summary>
    void SwitchSpread()
    {
        if (_current >= _rows.Count || _rows[_current] is not { Thing: { CanBeSpread: true, Box: { } box } thing } row) return;
        var isSpread = !thing.IsSpread;
        _rows[_current] = row with { Thing = thing with { IsSpread = isSpread, Value = thing.ValueText is not { } text ? null : isSpread ? box.ParseSpread(text) : box.Parse(text) } };
        _surface?.Invalidate();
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
        _first = Math.Clamp(_first + by, 0, Math.Max(0, _rows.Count - _visible));
        Select(Math.Clamp(_current, _first, Math.Max(_first, Math.Min(_rows.Count, _first + _visible) - 1)));
        _surface?.Invalidate();
    }

    int Shown => Math.Min(MaxRows, _rows.Count);

    SKPoint PlaceOf(in Message m) => new((short)(m.LParam & 0xFFFF) * 96f / _surface!.DeviceDpi, (short)(m.LParam >> 16 & 0xFFFF) * 96f / _surface.DeviceDpi);

    int RowAt(in Message m)
    {
        var place = PlaceOf(m);
        if (!_box.Contains(place)) return -1;
        var row = (int)MathF.Floor((place.Y - _box.Top - _head) / RowHeight);
        return row >= 0 && row < _visible && _first + row < _rows.Count && _rows[_first + row].Kind != RowKind.Title ? _first + row : -1;
    }

    const int WM_NCLBUTTONDOWN = 0xA1, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_CHAR = 0x102, WM_DEADCHAR = 0x103, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_SYSCHAR = 0x106, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201,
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
}
