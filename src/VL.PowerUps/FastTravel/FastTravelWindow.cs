using System.Diagnostics;
using SkiaSharp;
using Stride.Core.Mathematics;
using VL.HDE;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;
using VL.Skia;
using WeifenLuo.WinFormsUI.Docking;

namespace VL.PowerUps.FastTravel;

/// <summary>
/// Goes to any process node of the running application. There are several views to look around in, typing searches in each of them.
/// Views only draw what is visible, so the size of the project doesn't matter here.
/// </summary>
public sealed class FastTravelWindow : PowerUpWindow
{
    const float HeaderHeight = 38, TrailHeight = 24, Border = 8;
    const int MaxResults = 200;

    enum Action { None, Select, Go, Scope, Root, Back, KeepTabs, View, Toggle }
    readonly record struct Target(Action Action, Place? Place = null, int Index = -1);

    readonly Traveler _traveler;
    readonly AppMap _map = new();
    readonly List<(SKRect Area, Target Target)> _targets = new();
    readonly TravelView[] _views;
    TravelView _view;
    SKRect _viewArea;
    System.Drawing.Point _pressed; // where the left button went down
    bool _isDragging;
    readonly ToolTip _tooltip = new();
    Place? _here, _selected; // where the user is, and what is selected in here
    string _query = "";
    bool _onlyInside; // search only below the place where the user is
    List<Place> _results = new();
    int _result;
    Target _hovered;
    string? _hint;
    long _nextLook, _previewDue;
    ElementId? _canvas;
    SKImage? _preview;
    Compound? _previewSource;
    ElementId? _previewCanvas;
    SKSizeI _previewSize; // that was asked for, the picture may be lower
    bool _isPreviewWanted;

