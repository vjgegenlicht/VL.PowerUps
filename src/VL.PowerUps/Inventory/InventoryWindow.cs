using SkiaSharp;
using VL.Core;
using VL.Lang.PublicAPI;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;
using VL.Skia;
using VL.UI.Forms;

namespace VL.PowerUps.Inventory;

/// <summary>
/// A slot for each power-up with a window, like the inventory of a game. A key, a click or Enter takes it out or puts it back, and the inventory is gone.
/// Below that it says how the tools for a link in the hand work, because those have no window.
/// </summary>
sealed class InventoryWindow : Form
{
    const int Columns = 5;
    const float Slot = 92, Gap = 8, Margin_ = 14, PixelSize = 4;

    /// <param name="PowerUp">Null for the settings.</param>
    readonly record struct Item(PowerUpInfo? PowerUp, Keys Key);

    // All keys can be reached with the left hand
    static readonly Item[] s_items =
    [
        new(PowerUpInfo.Minimap, Keys.D1), new(PowerUpInfo.TabDeck, Keys.D2), new(PowerUpInfo.FastTravel, Keys.D3), new(PowerUpInfo.SavePoint, Keys.D4), new(PowerUpInfo.Respawn, Keys.D5),
        new(PowerUpInfo.Cooldown, Keys.Q), new(PowerUpInfo.Playtime, Keys.W), new(PowerUpInfo.HighScore, Keys.E), new(null, Keys.R),
    ];

    readonly SkiaControl _surface;
    readonly Sheet<int> _sheet = new(); // one more than the index, because 0 is nothing
    int _current;
    bool _isClosing;
    PowerUpInfo? _from; // the window the user comes from

