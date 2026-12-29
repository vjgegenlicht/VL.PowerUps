using System.Diagnostics;
using SkiaSharp;
using Stride.Core.Mathematics;
using VL.HDE;
using VL.Model;
using VL.PowerUps.Core;
using VL.Skia;
using WeifenLuo.WinFormsUI.Docking;

namespace VL.PowerUps.TabDeck;

public sealed class TabDeckWindow : PowerUpWindow
{
    const float Gap = 6, HeaderHeight = 31, FooterHeight = 40, Border = 8;

    /// <summary>How large the tiles are. Without a picture only the name is left.</summary>
    readonly record struct Density(float TileWidth, float PictureHeight)
    {
        public float TileHeight => PictureHeight > 0 ? PictureHeight + 18 : 28;
    }

    // From large to small. The first one that lets all tabs fit into the window is used.
    static readonly Density[] s_densities =
        [.. Enumerable.Range(0, 6).Select(i => 300 - 24 * i).Concat(Enumerable.Range(0, 16).Select(i => 156 - 6 * i)).Select(width => new Density(width, MathF.Round(width * 0.56f))), new(120, 0), new(96, 0), new(72, 0)];

    // The most tiles a document has next to each other. In a wide window, narrow blocks side by side can take less space than long rows.
    static readonly int[] s_blocks = [int.MaxValue, 6, 5, 4, 3, 2, 1];

    /// <summary>Only names, below the name of the document. Each is as wide as the longest one of its document.</summary>
    static readonly Density s_list = new(0, 0);
    const float ListRow = 25, ListGap = 3, MaxNameWidth = 260;
    // The longest a name may be. The first one that lets all tabs fit into the window is used.
    static readonly float[] s_nameWidths = [260, 190, 140, 105, 80];

    /// <param name="Width">Of the whole block, the name of the document can be wider than its tabs.</param>
    readonly record struct Place(IGrouping<string, Tab> Group, float Left, float Width, int Columns, float TileWidth, float Top, float Header, float Height);

    static readonly SKTypeface s_bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
    static readonly SKPath s_cross = SKPath.ParseSvgPathData("M7 7 L17 17 M17 7 L7 17");
    static readonly SKPath s_pin = SKPath.ParseSvgPathData("M9 3 L15 3 M10 3 L10 10 L7 14 L17 14 L14 10 L14 3 M12 14 L12 21");
    static readonly SKPath s_reopen = SKPath.ParseSvgPathData("M4 5 L4 10 L9 10 M4.5 10 C6.5 5.5 12 3.5 16 6 C20.5 8.8 20.8 15 17 18 C13.5 20.7 8.5 20 6 16.5");

    static readonly SKPath s_sleep = SKPath.ParseSvgPathData("M3 10 L12 10 L3 21 L12 21 M14.5 3 L21 3 L14.5 10.5 L21 10.5");

    enum Action { None, Header, Show, Close, Keep, CloseDocument, CloseIdle, ChooseLimit, Reopen }
    readonly record struct Target(Action Action, Tab? Tab = null, string? Document = null);

    readonly TabUsage _usage;
    readonly List<Tab> _tabs = new(); // in the order of the real ones
    readonly List<(SKRect Area, Target Target)> _targets = new(); // what can be clicked, filled while drawing
    readonly Stack<List<(string Document, string Canvas)>> _closed = new();
    readonly ToolTip _tooltip = new();
    Target _hovered, _pressed;
    System.Drawing.Point _mouse, _pressedAt;
    bool _dragging;
    string? _hint;
    float _scroll;
    static int Limit => (int)Options.IdleAfter.Number;
    long _nextLook, _nextPicture, _nextFade;
    /// <summary>Those that would be closed as idle. Only they look asleep, so that it is clear which ones the button means.</summary>
    HashSet<Tab> _asleep = [];

    /// <summary>The buttons are only there if one of them has something to do. When a tab counts as idle is always there, unless the window is very low.</summary>
    float FooterSpace => _asleep.Count > 0 || _closed.Count > 0 ? FooterHeight : _tabs.Count > 0 && Surface.ClientSize.Height * 96f / DeviceDpi >= 160 ? 24 : 0;
    DockContent? _active;

    public TabDeckWindow(WindowContext context, Int2 size, TabUsage usage) : base(context, "Tab Deck", size)
    {
        _usage = usage;
        Surface.MouseDown += (_, e) =>
        {
            _pressed = e.Button == MouseButtons.Left ? TargetAt(e.Location) : default;
            _pressedAt = e.Location;
        };
        Surface.MouseMove += (_, e) =>
        {
            _mouse = e.Location;
            var distance = Math.Abs(e.X - _pressedAt.X) + Math.Abs(e.Y - _pressedAt.Y);
            if (_pressed.Action == Action.Show && distance > LogicalToDeviceUnits(6)) _dragging = true;
            if (_dragging) Repaint();
            else Hover(TargetAt(e.Location));
        };
        Surface.MouseLeave += (_, _) => Hover(default);
        Surface.MouseUp += OnMouseUp;
        Surface.MouseWheel += (_, e) =>
        {
            _scroll -= e.Delta / 120f * 40;
            Repaint();
        };
        VL.Core.Viewer.Styles.Instance.OnStyleChanged += OnThemeChanged;
    }