    internal FastTravelWindow(WindowContext context, Int2 size, Traveler traveler) : base(context, "Fast Travel", size)
    {
        _traveler = traveler;
        _views = [new CascadeView(this), new ColumnsView(this), new TreeView(this), new MapView(this)];
        _view = _views.FirstOrDefault(v => v.Name == Options.View.Value) ?? _views[0];
        Surface.KeyPress += (_, e) =>
        {
            if (char.IsControl(e.KeyChar)) return;
            e.Handled = true;
            if (e.KeyChar == ' ' && _query.Length == 0) return;
            SearchFor(_query + e.KeyChar);
        };
        Surface.MouseMove += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && _viewArea.Contains(_pressed.X * 96f / DeviceDpi, _pressed.Y * 96f / DeviceDpi)
                && (_isDragging || Math.Abs(e.X - _pressed.X) + Math.Abs(e.Y - _pressed.Y) > 5))
            {
                _isDragging = true;
                _view.Drag(new SKPoint((e.X - _pressed.X) * 96f / DeviceDpi, (e.Y - _pressed.Y) * 96f / DeviceDpi));
                _pressed = e.Location;
            }
            else Hover(TargetAt(e.Location));
        };
        Surface.MouseLeave += (_, _) => Hover(default);
        Surface.MouseDown += (_, e) =>
        {
            _isDragging = false;
            _pressed = e.Location;
            if (e.Button == MouseButtons.Left)
            {
                var target = TargetAt(e.Location);
                if (e.Clicks == 2 && target.Action == Action.Select) Go(target.Place);
                else Run(target);
            }
            else if (e.Button == MouseButtons.Right) ShowMenu(e.Location);
        };
        Surface.MouseWheel += OnWheel;
        VL.Core.Viewer.Styles.Instance.OnStyleChanged += OnThemeChanged;
    }

    /// <summary>Puts the cursor into the window and starts where the user is.</summary>
    public new void Begin()
    {
        SearchFor("");
        _nextLook = 0;
        _map.Update(TimeSpan.FromMilliseconds(15));
        FindHere(true);
        if (Options.PopUp.Value == "patch") CoverPatch();
        Activate();
        // Another window could lie on it. To be in front, being active isn't enough for a floating one.
        if (DockState == DockState.Float) Pane?.FloatWindow?.BringToFront();
        Surface.Focus();
    }

    /// <summary>Large in the middle of the patch, wherever the window was before.</summary>
    void CoverPatch()
    {
        if (ActivePatch.Current?.Control is not { } patch || DockPanel == null) return;
        var area = patch.RectangleToScreen(patch.ClientRectangle);
        area.Inflate(-area.Width / 10, -area.Height / 10);
        var least = LogicalToDeviceUnits(new Size(420, 320));
        if (area.Width < least.Width) area.Inflate((least.Width - area.Width) / 2, 0);
        if (area.Height < least.Height) area.Inflate(0, (least.Height - area.Height) / 2);
        if (DockState == DockState.Float && Pane?.FloatWindow is { } frame && Pane.Contents.Count == 1) frame.Bounds = area;
        else Show(DockPanel, area);
    }

    public void End() => BackToPatch();

    public override void Tick()
    {
        var now = Stopwatch.GetTimestamp();
        if (now >= _nextLook || !_map.IsComplete)
        {
            _nextLook = now + Stopwatch.Frequency / 5;
            // Quicker while the user waits for it, a frame of the editor has 33
            if (_map.Update(TimeSpan.FromMilliseconds(ContainsFocus ? 8 : 2)))
            {
                // Same places, new names and numbers
                if (_selected != null) _selected = FindNearest(_selected);
                if (_query.Length > 0) Search(false);
                FindHere(false);
                Repaint();
            }
            else if (ActivePatch.Current?.Canvas.Identity is { } canvas && canvas != _canvas) FindHere(!ContainsFocus);
        }
        if (_view.Animate()) Repaint();
        if (_isPreviewWanted && _view.HasPreview && now >= _previewDue && MouseButtons == MouseButtons.None) MakePreview();
    }

    /// <summary>Finds out where the user is.</summary>
    /// <param name="select">Select that place too.</param>
    void FindHere(bool select)
    {
        var canvas = ActivePatch.Current?.Canvas;
        _canvas = canvas?.Identity;
        var before = _here;
        _here = ActivePatch.InstancePath is { } path ? _map.Find(path) : null;
        // Opened as a definition: any place where it is used
        if (_here == null && canvas?.ParentDefinition is { } definition) _here = _map.FirstPlaceOf(definition.UniqueId);
        if (select || _selected == null) Select(_here ?? (_map.Roots.Count > 0 ? new Place(_map.Roots[0], null) : null));
        if (before == null ? _here != null : !before.IsSame(_here)) Repaint();
    }

    /// <summary>The same place on the current map, or what is left of the way there.</summary>
    Place? FindNearest(Place place)
    {
        for (var p = place; p != null; p = p.Parent)
            if (_map.Find(p.Path) is { } found) return found;
        return _map.Roots.Count > 0 ? new Place(_map.Roots[0], null) : null;
    }

    internal AppMap Map => _map;
    internal Place? Here => _here;
    internal Place? Selected => _selected;
    internal string Query => _query;
    internal List<Place> Results => _results;
    internal int ResultIndex => _result;
    internal bool IsHovered(Place place) => _hovered.Action == Action.Select && _hovered.Place!.IsSame(place);
    internal void Changed() => Repaint();

    /// <param name="reveal">Bring it into view. Not after a click: it is visible, and shouldn't jump away before the double-click.</param>
    internal void Select(Place? place, bool reveal = true)
    {
        _selected = place;
        _view.Reveal |= reveal;
        WantPreview();
        Repaint();
    }

    void WantPreview()
    {
        _isPreviewWanted = true;
        _previewDue = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 12; // not for each one that is only passed
    }

    void MakePreview()
    {
        _isPreviewWanted = false;
        var patch = Destination is { } place ? _map.Get(PatchOf(place).Node.Target) : null;
        var size = PictureSize;
        if (patch != null && _previewSource != null && size == _previewSize && patch.Canvas.Identity == _previewCanvas && !patch.Source.ChangedSince(_previewSource)) return;
        _previewSize = size;
        _preview?.Dispose();
        _preview = null;
        _previewSource = patch?.Source;
        _previewCanvas = patch?.Canvas.Identity;
        if (patch != null && size.Width > 0 && size.Height > 0) _preview = new MapImage(PatchShapes.Of(patch.Source, patch.Canvas), size, MapImage.PreviewView, DeviceDpi / 96f * MapImage.PreviewMarks, true).Image;
        Repaint();
    }

    /// <summary>What Enter goes to.</summary>
    internal Place? Destination => _query.Length == 0 ? _selected : _result < _results.Count ? _results[_result] : null;

    (float Width, float Height) Inner => (Surface.ClientSize.Width * 96f / DeviceDpi, Surface.ClientSize.Height * 96f / DeviceDpi);

    /// <summary>In a very low window the list needs the space more. The menu and the keys do the same.</summary>
    float FooterHeight => Inner.Height < 150 ? 0 : 40;

    /// <summary>Whether the preview stands next to the list. In a wide window there is more space than below.</summary>
    bool IsPreviewAside => Inner is var (width, height) && width >= 600 && width >= height * 1.6f;

    /// <summary>Where the selected patch is shown. Empty if there isn't enough space.</summary>
    SKRect PreviewArea
    {
        get
        {
            var (width, height) = Inner;
            if (!_view.HasPreview) return default;
            if (IsPreviewAside) return height < 150 ? default : new SKRect(width - Math.Clamp(width * 0.3f, 200, 420), HeaderHeight, width, height - FooterHeight);
            return height < 340 ? default : new SKRect(0, height - FooterHeight - 130, width, height - FooterHeight);
        }
    }

    /// <summary>The part of it for the picture. The rest is for the name.</summary>
    SKRect PictureArea => PreviewArea is not { IsEmpty: false } area ? default
        : IsPreviewAside ? new SKRect(area.Left + 8, area.Top + 48, area.Right - 8, area.Bottom - 6)
        : new SKRect(area.Right - Math.Min(area.Width * 0.6f, 300), area.Top, area.Right, area.Bottom);

    SKSizeI PictureSize => PictureArea is var area ? new((int)(area.Width * DeviceDpi / 96f), (int)(area.Height * DeviceDpi / 96f)) : default;

    void SearchFor(string text)
    {
        if (text == _query) return;
        _query = text;
        Search(true);
    }

    void Search(bool fromStart)
    {
        var before = fromStart ? null : Destination;
        _results = _query.Length == 0 ? new() : _map.Search(_query, _onlyInside ? _here : null, MaxResults);
        _thingsIn.Clear();
        foreach (var found in _results)
        {
            if (found.Node.Kind == ThingKind.Patch) continue;
            if (!_thingsIn.TryGetValue(found.Parent!, out var things)) _thingsIn[found.Parent!] = things = new();
            things.Add(found.Node);
        }
        _result = before != null ? Math.Max(0, _results.FindIndex(before.IsSame)) : 0;
        _view.Reveal |= fromStart;
        WantPreview();
        Repaint();
    }

    /// <summary>Something that was found in a patch can't be entered, so this is the patch around it.</summary>
    static Place PatchOf(Place place) => place.Node.Kind == ThingKind.Patch ? place : place.Parent!;

    void Go(Place? place)
    {
        if (place is { Node.Kind: not ThingKind.Patch, Parent: { } around })
        {
            var id = place.Node.Id;
            Go(around);
            if (ActivePatch.Current is not { } patch_ || patch_.Canvas.Solution.GetDescendent(id) is not { } element) return;
            patch_.Select(element.Identity);
            if (element is Node { Bounds: var b }) patch_.CenterOn(new PointF(b.Center.X, b.Center.Y));
            else if (element is Pad { Bounds: var p }) patch_.CenterOn(new PointF(p.Center.X, p.Center.Y));
            return;
        }
        if (place == null || _map.Get(place.Node.Target) is not { } patch) return;
        var (way, here) = (place.Way, _here?.Way);
        var isUp = here != null && here.Count > way.Count && here[way.Count - 1].IsSame(place);
        End();
        _traveler.GoTo(patch.Canvas, place.Path, isUp ? here![way.Count].Node.Id : null);
        SearchFor("");
        FindHere(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape when _query.Length > 0: SearchFor(""); return true;
            case Keys.Escape: End(); return true;
            case Keys.Enter: Go(Destination); return true;
            case Keys.Tab: Run(new Target(Action.Scope)); return true;
            case Keys.Up: Step(keyData, -1); return true;
            case Keys.Down: Step(keyData, 1); return true;
            case Keys.PageUp: Step(keyData, -10); return true;
            case Keys.PageDown: Step(keyData, 10); return true;
            case Keys.Back: if (_query.Length > 0) SearchFor(_query[..^1]); return true;
            case Keys.Back | Keys.Control: SearchFor(_query.TrimEnd().LastIndexOf(' ') is >= 0 and var space ? _query[..(space + 1)] : ""); return true;
            case Keys.Delete: return true; // would delete nodes in the patch
            case Keys.Right when _query.Length > 0: // look around there
                if (Destination is { } found)
                {
                    SearchFor("");
                    Select(PatchOf(found));
                }
                return true;
            case Keys.Left when _query.Length > 0: return true;
            case Keys.Right or Keys.Left: _view.Move(keyData); return true;
            case Keys.Right | Keys.Shift when _query.Length == 0 && _selected != null && _view is TreeView tree: tree.ToggleAll(_selected); return true;
            case >= (Keys.D1 | Keys.Control) and <= (Keys.D4 | Keys.Control): Show(_views[(int)(keyData & Keys.KeyCode) - (int)Keys.D1]); return true;
            case Keys.Home | Keys.Control: Run(new Target(Action.Root)); return true;
            case Keys.Apps or Keys.F10 | Keys.Shift: ShowMenu(new(LogicalToDeviceUnits(12), LogicalToDeviceUnits(40))); return true;
            case Keys.Oemplus | Keys.Control or Keys.Add | Keys.Control: Zoom(-1); return true;
            case Keys.OemMinus | Keys.Control or Keys.Subtract | Keys.Control: Zoom(1); return true;
            case Keys.Home: if (_query.Length == 0 && _selected != null) Select(_selected.Root); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void Zoom(int by)
    {
        _view.Wheel(new SKPoint(_viewArea.Width / 2, _viewArea.Height / 2), by, true);
        Repaint();
    }

    protected override bool TakesKeys => false; // the letters are for searching

    void Step(Keys key, int steps)
    {
        if (_query.Length == 0) _view.Move(key);
        else if (_results.Count > 0)
        {
            _result = Math.Clamp(_result + steps, 0, _results.Count - 1);
            _view.Reveal = true;
            WantPreview();
            Repaint();
        }
    }

    /// <summary>Switches to another view. It starts at the same place.</summary>
    void Show(int steps) => Show(_views[(Array.IndexOf(_views, _view) + steps + _views.Length) % _views.Length]);

    public override void OnOptionsChanged()
    {
        if (Array.Find(_views, v => v.Name == Options.View.Value) is { } view && view != _view) Show(view);
    }

    void Show(TravelView view)
    {
        _view = view;
        _view.Reveal = true;
        Options.View.Set(view.Name);
        WantPreview();
        Repaint();
    }

    /// <summary>While searching: the patches in a place, and whatever else was found in it.</summary>
    internal List<PlacedNode> FoundIn(Place? place)
    {
        var nodes = NodesIn(place);
        return _query.Length > 0 && place != null && _thingsIn.TryGetValue(place, out var things) ? [.. nodes, .. things] : nodes;
    }
    readonly Dictionary<Place, List<PlacedNode>> _thingsIn = new(PlaceComparer.Instance);

    internal List<PlacedNode> NodesIn(Place? place) => place == null ? _map.Roots : _map.Get(place.Node.Target)?.Nodes ?? new();

    void Run(Target target)
    {
        Surface.Focus();
        switch (target.Action)
        {
            case Action.Select when target.Index >= 0:
                _result = target.Index;
                WantPreview();
                Repaint();
                break;
            case Action.Select: Select(target.Place, false); break;
            case Action.Toggle: ((TreeView)_view).Toggle(target.Place!); break;
            case Action.View: Show(_views[target.Index]); break;
            case Action.Go: Go(target.Place); break;
            case Action.Scope:
                _onlyInside = !_onlyInside;
                Search(true);
                break;
            case Action.Root:
                End();
                FastTravelPowerUp.GoToRoot(_traveler);
                break;
            case Action.Back:
                End();
                _traveler.GoBack();
                break;
            case Action.KeepTabs:
                Options.KeepTabs.Set(!Options.KeepTabs.IsOn);
                Repaint();
                break;
        }
    }

    void OnWheel(object? sender, MouseEventArgs e)
    {
        var at = new SKPoint(e.X * 96f / DeviceDpi - _viewArea.Left, e.Y * 96f / DeviceDpi - _viewArea.Top);
        _view.Wheel(at, -e.Delta / 120f, ModifierKeys.HasFlag(Keys.Control));
        Repaint();
    }

    void ShowMenu(System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        foreach (var view in _views)
            menu.Items.Add(new ToolStripMenuItem(view.Name, null, (_, _) => Show(view)) { Checked = view == _view });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Keep the tabs I pass", null, (_, _) => Run(new Target(Action.KeepTabs))) { Checked = Options.KeepTabs.IsOn });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(this, PowerUpInfo.FastTravel));
        menu.Closed += (_, _) => menu.BeginInvoke(menu.Dispose);
        menu.Show(Surface, location);
    }

    Target TargetAt(System.Drawing.Point point)
    {
        for (var i = _targets.Count - 1; i >= 0; i--)
            if (_targets[i].Area.Contains(point.X, point.Y)) return _targets[i].Target;
        return default;
    }

    void Hover(Target target)
    {
        if (target == _hovered) return;
        _hovered = target;
        Surface.Cursor = target.Action == Action.None ? Cursors.Default : Cursors.Hand;
        var hint = target.Action switch
        {
            Action.Select => $"{WayTo(target.Place!)}\n{Path.GetFileName(_map.Known(PatchOf(target.Place!).Node.Target)?.Document.FilePath)}\nDouble-click to go there",
            Action.Scope => "Search everywhere, or only inside the patch you are in (Tab)",
            Action.View => _views[target.Index].Hint + $"\nCtrl+{target.Index + 1}",
            Action.Back => "To the patch where you were before",
            Action.Root => "To the root of the application",
            _ => null,
        };
        if (hint != _hint) _tooltip.SetToolTip(Surface, _hint = hint);
        Repaint();
    }

    internal string WayTo(Place place) => string.Join(" \u203a ", place.Way.Select(NameOf));

    /// <summary>With a number if there are several in the same patch.</summary>
    internal string NameOf(Place place)
    {
        var nodes = NodesIn(place.Parent);
        return nodes.FindIndex(n => n.Id == place.Node.Id) is >= 0 and var index && NumberOf(nodes, index) is { Length: > 0 } number ? $"{place.Node.Name} {number}" : place.Node.Name;
    }

    /// <summary>Where one can click to select a place, in device independent pixels.</summary>
    internal void AddTarget(SKRect area, Place place, int result = -1) => AddTarget(area, new Target(Action.Select, place, result));
    internal void AddToggle(SKRect area, Place place) => AddTarget(area, new Target(Action.Toggle, place));

    void AddTarget(SKRect area, Target target)
    {
        var dpi = DeviceDpi / 96f;
        area.Top = Math.Max(area.Top, _viewArea.Top);
        area.Bottom = Math.Min(area.Bottom, _viewArea.Bottom);
        if (area.Height > 0) _targets.Add((new SKRect(area.Left * dpi, area.Top * dpi, area.Right * dpi, area.Bottom * dpi), target));
    }

    protected override void Render(CallerInfo caller)
    {
        var canvas = caller.Canvas;
        var dpi = DeviceDpi / 96f;
        var (width, height) = (Surface.ClientSize.Width / dpi, Surface.ClientSize.Height / dpi);
        _targets.Clear();
        using var brush = new Painter(canvas);
        var text = brush.Color;
        canvas.Clear(brush.Back);
        canvas.Save();
        canvas.Scale(dpi);

        DrawSearch();
        var top = HeaderHeight;
        var preview = PreviewArea;
        // What is left for the list
        var bottom = preview.IsEmpty || IsPreviewAside ? height - FooterHeight : preview.Top;
        var right = preview.IsEmpty || !IsPreviewAside ? width : preview.Left;
        if (ActivePatch.Problem is { } problem) brush.Text(problem, Border, top + 20, right - 2 * Border);
        else
        {
            if (_query.Length == 0)
            {
                DrawTrail();
                top += TrailHeight;
            }
            _viewArea = new SKRect(0, top, right, Math.Max(top, bottom));
            if (_selected == null || _query.Length > 0 && _results.Count == 0)
                brush.Text(!_map.IsComplete ? "Looking around\u2026" : _selected == null ? "No application is open" : "Nothing found", Border + 2, top + 18, right - 2 * Border, alpha: 150);
            else
            {
                canvas.Save();
                canvas.ClipRect(_viewArea);
                _view.Draw(brush, canvas, _viewArea);
                canvas.Restore();
            }
        }
        DrawPreview();
        // After the picture, because that has a background
        if (!preview.IsEmpty) brush.Fill(IsPreviewAside ? SKRect.Create(preview.Left, preview.Top, 1, preview.Height) : SKRect.Create(0, preview.Top, width, 1), text.WithAlpha(40));
        if (FooterHeight > 0) DrawFooter();
        canvas.Restore();

        void DrawSearch()
        {
            var scope = _onlyInside ? "In " + (_here?.Node.Name ?? "this patch") : width < 200 ? "All" : "Everywhere";
            var hasScope = _query.Length > 0 || _onlyInside; // nothing to choose before there is a search
            var scopeWidth = hasScope ? Math.Min(brush.Measure(scope, 11, true) + 18, width * 0.4f) + 5 : 0;
            var field = new SKRect(Border, 7, width - Border - scopeWidth, 31);
            brush.Fill(field, text.WithAlpha(14), 4);
            brush.Frame(field, ContainsFocus ? EditorTheme.Match : text.WithAlpha(70), 4);
            var end = field.Left + 8;
            if (_query.Length == 0) brush.Text(width > 520 ? "Type to search. Only some: n nodes, p pads, i IO boxes, c comments, then a space" : "Type to search", end + 3, field.MidY + 4, field.Width - 16, 11.5f, alpha: 110);
            else end += brush.Text(_query, end, field.MidY + 4, field.Width - 16, 12, true, fromStart: true);
            if (ContainsFocus) brush.Fill(SKRect.Create(end + 1, field.Top + 5, 1, field.Height - 10), text);
            if (hasScope) Button(new SKRect(field.Right + 5, 7, width - Border, 31), scope, new Target(Action.Scope), _onlyInside);
        }

        void DrawTrail()
        {
            // The way to where the user is. When there isn't enough space, its start gives way: the root has a button.
            if (_here == null) return;
            var way = _here.Way;
            var names = way.Select(NameOf).ToList();
            var first = 0;
            float Total() => names.Skip(first).Sum(n => brush.Measure(n, 11, true) + 16);
            while (first < way.Count - 1 && Total() > right - 2 * Border) first++;
            var x = Border;
            for (var i = first; i < way.Count; i++)
            {
                var target = new Target(Action.Go, way[i]);
                var isHere = i == way.Count - 1;
                var w = brush.Text(names[i], x + 2, top + 15, right - Border - x, 11, isHere || _hovered.Place == way[i], (byte)(isHere || _hovered.Place == way[i] ? 255 : 170));
                _targets.Add((Scaled(SKRect.Create(x, top, w + 6, TrailHeight - 4)), target));
                x += w + 6;
                if (!isHere) x += brush.Text("\u203a", x + 2, top + 15, 20, 11, alpha: 120) + 4;
            }
        }

        void DrawPreview()
        {
            if (preview.IsEmpty) return;
            if (_previewSize != PictureSize && !_isPreviewWanted) WantPreview(); // the window has another size now
            if (Destination is not { } place) return;
            var (area, picture) = (preview, PictureArea);
            if (_preview is { } image)
            {
                var scale = Math.Min(1, Math.Min(picture.Width * dpi / image.Width, picture.Height * dpi / image.Height));
                var (w, h) = (image.Width / dpi * scale, image.Height / dpi * scale);
                canvas.DrawImage(image, SKRect.Create(picture.MidX - w / 2, IsPreviewAside ? picture.Top : picture.MidY - h / 2, w, h));
            }
            var left = area.Left + Border + 2;
            var available = (IsPreviewAside ? area.Right : picture.Left) - left - 6;
            var patch = _map.Known(PatchOf(place).Node.Target);
            brush.Text(NameOf(place), left, area.Top + 22, available, 13, true);
            var file = Path.GetFileName(patch?.Document.FilePath ?? "");
            if (file != Path.GetFileName(ActivePatch.Current?.Canvas.Document.FilePath)) brush.Text(file, left, area.Top + 39, available, 10, alpha: 160);
            if (patch?.HasError == true) brush.Text("Has an error inside", left, area.Top + (IsPreviewAside ? 50 : 54), available, 10, color: EditorTheme.Error);
        }

        void DrawFooter()
        {
            var y = height - FooterHeight;
            var x = Border;
            if (_here is { Parent: not null }) Add("Root", Action.Root);
            if (_traveler.CanGoBack) Add("Back", Action.Back);
            if (IsPointed || x > Border) brush.Fill(SKRect.Create(0, y, width, 1), text.WithAlpha(40));
            var right = width - Border;
            float WidthOf(TravelView view) => brush.Measure(view.Name, 11, true) + 16;
            var fits = x + 8 + _views.Sum(v => WidthOf(v) + 3) <= right;
            for (var i = _views.Length - 1; i >= 0 && IsPointed; i--)
            {
                // In a narrow window there is only one button. It goes to the next view.
                if (!fits && _views[i] != _view) continue;
                var w = WidthOf(_views[i]);
                if (right - w < x) continue; // the menu has it too
                right -= w;
                Button(SKRect.Create(right, y + 7, w, 26), _views[i].Name, new Target(Action.View, Index: fits ? i : (i + 1) % _views.Length), _views[i] == _view);
                right -= 3;
            }
            var state = _query.Length > 0 ? _results.Count >= MaxResults ? $"First {MaxResults} found" : ""
                : _map.IsComplete ? "" : $"{_map.PatchCount} patches\u2026";
            var space = right - 8 - x;
            var length = brush.Measure(state, 10);
            if (length <= space) brush.Text(state, x + (space - length) / 2 + 4, y + 24, space, 10, alpha: 140);

            void Add(string label, Action action)
            {
                Button(SKRect.Create(x, y + 7, 46, 26), label, new Target(action));
                x += 50;
            }
        }

        void Button(SKRect area, string label, Target target, bool isOn = false, bool isEnabled = true)
        {
            brush.Button(area, label, _hovered == target, isOn, isEnabled);
            if (isEnabled) _targets.Add((Scaled(area), target));
        }

        SKRect Scaled(SKRect area) => new(area.Left * dpi, area.Top * dpi, area.Right * dpi, area.Bottom * dpi);
    }

    /// <summary>Tells nodes with the same name in one patch apart.</summary>
    internal static string NumberOf(List<PlacedNode> nodes, int index)
    {
        if (nodes[index].Kind != ThingKind.Patch) return WordFor(nodes[index].Kind);
        bool IsSame(int other) => other >= 0 && other < nodes.Count && nodes[other].Name == nodes[index].Name;
        if (!IsSame(index - 1) && !IsSame(index + 1)) return "";
        var first = index;
        while (IsSame(first - 1)) first--;
        return $"#{index - first + 1}";
    }

    internal static string WordFor(ThingKind kind) => kind switch { ThingKind.Node => "node", ThingKind.Pad => "pad", ThingKind.IOBox => "IO box", ThingKind.Comment => "comment", _ => "" };

    internal static string Short(double count) => count switch
    {
        < 10_000 => count.ToString("0"),
        < 1_000_000 => (count / 1000).ToString("0") + "k",
        < 1e9 => (count / 1e6).ToString("0.#") + "M",
        _ => "many",
    };

    void OnThemeChanged(object? sender, EventArgs e)
    {
        _previewSource = null;
        WantPreview();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            _nextLook = 0;
            WantPreview(); // docking hides it for a moment, and with that the picture was gone
        }
        else
        {
            _preview?.Dispose();
            _preview = null;
            _previewSource = null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VL.Core.Viewer.Styles.Instance.OnStyleChanged -= OnThemeChanged;
            _preview?.Dispose();
            _tooltip.Dispose();
        }
        base.Dispose(disposing);
    }
}