    public InventoryWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        _surface = new SkiaControl { Dock = DockStyle.Fill, RenderContextProvider = AppHost.Global.GetRenderContextProvider() };
        _surface.OnRender += Render;
        _surface.MouseMove += (_, e) => { if (_sheet.TargetAt(e.Location) is > 0 and var item) Choose(item - 1); };
        _surface.MouseUp += (_, e) => { if (_sheet.TargetAt(e.Location) is > 0 and var item) Take(s_items[item - 1], e.Button == MouseButtons.Right); };
        Controls.Add(_surface);
        Deactivate += (_, _) => { if (!_isClosing) Close(); };
    }

    public void ShowOver(Form owner, Control? patch)
    {
        _from = PowerUpInfo.All.FirstOrDefault(p => p.HasFocus?.Invoke() == true);
        var dpi = owner.DeviceDpi / 96f;
        var rows = (s_items.Length + Columns - 1) / Columns;
        Size = new Size((int)((Columns * (Slot + Gap) - Gap + 2 * Margin_) * dpi), (int)((rows * (Slot + Gap) + 2 * Margin_ + 78) * dpi));
        var area = patch?.RectangleToScreen(patch.ClientRectangle) ?? owner.Bounds;
        var screen = Screen.FromControl(owner).WorkingArea;
        Location = new Point(Math.Clamp(area.Left + (area.Width - Width) / 2, screen.Left, Math.Max(screen.Left, screen.Right - Width)),
            Math.Clamp(area.Top + (area.Height - Height) / 2, screen.Top, Math.Max(screen.Top, screen.Bottom - Height)));
        Show(owner);
        Activate();
    }

    void Choose(int item)
    {
        if (item == _current) return;
        _current = item;
        _surface.Invalidate();
    }

    /// <param name="byKeys">Goes into a window that is open, instead of closing it.</param>
    void Take(Item item, bool settings = false, bool byKeys = false)
    {
        var owner = Owner;
        _isClosing = true;
        Close();
        if (item.PowerUp is { IsOn: true, Toggle: { } toggle } && !settings)
        {
            ActivePatch.Current?.Control.Focus();
            PowerUpInfo.IsByKeys = byKeys && item.PowerUp != _from;
            try
            {
                toggle();
            }
            finally
            {
                PowerUpInfo.IsByKeys = false;
            }
        }
        else SettingsDialog.Open(owner, item.PowerUp); // one that is switched off can be switched on there
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var item = Array.FindIndex(s_items, i => i.Key == keyData);
        if (item >= 0) Take(s_items[item], byKeys: true);
        else switch (keyData)
        {
            case Keys.Escape: Close(); break;
            case Keys.Return or Keys.Space: Take(s_items[_current], byKeys: true); break;
            case Keys.F or Keys.Apps or Keys.Return | Keys.Shift or Keys.F10 | Keys.Shift: Take(s_items[_current], settings: true); break;
            case Keys.Left: Choose(Math.Max(0, _current - 1)); break;
            case Keys.Right or Keys.Tab: Choose((_current + 1) % s_items.Length); break;
            case Keys.Up: Choose(_current >= Columns ? _current - Columns : _current); break;
            case Keys.Down: Choose(Math.Min(s_items.Length - 1, _current + Columns)); break;
            default:
                // Its own shortcut closes it again, the others work too
                if (IDevSession.Current?.Commands?.TryGetCommand((VL.Lib.IO.Keys)keyData, out var command) != true || !command!.IsEnabled) return base.ProcessCmdKey(ref msg, keyData);
                _isClosing = true;
                command.Execute();
                if (!IsDisposed && KeyShortcut.Get("Open.Power-ups")?.Is(keyData) != true) Close();
                break;
        }
        return true;
    }

    void Render(CallerInfo caller)
    {
        var canvas = caller.Canvas;
        var dpi = DeviceDpi / 96f;
        var saved = canvas.Save();
        var (width, height) = (_surface.ClientSize.Width / dpi, _surface.ClientSize.Height / dpi);
        _sheet.Begin(canvas, dpi, SKRect.Create(width, height));
        for (var i = 0; i < s_items.Length; i++) DrawSlot(i, SKRect.Create(Margin_ + i % Columns * (Slot + Gap), Margin_ + i / Columns * (Slot + Gap), Slot, Slot));

        var top = Margin_ + (s_items.Length + Columns - 1) / Columns * (Slot + Gap) + 4;
        var chosen = s_items[_current].PowerUp;
        _sheet.Text(chosen is null ? "Shortcuts, options, and switching power-ups on and off" : chosen.IsOn ? chosen.Description : $"{chosen.Description}. Switched off", Margin_ + 2, top + 10, _sheet.Font, 220, width - 2 * Margin_);
        _sheet.Fill(SKRect.Create(Margin_, top + 21, width - 2 * Margin_, 1), _sheet.Ink.WithAlpha(40));

        _sheet.Text("While you draw a link", Margin_ + 2, top + 41, _sheet.Font, 150);
        var tools = new List<(string, string)>();
        if (PowerUpInfo.Minimap.IsOn) tools.Add((MinimapShortcuts.Aim.ToString(), "Radar"));
        if (PowerUpInfo.LinkPortal.IsOn && KeyShortcut.Get("LinkPortal.Hold") is { } hold) tools.Add((hold.ToString(), "Portal"));
        if (PowerUpInfo.Summon.IsOn && KeyShortcut.Get("Summon.Open") is { } summon) tools.Add((summon.ToString(), "Summon"));
        var x = Margin_ + 2f;
        foreach (var (keys, name) in tools)
        {
            var keysWidth = _sheet.Measure(keys, _sheet.Font) + 12;
            _sheet.Outline(SKRect.Create(x, top + 49, keysWidth, 18), _sheet.Ink.WithAlpha(110), 4);
            _sheet.Text(keys, x + 6, top + 62, _sheet.Font);
            _sheet.Text(name, x + keysWidth + 6, top + 62, _sheet.Bold);
            x += keysWidth + _sheet.Measure(name, _sheet.Bold) + 26;
        }
        _sheet.Outline(SKRect.Create(0.5f, 0.5f, width - 1, height - 1), _sheet.Ink.WithAlpha(130), 0);
        canvas.RestoreToCount(saved);
    }

    void DrawSlot(int index, SKRect area)
    {
        var item = s_items[index];
        var isOff = item.PowerUp is { IsOn: false };
        var isOpen = item.PowerUp?.IsOpen?.Invoke() == true;
        _sheet.AddTarget(area, index + 1);
        _sheet.Fill(area, _sheet.Ink.WithAlpha((byte)(index == _current ? 40 : 14)), 6);
        if (index == _current) _sheet.Outline(area, _sheet.Ink, 6);
        var color = isOff ? _sheet.Ink.WithAlpha(60) : isOpen ? EditorTheme.Match : _sheet.Ink;
        _sheet.Pixels(item.PowerUp is { } powerUp ? PixelIcons.Of(powerUp) : PixelIcons.Settings, area.MidX - 4 * PixelSize, area.Top + 22, PixelSize, color);
        _sheet.Text(KeyShortcut.TextOf(item.Key), area.Left + 7, area.Top + 15, _sheet.Font, 130);
        if (isOpen) _sheet.Fill(SKRect.Create(area.Right - 13, area.Top + 7, 6, 6), EditorTheme.Match, 3);
        _sheet.TextCentered(item.PowerUp?.Name ?? "Settings", area.MidX, area.Bottom - 12, _sheet.Font, (byte)(isOff ? 110 : 255));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _sheet.Dispose();
        base.Dispose(disposing);
    }
}