    void OnMouseUp(object? sender, MouseEventArgs e)
    {
        var target = TargetAt(e.Location);
        var (pressed, wasDragging) = (_pressed, _dragging);
        (_pressed, _dragging) = (default, false);
        if (wasDragging && pressed.Tab != null) Drop(pressed.Tab, e.Location);
        else if (e.Button == MouseButtons.Left && target == pressed) Run(target, e.Location);
        else if (e.Button == MouseButtons.Middle && target.Tab != null) Close([target.Tab]);
        else if (e.Button == MouseButtons.Right) ShowMenu(target.Tab, e.Location);
        Repaint();
    }

    public override void Tick()
    {
        var now = Stopwatch.GetTimestamp();
        if (_dragging) ScrollWhileDragging(now);
        if (now < _nextLook || !EditorTabs.IsSupported || DockPanel == null) return;
        _nextLook = now + Stopwatch.Frequency / 5;

        var changed = false;
        var windows = EditorTabs.In(DockPanel);
        if (!windows.SequenceEqual(_tabs.Select(t => t.Window)))
        {
            var known = _tabs.ToDictionary(t => t.Window);
            _tabs.Clear();
            foreach (var window in windows) _tabs.Add(known.Remove(window, out var tab) ? tab : new Tab(window));
            foreach (var tab in known.Values) tab.Dispose();
            changed = true;
        }
        foreach (var tab in _tabs) changed |= tab.Update();
        var active = ActivePatch.Current?.Control.FindForm() as DockContent;
        if (active != _active) (_active, _reveal, changed) = (active, true, true);
        if (now >= _nextFade)
        {
            _nextFade = now + 10 * Stopwatch.Frequency; // some may have fallen asleep
            changed = true;
        }
        changed |= DrawPicture(now);
        if (changed) Repaint();
    }

    /// <summary>Near the upper or lower edge the tiles move along, so that a tab can be dropped anywhere.</summary>
    void ScrollWhileDragging(long now)
    {
        var elapsed = Math.Min(0.1f, (float)Stopwatch.GetElapsedTime(_lastDragTick, now).TotalSeconds);
        _lastDragTick = now;
        var dpi = DeviceDpi / 96f;
        var (y, bottom) = (_mouse.Y / dpi, Surface.ClientSize.Height / dpi - FooterSpace);
        var speed = y < 28 ? y - 28 : y > bottom - 28 ? y - bottom + 28 : 0;
        var scroll = Math.Clamp(_scroll + Math.Clamp(speed, -40, 40) * 16 * elapsed, 0, _maxScroll);
        if (scroll == _scroll) return;
        _scroll = scroll;
        Repaint();
    }

    /// <summary>Makes one picture at a time, and spends at most a twentieth of the time on them. A patch that is being edited has to wait a bit.</summary>
    bool DrawPicture(long now)
    {
        if (!Options.Previews.IsOn || now < _nextPicture || _density.PictureHeight == 0 || MouseButtons != MouseButtons.None) return false;
        var dpi = DeviceDpi / 96f;
        var size = new SKSizeI((int)(_density.TileWidth * dpi), (int)(_density.PictureHeight * dpi));
        var next = _tabs.Where(t => t.IsOutdated(size) && (t.Picture == null || Stopwatch.GetElapsedTime(t.Drawn) > TimeSpan.FromSeconds(2))).MinBy(t => t.Drawn);
        if (next == null) return false;
        next.Draw(size, dpi);
        var end = Stopwatch.GetTimestamp();
        _nextPicture = end + 19 * (end - now);
        _nextLook = 0;
        return true;
    }

    public override void OnOptionsChanged()
    {
        if (!Options.Previews.IsOn) foreach (var tab in _tabs) tab.DropPicture();
        (_nextPicture, _reveal) = (0, true);
        base.OnOptionsChanged();
    }

    Density _density = s_densities[0];
    float _maxScroll;
    bool _reveal; // the active tab should be visible
    long _lastDragTick;

    bool IsIdle(Tab tab) => _usage.IdleTimeOf(tab.Window) >= TimeSpan.FromMinutes(Limit);

    /// <summary>
    /// Those among the given tabs that can be closed without asking. With the last tab of a document vvvv closes the document too, and
    /// what it runs stops, unless others need it. So one tab stays. Kept ones stay as well.
    /// </summary>
    List<Tab> Closable(IEnumerable<Tab> candidates)
    {
        var result = candidates.Where(t => !_usage.Of(t.Window).IsKept && t.DocumentPath.Length > 0).ToHashSet();
        foreach (var group in _tabs.GroupBy(t => t.DocumentPath))
        {
            if (group.Any(t => !result.Contains(t)) || EditorTabs.IsReferenced(group.Key)) continue;
            result.Remove(group.MinBy(t => _usage.IdleTimeOf(t.Window))!);
        }
        return result.ToList();
    }

    void Close(IEnumerable<Tab> tabs)
    {
        var closed = new List<(string, string)>();
        foreach (var tab in tabs.ToList())
        {
            var place = tab.Canvas is { } canvas ? (tab.DocumentPath, canvas.SerializedId) : default;
            tab.Window.Close(); // vvvv asks if that would lose changes
            if ((tab.Window.IsDisposed || !_isOpen(tab.Window)) && place.DocumentPath != null) closed.Add(place);
        }
        if (closed.Count > 0) _closed.Push(closed);
        _nextLook = 0;

        bool _isOpen(DockContent window) => DockPanel != null && EditorTabs.In(DockPanel).Contains(window);
    }

    void Reopen()
    {
        if (!_closed.TryPop(out var tabs) || VLSession.Instance is not { } session) return;
        var front = _active;
        foreach (var (path, id) in tabs)
        {
            if (!session.CurrentSolution.DocumentMap.TryGetValue(path, out var document))
            {
                session.OpenAndShowDocuments?.Invoke([path]);
                continue;
            }
            if (document.GetSelfAndDescendents().OfType<Canvas>().FirstOrDefault(c => c.SerializedId == id) is { } canvas) ActivePatch.Open(canvas);
        }
        if (tabs.Count > 1 && front is { IsDisposed: false }) front.Activate(); // several came back: stay where you were
        _nextLook = 0;
    }

    /// <summary>Puts the real tabs into the order of the tiles.</summary>
    void Sort()
    {
        var order = Groups().SelectMany(g => g).Select(t => t.Window).ToList();
        foreach (var pane in order.Select(w => w.Pane).Distinct().ToList()) EditorTabs.Arrange(pane, order.Where(w => w.Pane == pane).ToList());
        _nextLook = 0;
    }

    IEnumerable<IGrouping<string, Tab>> Groups() => _tabs.GroupBy(t => t.DocumentPath);

    /// <summary>Moves the real tab next to the one it was dropped on.</summary>
    void Drop(Tab tab, System.Drawing.Point location)
    {
        var (area, target) = _targets.LastOrDefault(t => t.Target.Action == Action.Show && t.Area.Contains(location.X, location.Y));
        if (target.Tab is not { } neighbor || neighbor == tab || neighbor.Window.Pane != tab.Window.Pane) return;
        var pane = tab.Window.Pane;
        var order = _tabs.Select(t => t.Window).Where(w => w.Pane == pane && w != tab.Window).ToList();
        order.Insert(order.IndexOf(neighbor.Window) + (location.X > area.MidX ? 1 : 0), tab.Window);
        EditorTabs.Arrange(pane, order);
        _nextLook = 0;
    }

    void Run(Target target, System.Drawing.Point location)
    {
        switch (target.Action)
        {
            case Action.Show:
                BackToPatch(); // first, because it goes back to the tab before
                target.Tab!.Window.Activate();
                break;
            case Action.Close: Close([target.Tab!]); break;
            case Action.Keep: Keep(target.Tab!); break;
            case Action.CloseDocument: Close(_tabs.Where(t => t.DocumentPath == target.Document)); break;
            case Action.CloseIdle: Close(Closable(_tabs.Where(IsIdle))); break;
            case Action.ChooseLimit: ChooseLimit(location); break;
            case Action.Reopen: Reopen(); break;
        }
    }

    void Keep(Tab tab)
    {
        var record = _usage.Of(tab.Window);
        record.IsKept = !record.IsKept;
        Repaint();
    }

    static string TextOf(int minutes) => minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h";

    void ChooseLimit(System.Drawing.Point location) => Show(menu =>
    {
        foreach (var item in Limits()) menu.Items.Add(item);
    }, location);

    IEnumerable<ToolStripMenuItem> Limits() => Options.IdleAfter.Choices.Select(c =>
        new ToolStripMenuItem("Idle after " + c.Text, null, (_, _) => Options.IdleAfter.Set(c.Value)) { Checked = c.Value == Options.IdleAfter.Value });

    void ShowMenu(Tab? tab, System.Drawing.Point location) => Show(menu =>
    {
        if (tab != null)
        {
            menu.Items.Add(new ToolStripMenuItem("Keep open", null, (_, _) => Keep(tab)) { Checked = _usage.Of(tab.Window).IsKept });
            menu.Items.Add("Close", null, (_, _) => Close([tab]));
            menu.Items.Add("Close others", null, (_, _) => Close(Closable(_tabs.Where(t => t != tab))));
            menu.Items.Add($"Close others of {tab.DocumentName}".Replace("&", "&&"), null, (_, _) => Close(Closable(_tabs.Where(t => t != tab && t.DocumentPath == tab.DocumentPath))));
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add("Sort the real tabs like here", null, (_, _) => Sort());
        menu.Items.Add(new ToolStripMenuItem("Show pictures", null, (_, _) => Options.Previews.Set(!Options.Previews.IsOn)) { Checked = Options.Previews.IsOn });
        menu.Items.Add(new ToolStripMenuItem("Idle tabs", null, [.. Limits()]));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(this, PowerUpInfo.TabDeck));
    }, location);

    void Show(System.Action<ContextMenuStrip> fill, System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        fill(menu);
        menu.Closed += (_, _) => menu.BeginInvoke(menu.Dispose); // after the click was handled
        menu.Show(Surface, location);
    }

    Target TargetAt(System.Drawing.Point point)
    {
        // Buttons were added after what they lie on
        for (var i = _targets.Count - 1; i >= 0; i--)
            if (_targets[i].Area.Contains(point.X, point.Y)) return _targets[i].Target;
        return default;
    }

    protected override IEnumerable<ClickPlace> ClickPlaces => _targets.Select(t => new ClickPlace(t.Area, t.Target));
    protected override void PointAt(object? target) => Hover(target is Target place ? place : default);
    protected override object? StartPlace => _tabs.Find(t => t.Window == _active) is { } tab ? new Target(Action.Show, tab) : null;
    protected override bool SkipsInner => true;
    protected override string OwnKeys => "X: close the tab, or all of a document\nC: keep it open\nR: bring back what was closed last\nCtrl with left or right: move the tab";
    protected override void Press(object target, System.Drawing.Point at)
    {
        if (target is Target { Action: Action.CloseIdle or Action.Reopen or Action.Keep }) Stay(() => Run((Target)target, at));
        else Run((Target)target, at);
        Repaint();
    }
    protected override void OpenMenu(object? target, System.Drawing.Point at) => ShowMenu(target is Target place ? place.Tab : null, at);
    protected override string? Hint => _hint;
    protected override void ScrollBy(SKPoint at, float by)
    {
        _scroll += by * 96f / DeviceDpi;
        Repaint();
    }

    protected override bool PressKey(Keys keys, bool isByKeys)
    {
        if (!isByKeys) return false;
        switch (keys)
        {
            case Keys.X or Keys.Delete:
                if (_hovered.Tab is { } tab) Stay(() => Close([tab]));
                else if (_hovered.Document is { } document) Stay(() => Run(new Target(Action.CloseDocument, Document: document), default));
                return true;
            case Keys.C:
                if (_hovered.Tab is { } kept) Keep(kept);
                return true;
            case Keys.R: Stay(Reopen); return true;
            case Keys.Left | Keys.Control or Keys.A | Keys.Control: Shift(-1); return true;
            case Keys.Right | Keys.Control or Keys.D | Keys.Control: Shift(1); return true;
        }
        return false;
    }

    /// <summary>Moves the real tab past the one next to it.</summary>
    void Shift(int by)
    {
        if (_hovered.Tab is not { } tab) return;
        var group = _tabs.Where(t => t.DocumentPath == tab.DocumentPath && t.Window.Pane == tab.Window.Pane).ToList();
        var next = group.IndexOf(tab) + by;
        if (next < 0 || next >= group.Count) return;
        var pane = tab.Window.Pane;
        var order = _tabs.Select(t => t.Window).Where(w => w.Pane == pane && w != tab.Window).ToList();
        order.Insert(order.IndexOf(group[next].Window) + (by > 0 ? 1 : 0), tab.Window);
        Stay(() => EditorTabs.Arrange(pane, order));
        _nextLook = 0;
    }

    void Hover(Target target)
    {
        if (target == _hovered) return;
        _hovered = target;
        Surface.Cursor = target.Action is Action.None or Action.Header ? Cursors.Default : Cursors.Hand;
        var hint = target.Action switch
        {
            Action.Show => HintOf(target.Tab!),
            Action.Close => "Close (middle click)",
            Action.Keep => "Keep open: stays when others get closed",
            Action.CloseDocument => "Close all tabs of this document",
            Action.CloseIdle => $"Close the tabs you didn't look at for {TextOf(Limit)} of work.\nOne tab of each main document stays, so that nothing stops running.",
            Action.ChooseLimit => "When a tab counts as idle",
            Action.Reopen => "Bring back the tabs that were closed last",
            _ => null,
        };
        if (hint != _hint) _tooltip.SetToolTip(Surface, _hint = hint);
        Repaint();

        string HintOf(Tab tab) => $"{tab.Title}\n{tab.DocumentPath}\n" + (IdleTextOf(tab) is { Length: > 0 } idle ? $"Not used for {idle}" : "In use") + StateOf(tab) + "\nDrag to move the tab";
    }

    string StateOf(Tab tab) => !IsIdle(tab) ? ""
        : _asleep.Contains(tab) ? "\nAsleep: gets closed with the idle ones"
        : _usage.Of(tab.Window).IsKept ? "\nStays open, because it is pinned"
        : "\nStays open, because its document would close with it";

    string IdleTextOf(Tab tab) => _usage.IdleTimeOf(tab.Window) is var idle && idle.TotalMinutes < 1 ? "" : idle.TotalHours < 1 ? $"{(int)idle.TotalMinutes} min" : $"{idle.TotalHours:0.#} h";

    protected override void Render(CallerInfo caller)
    {
        var canvas = caller.Canvas;
        var dpi = DeviceDpi / 96f;
        var (width, height) = (Surface.ClientSize.Width / dpi, Surface.ClientSize.Height / dpi);
        var text = EditorTheme.Text;
        var back = EditorTheme.Background;
        canvas.Clear(back);
        canvas.Save();
        canvas.Scale(dpi);
        _targets.Clear();
        using var paint = new SKPaint { IsAntialias = true };
        using var bold = new SKFont(s_bold, 11.5f);
        using var heading = new SKFont(s_bold, 13.5f);
        using var font = new SKFont(SKTypeface.Default, 10.5f);
        using var small = new SKFont(SKTypeface.Default, 9.5f);

        if (_tabs.Count == 0)
        {
            Text(EditorTabs.IsSupported ? "No patches are open" : "This vvvv version keeps its tabs somewhere else", 12, 24, font, 150, width - 24);
            canvas.Restore();
            return;
        }

        _asleep = [.. Closable(_tabs.Where(IsIdle))];
        var space = height - FooterSpace;
        var groups = Groups().ToList();
        List<Place> places = [];
        var contentHeight = 0f;
        var isList = !Options.Previews.IsOn;
        if (isList)
        {
            _density = s_list;
            (places, contentHeight) = ArrangeList();
            goto fits;
        }
        foreach (var density in s_densities)
        {
            if (density.TileWidth > width - 2 * Border && density != s_densities[^1]) continue;
            _density = density;
            foreach (var block in s_blocks)
            {
                (places, contentHeight) = Arrange(groups, density, block, width);
                if (contentHeight <= space) goto fits;
            }
        }
        (places, contentHeight) = s_blocks.Select(b => Arrange(groups, _density, b, width)).MinBy(a => a.Height); // has to scroll
        fits:
        var (tileHeight, rowGap) = isList ? (ListRow, ListGap) : (_density.TileHeight, Gap);
        var hasPictures = _density.PictureHeight > 0;
        _maxScroll = Math.Max(0, contentHeight - space);
        if (_reveal && !_dragging) Reveal();
        _reveal = false;
        _scroll = Math.Clamp(_scroll, 0, _maxScroll);

        canvas.Save();
        canvas.ClipRect(SKRect.Create(0, 0, width, space));
        Scrolled.Add(SKRect.Create(0, 0, width * dpi, space * dpi));
        foreach (var place in places)
        {
            DrawHeader(place);
            var i = 0;
            foreach (var tab in place.Group) DrawTile(tab, TileOf(place, i++), place.Group.Count() == 1);
        }
        if (_dragging && _pressed.Tab is { } dragged) DrawDrag(dragged);
        canvas.Restore();
        if (_maxScroll > 0)
        {
            var length = space * space / contentHeight;
            paint.IsStroke = false;
            paint.Color = text.WithAlpha(90);
            canvas.DrawRoundRect(SKRect.Create(width - 5, _scroll / _maxScroll * (space - length), 3, length), 1.5f, 1.5f, paint);
        }
        DrawFooter();
        canvas.Restore();

        SKRect TileOf(Place place, int index) => SKRect.Create(
            place.Left + index % place.Columns * (place.TileWidth + Gap), place.Top - _scroll + place.Header + index / place.Columns * (tileHeight + rowGap), place.TileWidth,
            HasOnlyPicture(place.Group, _density) ? _density.PictureHeight : tileHeight);

        // The names as long as possible, and then the documents next to each other as far as possible
        (List<Place> Places, float Height) ArrangeList()
        {
            var sizes = groups.Select(g => (Group: g, Count: g.Count(), Header: g.Count() == 1 ? 0 : Measure(g.First().DocumentName, heading) + 42,
                Name: g.Max(t => Math.Max(Measure(g.Count() == 1 ? t.NameAlone : t.Title, bold) + (t.IsUnsaved ? 10 : 0), 24) + (_usage.Of(t.Window).IsKept || _asleep.Contains(t) ? 32 : 12)))).ToList();
            var most = sizes.Max(s => s.Count);
            (List<Place> Places, float Height) best = ([], float.MaxValue);
            // In a narrow window it is a plain list
            if (width < 280) return Try(float.MaxValue, 1, true);
            foreach (var longest in s_nameWidths)
                for (var rows = 1; rows <= most; rows++)
                {
                    var result = Try(longest, rows, false);
                    if (result.Height <= space) return result;
                    if (result.Height < best.Height - 1) best = result;
                }
            return best;

            (List<Place> Places, float Height) Try(float longest, int rows, bool isPlain)
            {
                var result = new List<Place>();
                var available = width - 2 * Border;
                float left = 0, top = 0, rowHeight = 0;
                foreach (var (group, count, header, name) in sizes)
                {
                    var tile = isPlain ? Math.Min(available, MaxNameWidth) : Math.Min(Math.Min(name, longest), available);
                    var columns = isPlain ? 1 : Math.Clamp((int)((available + Gap) / (tile + Gap)), 1, (count + rows - 1) / rows);
                    var block = Math.Min(available, Math.Max(columns * (tile + Gap) - Gap, Math.Min(header, longest)));
                    if (left > 0 && left + block > available)
                    {
                        top += rowHeight;
                        left = rowHeight = 0;
                    }
                    var head = count == 1 ? 0 : HeaderHeight;
                    var blockHeight = head + (count + columns - 1) / columns * (ListRow + ListGap) + 4;
                    result.Add(new Place(group, Border + left, block, columns, tile, top + 4, head, blockHeight));
                    left += block + 3 * Gap;
                    rowHeight = Math.Max(rowHeight, blockHeight + 4);
                }
                return (result, top + rowHeight + 2);
            }
        }

        void Reveal()
        {
            foreach (var place in places)
            {
                var index = place.Group.TakeWhile(t => t.Window != _active).Count();
                if (index == place.Group.Count()) continue;
                var tile = TileOf(place, index);
                if (tile.Top < place.Header) _scroll += tile.Top - place.Header;
                else if (tile.Bottom > space - Gap) _scroll += tile.Bottom - space + Gap;
                return;
            }
        }

        void DrawHeader(Place place)
        {
            var group = place.Group;
            var only = group.Count() == 1 ? group.First() : null;
            if (only != null && !hasPictures) return; // not really a group, its name is on the tile
            var (left, right, top) = (place.Left, place.Left + place.Width, place.Top - _scroll);
            var isUnsaved = group.Any(t => t.IsUnsaved);
            var isPointed = _hovered.Document == group.Key || _hovered.Tab?.DocumentPath == group.Key;
            if (isPointed)
            {
                paint.IsStroke = false;
                paint.Color = text.WithAlpha(16);
                canvas.DrawRoundRect(new SKRect(left - 5, top + 1, right + 5, top + place.Height), 5, 5, paint);
            }
            var hasClose = _hovered.Document == group.Key;
            var nameWidth = Text(group.First().DocumentName, left + 1, top + 19, place.Width < 150 ? bold : heading, 255, right - left - (hasClose ? 22 : 0) - (isUnsaved ? 14 : 0));
            if (isUnsaved)
            {
                paint.Color = EditorTheme.Match;
                canvas.DrawCircle(left + nameWidth + 9, top + 14.5f, 3, paint);
            }
            paint.IsStroke = false;
            paint.Color = text.WithAlpha(60);
            canvas.DrawRect(left, top + HeaderHeight - 6, right - left, 1, paint);
            AddTarget(new SKRect(left, top, right, top + HeaderHeight), only != null ? new Target(Action.Show, only) : new Target(Action.Header, Document: group.Key), space);
            if (hasClose) IconButton(SKRect.Create(right - 18, top + 5, 18, 18), new Target(Action.CloseDocument, Document: group.Key), s_cross, false, space);
        }

        void DrawTile(Tab tab, SKRect tile, bool isAlone)
        {
            if (tile.Bottom < 0 || tile.Top > space) return;
            var target = new Target(Action.Show, tab);
            AddTarget(tile, target, space);
            var isActive = tab.Window == _active;
            var isHovered = _hovered.Tab == tab;
            var isKept = _usage.Of(tab.Window).IsKept;
            var picture = SKRect.Create(tile.Left, tile.Top, tile.Width, _density.PictureHeight);

            var isAsleep = _asleep.Contains(tab);
            var isMeant = isAsleep && _hovered.Action == Action.CloseIdle;
            var strength = isAsleep && !isHovered ? 0.4f : 1;
            canvas.Save();
            using (var frame = new SKPath())
            {
                frame.AddRoundRect(tile, 4, 4);
                canvas.ClipPath(frame, antialias: true);
            }
            paint.IsStroke = false;
            paint.Color = text.WithAlpha((byte)(isHovered ? 30 : 14));
            canvas.DrawRect(tile, paint);
            if (hasPictures)
            {
                paint.Color = back;
                canvas.DrawRect(picture, paint);
            }
            if (hasPictures && tab.Picture is { } image)
            {
                paint.Color = SKColors.White.WithAlpha((byte)(255 * strength));
                // Until there is a new one in the right size, the old one is scaled
                var fit = Math.Min(_density.TileWidth * dpi / image.Width, _density.PictureHeight * dpi / image.Height);
                var isExact = Math.Abs(fit - 1) < 0.05f || image.Width == (int)(_density.TileWidth * dpi) && fit >= 1;
                var w = image.Width / dpi * (isExact ? 1 : fit);
                var h = image.Height / dpi * (isExact ? 1 : fit);
                paint.FilterQuality = isExact ? SKFilterQuality.None : SKFilterQuality.Medium;
                canvas.DrawImage(image, SKRect.Create(picture.MidX - w / 2, picture.MidY - h / 2, w, h), paint);
            }
            canvas.Restore();

            var hasName = !isAlone || !hasPictures || !tab.IsMain; // else the headline says it
            var idle = !isList && tile.Width >= 90 && (isHovered || isAsleep) ? IdleTextOf(tab) : ""; // the tooltip has it too
            var idleWidth = idle.Length > 0 ? Measure(idle, small) + 4 : 0;
            var buttons = hasPictures ? 0 : isList ? isKept || isAsleep ? 20 : 0 : isHovered && !_dragging ? 40 : isKept || isAsleep ? 20 : 0; // without a picture they are next to the name
            var hasBoth = !isList || tile.Width >= 70; // in a list they lie on the end of the name, so that it doesn't jump
            if (buttons > 0) idleWidth = 0;
            var dot = isAlone && !hasPictures && tab.IsUnsaved ? 10 : 0;
            var baseline = tile.Bottom - (hasPictures ? 5.5f : isList ? 8.5f : 10);
            var titleWidth = !hasName ? 0 : Text(isAlone && !hasPictures ? tab.NameAlone : tab.Title, tile.Left + 6, baseline, isActive || isAlone && !hasPictures ? bold : font, (byte)(255 * Math.Max(0.55f, strength)), tile.Width - 11 - idleWidth - buttons - dot);
            if (dot > 0)
            {
                paint.Color = EditorTheme.Match;
                canvas.DrawCircle(tile.Left + 6 + titleWidth + 7, baseline - 4, 3, paint);
            }
            if (idleWidth > 0 && !hasName)
            {
                paint.IsStroke = false;
                paint.Color = back.WithAlpha(225);
                canvas.DrawRoundRect(SKRect.Create(tile.Right - 5 - idleWidth, tile.Bottom - 17, idleWidth + 3, 14), 3, 3, paint);
            }
            if (idleWidth > 0) Text(idle, tile.Right - 5 - idleWidth + 4, baseline, small, 120, idleWidth);

            paint.IsStroke = true;
            paint.StrokeWidth = isActive || isMeant ? 2 : 1;
            paint.Color = isActive ? EditorTheme.Match : text.WithAlpha((byte)(isMeant ? 255 : isHovered ? 200 : 60 * strength));
            canvas.DrawRoundRect(tile, 4, 4, paint);

            var buttonTop = tile.Top + (hasPictures ? 3 : isList ? 3.5f : 5);
            // On the picture at the left, away from the buttons. Without one they take its place while the mouse is there.
            if (isAsleep && (hasPictures || !isHovered || _dragging))
            {
                var badge = SKRect.Create(hasPictures ? tile.Left + 3 : tile.Right - 21, buttonTop, 18, 18);
                if (hasPictures)
                {
                    paint.IsStroke = false;
                    paint.Color = back.WithAlpha(225);
                    canvas.DrawRoundRect(badge, 4, 4, paint);
                }
                Icon(badge, s_sleep, text);
            }
            if (isHovered && !_dragging) IconButton(SKRect.Create(tile.Right - 21, buttonTop, 18, 18), new Target(Action.Close, tab), s_cross, false, space);
            if (isHovered && !_dragging && hasBoth || isKept && !(isHovered && !hasBoth)) IconButton(SKRect.Create(tile.Right - (isHovered && !_dragging ? 41 : 21), buttonTop, 18, 18), new Target(Action.Keep, tab), s_pin, isKept, space);
        }

        void DrawDrag(Tab dragged)
        {
            var point = new SKPoint(_mouse.X, _mouse.Y);
            var (area, target) = _targets.LastOrDefault(t => t.Target.Action == Action.Show && t.Area.Contains(point));
            if (target.Tab != null && target.Tab != dragged && target.Tab.Window.Pane == dragged.Window.Pane)
            {
                var x = (point.X > area.MidX ? area.Right / dpi + Gap / 2 : area.Left / dpi - Gap / 2);
                paint.IsStroke = false;
                paint.Color = EditorTheme.Match;
                canvas.DrawRoundRect(SKRect.Create(x - 1.5f, area.Top / dpi, 3, area.Height / dpi), 1.5f, 1.5f, paint);
            }
            var label = SKRect.Create(point.X / dpi + 10, point.Y / dpi + 8, Measure(dragged.Title, font) + 12, 18);
            paint.IsStroke = false;
            paint.Color = text;
            canvas.DrawRoundRect(label, 4, 4, paint);
            paint.Color = back;
            canvas.DrawText(dragged.Title, label.Left + 6, label.Bottom - 5, font, paint);
        }

        void DrawFooter()
        {
            if (FooterSpace == 0) return;
            paint.IsStroke = false;
            paint.Color = text.WithAlpha(40);
            canvas.DrawRect(0, space, width, 1, paint);
            var idleText = $"Idle after {TextOf(Limit)}";
            if (FooterSpace < FooterHeight)
            {
                // Nothing to do, so only a quiet line
                var target = new Target(Action.ChooseLimit);
                var isHovered = _hovered == target;
                AddTarget(SKRect.Create(Border - 4, space + 1, Measure(idleText, font) + 12, 23), target, height);
                Text(idleText, Border + 2, space + 16, font, (byte)(isHovered ? 255 : 130), width - 2 * Border);
                return;
            }
            var top = space + 7;
            // A narrow window has no room for everything
            var limit = width < 330 ? TextOf(Limit) : idleText;
            var limitWidth = width < 190 ? 0 : Measure(limit, bold) + 18;
            var right = width - Border - 26;
            if (_closed.Count > 0) IconButton(SKRect.Create(right, top, 26, 26), new Target(Action.Reopen), s_reopen, false, height);
            if (_asleep.Count == 0) return;
            var available = (_closed.Count > 0 ? right - 5 : width - Border) - Border;
            TextButton(SKRect.Create(Border, top, available - (limitWidth > 0 ? limitWidth + 4 : 0), 26), new Target(Action.CloseIdle), width < 170 ? $"{_asleep.Count}" : $"Close {_asleep.Count} idle", s_sleep);
            if (limitWidth > 0) TextButton(SKRect.Create(Border + available - limitWidth, top, limitWidth, 26), new Target(Action.ChooseLimit), limit);
        }

        void IconButton(SKRect area, Target target, SKPath icon, bool isOn, float bottom)
        {
            var isHovered = ButtonBack(area, target, isOn, bottom);
            Icon(area, icon, isHovered || isOn ? back : text.WithAlpha((byte)(target == default ? 70 : 255)));
        }

        void Icon(SKRect area, SKPath icon, SKColor color)
        {
            canvas.Save();
            canvas.Translate(area.MidX, area.MidY);
            canvas.Scale(area.Width * 0.6f / 24);
            canvas.Translate(-12, -12);
            paint.IsStroke = true;
            paint.StrokeWidth = 2.2f;
            paint.StrokeJoin = SKStrokeJoin.Round;
            paint.Color = color;
            canvas.DrawPath(icon, paint);
            canvas.Restore();
        }

        void TextButton(SKRect area, Target target, string label, SKPath? icon = null)
        {
            var isHovered = ButtonBack(area, target, false, height);
            paint.IsStroke = false;
            var w = Measure(label, bold);
            paint.Color = isHovered ? back : text.WithAlpha((byte)(target == default ? 90 : 255));
            var shift = icon != null && w + 30 < area.Width ? 11 : 0;
            canvas.DrawText(label, area.MidX - w / 2 + shift, area.MidY + 4, bold, paint);
            if (shift > 0) Icon(SKRect.Create(area.MidX - w / 2 + shift - 24, area.MidY - 10, 20, 20), icon!, paint.Color);
        }

        bool ButtonBack(SKRect area, Target target, bool isOn, float bottom)
        {
            if (target != default) AddTarget(area, target, bottom);
            var isHovered = target != default && _hovered == target;
            paint.IsStroke = false;
            paint.Color = isHovered || isOn ? text : back.WithAlpha(225);
            canvas.DrawRoundRect(area, 4, 4, paint);
            paint.IsStroke = true;
            paint.StrokeWidth = 1;
            paint.Color = text.WithAlpha((byte)(isHovered ? 255 : target == default ? 40 : 100));
            canvas.DrawRoundRect(area, 4, 4, paint);
            return isHovered;
        }

        void AddTarget(SKRect area, Target target, float bottom)
        {
            area.Bottom = Math.Min(area.Bottom, bottom);
            if (area.Height > 0) _targets.Add((new SKRect(area.Left * dpi, area.Top * dpi, area.Right * dpi, area.Bottom * dpi), target));
        }

        float Measure(string value, SKFont f)
        {
            paint.Typeface = f.Typeface;
            paint.TextSize = f.Size;
            return paint.MeasureText(value);
        }

        float Text(string value, float x, float baseline, SKFont f, byte alpha, float available)
        {
            var w = Measure(value, f);
            if (w > available)
            {
                value = value[..(int)paint.BreakText(value, Math.Max(0, available - paint.MeasureText("\u2026")))] + "\u2026";
                w = paint.MeasureText(value);
            }
            paint.IsStroke = false;
            paint.Color = text.WithAlpha(alpha);
            canvas.DrawText(value, x, baseline, f, paint);
            return w;
        }
    }

    /// <summary>The headline of the document already says what it is.</summary>
    static bool HasOnlyPicture(IGrouping<string, Tab> group, Density density) => density.PictureHeight > 0 && group.Count() == 1 && group.First().IsMain;

    /// <summary>Finds a place for each document. Those with few tabs share a row.</summary>
    static (List<Place> Places, float Height) Arrange(List<IGrouping<string, Tab>> groups, Density density, int block, float width)
    {
        var columns = Math.Max(1, (int)((width - 2 * Border + Gap) / (density.TileWidth + Gap)));
        var tileWidth = (width - 2 * Border + Gap) / columns - Gap;
        // Without a picture a wide one would be a long empty bar
        if (density.PictureHeight == 0) tileWidth = Math.Min(tileWidth, MaxNameWidth);
        var places = new List<Place>();
        float rowTop = 0, rowHeight = 0;
        var used = 0;
        var rowStart = 0;
        foreach (var group in groups)
        {
            var count = group.Count();
            var groupColumns = Math.Min(Math.Min(columns, block), count);
            if (used + groupColumns > columns)
            {
                EndRow();
                used = 0;
            }
            var height = HasOnlyPicture(group, density) ? density.PictureHeight : density.TileHeight;
            places.Add(new Place(group, Border + used * (tileWidth + Gap), groupColumns * (tileWidth + Gap) - Gap, groupColumns, tileWidth, 0, 0, (count + groupColumns - 1) / groupColumns * (height + Gap)));
            used += groupColumns;
        }
        EndRow();
        return (places, rowTop + Border);

        // With pictures every document has a headline. Without them, a single tab is one already, but if any other in the row needs one, all start below it.
        void EndRow()
        {
            var header = density.PictureHeight > 0 || places.Skip(rowStart).Any(p => p.Group.Count() > 1) ? HeaderHeight : Gap;
            rowHeight = 0;
            for (; rowStart < places.Count; rowStart++)
            {
                var place = places[rowStart];
                places[rowStart] = place with { Top = rowTop, Header = header, Height = header + place.Height };
                rowHeight = Math.Max(rowHeight, header + place.Height);
            }
            rowTop += rowHeight;
        }
    }

    void OnThemeChanged(object? sender, EventArgs e)
    {
        foreach (var tab in _tabs) tab.Forget();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) Release(); // closed: hold on to nothing
    }

    void Release()
    {
        foreach (var tab in _tabs) tab.Dispose();
        _tabs.Clear();
        _active = null;
        _hovered = _pressed = default;
        _nextLook = _nextPicture = 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VL.Core.Viewer.Styles.Instance.OnStyleChanged -= OnThemeChanged;
            Release();
            _tooltip.Dispose();
        }
        base.Dispose(disposing);
    }
}
