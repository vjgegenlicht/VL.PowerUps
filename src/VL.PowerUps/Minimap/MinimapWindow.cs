using System.Diagnostics;
using SkiaSharp;
using Stride.Core.Mathematics;
using VL.Core.Viewer;
using VL.HDE;
using VL.Lang;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.LiveView;
using VL.Skia;
using Message = VL.Lang.Message;

namespace VL.PowerUps.Minimap;

/// <summary>
/// The window of the minimap. What costs time happens as rarely as possible:
/// <list type="bullet">
/// <item>nothing changed: a few comparisons per frame, no drawing</item>
/// <item>view moved: one image and one frame are drawn</item>
/// <item>frame dragged: it follows the mouse at once, the much slower patch editor follows as fast as it can</item>
/// <item>selection, warnings or errors changed: their markers are placed anew</item>
/// <item>recent edits fade: one frame every few seconds, until they are gone</item>
/// <item>patch edited, window or patch editor resized: the image is drawn anew</item>
/// </list>
/// Modes other than the plain map live in objects that exist only while the mode is on.
/// </summary>
public sealed class MinimapWindow : PowerUpWindow, ILinkMap
{
    ActivePatch? _patch;
    Compound? _source;    // the state of the patch that _map shows
    MapImage? _map;
    readonly PatchMessages _messages = new();
    List<Alert> _alerts = new();
    readonly PatchSelection _selection = new();
    readonly List<SKRect> _selected = new();
    readonly List<SKPoint> _selectedLinks = new();
    readonly RecentEdits _edits = new();
    readonly List<SKRect>[] _glows = Enumerable.Range(0, FadeSteps).Select(_ => new List<SKRect>()).ToArray(); // the last one is the brightest
    long _nextFade;
    SKRect _view; // where the frame was painted
    readonly RoundButtons _modes = new(
        new("Map", "M3 6 L9 3.5 L15 6 L21 3.5 L21 18 L15 20.5 L9 18 L3 20.5 Z M9 3.5 L9 18 M15 6 L15 20.5"),
        new("Heatmap: how long nodes take", "M12 2.5 C13 7 18.5 9 18.5 15 C18.5 18.6 15.6 21.5 12 21.5 C8.4 21.5 5.5 18.6 5.5 15 C5.5 11.5 7.5 10 8.5 7.5 C9.5 9 10 10 10.3 11 C11.8 8.5 12.2 5.5 12 2.5 Z"),
        new("Live: events, nulls and what doesn't run, in the patch and on the map", "M2 12.5 L7 12.5 L10 4 L14 20 L17 12.5 L22 12.5"),
        new("Filter: highlight and step through a type, a library, inputs, errors\u2026", "M3.5 5 L20.5 5 L14 12.5 L14 19.5 L10 17.5 L10 12.5 Z"),
        new("Fog of war: what you haven't looked at for a long time", "M7 14.5 C3.5 14.5 2.5 9.5 6.5 9 C7 4 14 3 15.5 7.5 C20.5 6.5 22 14.5 17 14.5 Z M4.5 18 L15 18 M18.5 18 L20 18 M8 21.5 L18 21.5")) { Switch = FogSwitch };
    readonly StepBar _stepBar = new();
    readonly LinkHopper _links;
    int _linksVersion;
    readonly ToolTip _tooltip = new();
    string? _hint;
    PatchShapes.Definition? _toOpen; // double-clicked, opens when the button is up again
    readonly Dictionary<PatchShapes.Definition, List<Message>> _problems = new();
    Heatmap? _heatmap; // null: the mode is off, nothing is measured
    Spotlight? _spotlight; // null: no filter
    Fog? _fog; // null: off, nothing is remembered
    Tour? _tour; // null: neither of the two, the keys belong to vvvv
    IReadOnlyList<Stop> _problemStops = [];
    bool _toFilter; // the menu opens when the button is up again
    readonly FilterBanks _banks;
    int _toBank = -1; // the same for the menu of a bank
    bool _themeChanged, _navigating;
    long _nextRedraw;
    System.Drawing.PointF? _target; // where the frame was dragged to, until the patch editor is there too
    bool _behind; // the frame was dragged on since the map was painted
    bool _panning, _updatePosted;
    long _lastPaint, _lastPan;

    // Windows paints only when no input is waiting, and the patch editor before this window. A fast mouse could
    // keep the map from being painted for a long time, so while the view moves the map doesn't wait for its turn.
    static readonly TimeSpan s_paintInterval = TimeSpan.FromMilliseconds(6);
    static readonly TimeSpan s_panInterval = TimeSpan.FromMilliseconds(16);

    // Larger selections are tinted instead of outlined
    const int MaxOutlines = 40;

    // Recent edits fade in steps, because each one costs a frame
    const int FadeSteps = 12;

    /// <summary>A warning or an error, placed on the map.</summary>
    readonly record struct Alert(SKPoint Position, MessageSeverity Severity);

    public MinimapWindow(WindowContext context, Int2 size, LinkHopper links) : base(context, "Minimap", size)
    {
        _links = links;
        _links.Map = this;
        if (Options.Fog.IsOn) SwitchFog(true);
        _banks = new FilterBanks(PressBank, HasFocus, NextMode);
        Surface.MouseDown += (_, e) =>
        {
            var bank = _banks.HitTest(new SKPoint(e.X, e.Y), ContentSize, DeviceDpi / 96f);
            if (e.Button == MouseButtons.Right) (_toBank, _toFilter) = (bank, bank < 0);
            if (e.Button != MouseButtons.Left) return;
            var mode = _modes.HitTest(new SKPoint(e.X, e.Y), ContentSize, DeviceDpi / 96f);
            if (bank >= 0) PressBank(bank, false);
            else if (mode == FilterMode) _toFilter = true;
            else if (mode == LiveMode && !LiveSwitch.IsAvailable) return;
            else if (mode == FogSwitch) SwitchFog(_fog == null);
            else if (mode >= 0) SwitchTo(mode);
            else if (_tour != null && _stepBar.HitTest(new SKPoint(e.X, e.Y), ContentSize, DeviceDpi / 96f) is { } step) _tour.Go(step);
            else if (_map == null || e.Y >= _map.Image.Height) return;
            else if (e.Clicks == 2 && _map.Labels.At(new SKPoint(e.X, e.Y)) is { Canvas: not null } definition) _toOpen = definition;
            else { _navigating = true; GoTo(e.Location); }
        };
        Surface.MouseMove += (_, e) => { if (_navigating) GoTo(e.Location); else Hover(new SKPoint(e.X, e.Y)); };
        Surface.MouseLeave += (_, _) => Hover(null);
        Surface.MouseUp += (_, e) =>
        {
            _navigating = false;
            Pan();
            _patch?.Control.Focus(); // back to patching
            if (_toOpen?.Canvas is { } canvas) ActivePatch.Open(canvas);
            _toOpen = null;
            if (_toBank >= 0) ShowBankMenu(_toBank, e.Location);
            else if (_toFilter) ShowFilterMenu(e.Location);
            _toFilter = false;
            _toBank = -1;
        };
        Surface.MouseWheel += (_, e) => _patch?.Zoom(MathF.Pow(1.1f, e.Delta / 120f));
        Styles.Instance.OnStyleChanged += OnThemeChanged;
    }

    Control? ILinkMap.Surface => _map != null && Surface.Visible ? Surface : null;

    bool ILinkMap.TryAim(System.Drawing.Point point, out SKPoint place, out float pixel)
    {
        (place, pixel) = (default, 0);
        var (p, dpi) = (new SKPoint(point.X, point.Y), DeviceDpi / 96f);
        if (_map == null || p.X < 0 || p.Y < 0 || p.X >= _map.Image.Width || p.Y >= _map.Image.Height || _navigating
            || _banks.HitTest(p, ContentSize, dpi) >= 0 || _modes.HitTest(p, ContentSize, dpi) >= 0
            || _tour != null && _stepBar.HitTest(p, ContentSize, dpi) != null) return false;
        place = _map.ToPatch(p);
        pixel = _map.ToPatch(new SKPoint(1, 0)).X - _map.ToPatch(new SKPoint(0, 0)).X;
        return true;
    }

    /// <summary>A click that connects a link must not take the keyboard away from the patch.</summary>
    protected override void WndProc(ref System.Windows.Forms.Message m)
    {
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        if (m.Msg == WM_MOUSEACTIVATE && _links.IsAiming) m.Result = MA_NOACTIVATE;
        else base.WndProc(ref m);
    }

    /// <summary>The map and the row of buttons. They lie below the map if there is space, otherwise on top of it.</summary>
    SKSize ContentSize => new(Surface.ClientSize.Width, _map == null
        ? Surface.ClientSize.Height
        : Math.Min(Surface.ClientSize.Height, _map.Image.Height + (RoundButtons.Height + (_tour != null ? StepBar.Height : 0)) * DeviceDpi / 96f));

    void Hover(SKPoint? point)
    {
        if (_modes.Hover(point, ContentSize, DeviceDpi / 96f)) Repaint();
        if (_tour != null && _stepBar.Hover(point, ContentSize, DeviceDpi / 96f)) Repaint();
        if (_banks.Hover(point, ContentSize, DeviceDpi / 96f)) Repaint();
        var hint = (_modes.Hovered == LiveMode && !LiveSwitch.IsAvailable ? "Live View is switched off" : _modes.Tooltip is { } tip && _modes.Hovered != FogSwitch && MinimapShortcuts.NextMode.Keys != Keys.None ? $"{tip}\n{MinimapShortcuts.NextMode}: next mode" : _modes.Tooltip) ?? _banks.TooltipFor(_spotlight?.Filter) ?? (_tour != null ? _stepBar.TooltipFor(_heatmap != null) : null) ?? (point is { } p && _map?.Labels.At(p) is { } definition ? Describe(definition) : null);
        if (hint == _hint) return;
        _hint = hint;
        _tooltip.SetToolTip(Surface, hint);
    }

    string Describe(PatchShapes.Definition definition)
    {
        var text = $"{definition.KindName} {definition.Name}".TrimEnd();
        if (_problems.TryGetValue(definition, out var problems))
        {
            // An error inside makes vvvv report another one for everything around it. Count only the causes, if they are in here.
            var causes = problems.Where(m => !m.IsFollowUp).ToList();
            if (causes.Count == 0) causes = problems;
            var warnings = causes.Count(m => m.Severity == MessageSeverity.Warning);
            text += "\n" + string.Join(", ", new[] { Count(causes.Count - warnings, "error"), Count(warnings, "warning") }.Where(t => t != null));
        }
        if (_heatmap?.TimeOf(definition.Element.Identity) is { } time) text += $"\n{time} per frame, all calls together";
        return definition.Canvas == null ? text : text + "\nDouble-click to open";

        static string? Count(int count, string what) => count == 0 ? null : count == 1 ? $"1 {what}" : $"{count} {what}s";
    }

    const int HeatmapMode = 1, LiveMode = 2, FilterMode = 3, FogSwitch = 4;

    public override void OnOptionsChanged()
    {
        if (Options.Fog.IsOn != (_fog != null)) SwitchFog(Options.Fog.IsOn);
        base.OnOptionsChanged();
    }

    void SwitchFog(bool isOn)
    {
        _fog?.Dispose();
        _fog = isOn ? new Fog() : null;
        _modes.IsSwitchedOn = isOn;
        Options.Fog.Set(isOn);
        Repaint();
    }

    /// <param name="filter">For the filter mode.</param>
    void SwitchTo(int mode, Filter filter = default)
    {
        _modes.Active = mode;
        LiveSwitch.IsOn = mode == LiveMode;
        LiveSwitch.IsOnMap = false; // until the next Tick
        LiveSwitch.Map?.Forget();
        _heatmap?.Dispose();
        _spotlight?.Dispose();
        _tour?.Dispose();
        _heatmap = mode == HeatmapMode ? new Heatmap() : null;
        _spotlight = mode == FilterMode ? new Spotlight(filter) : null;
        _tour = mode is HeatmapMode or FilterMode ? new Tour(Visit, HasFocus, isRing: mode == FilterMode) : null;
        Repaint();
    }

    /// <summary>The plain map, the heatmap, live, the last filter, and again.</summary>
    void NextMode()
    {
        var mode = _modes.Active + 1;
        if (mode == LiveMode && !LiveSwitch.IsAvailable) mode++;
        if (_spotlight != null) _lastFilter = _spotlight.Filter;
        var filter = _lastFilter ?? Enumerable.Range(0, FilterBanks.Count).Select(i => _banks[i]).FirstOrDefault(f => f != null);
        if (mode == FilterMode && filter == null || mode > FilterMode) mode = 0;
        SwitchTo(mode, filter ?? default);
    }
    Filter? _lastFilter;

    /// <summary>Turns the filter of a bank on or off. An empty bank takes the filter that is on, or lets the user choose one.</summary>
    /// <param name="save">Replaces what is in there.</param>
    void PressBank(int bank, bool save)
    {
        if (_banks[bank] is { } filter && !save)
        {
            if (_spotlight?.Filter == filter) SwitchTo(0);
            else SwitchTo(FilterMode, filter);
        }
        else if (_spotlight != null) Save(bank, _spotlight.Filter);
        else ShowFilterMenu(new(8, Surface.ClientSize.Height - 8), bank);
    }

    void Save(int bank, Filter? filter)
    {
        _banks[bank] = filter;
        _hint = null; // it says something else now
        Repaint();
    }

    void ShowBankMenu(int bank, System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        if (_spotlight?.Filter is { } current && current != _banks[bank]) menu.Items.Add($"Save \"{current}\" here".Replace("&", "&&"), null, (_, _) => Save(bank, current));
        menu.Items.Add("Choose a filter\u2026", null, (_, _) => BeginInvoke(() => ShowFilterMenu(location, bank)));
        if (_banks[bank] != null) menu.Items.Add("Empty", null, (_, _) => Save(bank, null));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(FindForm(), PowerUpInfo.Minimap));
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose); // after the click was handled
        menu.Show(Surface, location);
    }

    /// <param name="bank">Where to save the choice too, or -1.</param>
    void ShowFilterMenu(System.Drawing.Point location, int bank = -1)
    {
        if (_map == null || _patch is not { } patch) return;
        var counts = Spotlight.Count(_map.Shapes, patch.Canvas);
        if (_problemStops.Count > 0) counts[new Filter(FilterKind.Problems)] = _problemStops.Count;
        FilterMenu.Create(counts, _selection.Elements.Select(e => _map.Shapes.Elements.GetValueOrDefault(e.Identity) ?? e), _spotlight?.Filter, Choose).Show(Surface, location);

        void Choose(Filter filter)
        {
            SwitchTo(FilterMode, filter);
            if (bank >= 0) Save(bank, filter);
        }
    }

    /// <summary>Shows a stop of the tour in the patch and selects it there, so that it is easy to spot.</summary>
    void Visit(Stop stop)
    {
        if (_patch is not { } patch) return;
        patch.BringIntoView(new System.Drawing.PointF(stop.Place.X, stop.Place.Y));
        patch.Select(stop.Id);
        Repaint();
    }

    protected override bool IsTool => false; // the one window that is meant to stay

    // ---- Without the mouse

    protected override IEnumerable<ClickPlace> ClickPlaces => _map == null || _tour != null ? [] : _map.Labels.Places.Select(p => new ClickPlace(p.Area, p.Definition.Element.Identity));
    protected override void Press(object target, System.Drawing.Point at)
    {
        if (_map?.Labels.Places.FirstOrDefault(p => p.Definition.Element.Identity.Equals(target)).Definition is not { Canvas: { } canvas }) return;
        _patch?.Control.Focus();
        ActivePatch.Open(canvas);
    }
    protected override void OpenMenu(object? target, System.Drawing.Point at) => ShowFilterMenu(new(8, 8));
    protected override string OwnKeys => "Arrows or WASD: move the patch\nZ and X, or + and \u2212: zoom\nTab: next place, or next definition\nE: open the definition\nM: next mode\nF: filters\nG: fog of war\n1 to 4: filter banks, with Ctrl to save, with Shift for their menu";

    protected override bool PressKey(Keys keys, bool isByKeys)
    {
        if (!isByKeys || _patch is not { } patch) return false;
        switch (keys)
        {
            case Keys.Left or Keys.A: Pan(-1, 0); return true;
            case Keys.Right or Keys.D: Pan(1, 0); return true;
            case Keys.Up or Keys.W: Pan(0, -1); return true;
            case Keys.Down or Keys.S: Pan(0, 1); return true;
            case Keys.Z or Keys.Oemplus or Keys.Add or Keys.PageUp: patch.Zoom(1.2f); return true;
            case Keys.X or Keys.OemMinus or Keys.Subtract or Keys.PageDown: patch.Zoom(1 / 1.2f); return true;
            case Keys.Tab when _tour != null: _tour.Go(Step.Down); return true;
            case Keys.Tab | Keys.Shift when _tour != null: _tour.Go(Step.Up); return true;
            case Keys.Home when _tour != null: _tour.Go(Step.First); return true;
            case Keys.End when _tour != null: _tour.Go(Step.Last); return true;
            case Keys.M: NextMode(); return true;
            case Keys.G: SwitchFog(_fog == null); return true;
        }
        if ((keys & Keys.KeyCode) - Keys.D1 is var bank && (bank < 0 || bank >= FilterBanks.Count)) return false;
        switch (keys & ~Keys.KeyCode)
        {
            case Keys.None: PressBank(bank, false); return true;
            case Keys.Control: PressBank(bank, true); return true;
            case Keys.Shift: ShowBankMenu(bank, new(8, Surface.ClientSize.Height - 8)); return true;
        }
        return false;

        void Pan(int x, int y)
        {
            var area = patch.VisibleArea;
            patch.CenterOn(new(area.X + area.Width * (0.5f + x * 0.2f), area.Y + area.Height * (0.5f + y * 0.2f)));
        }
    }

    bool HasFocus(nint window) => window == _patch?.Control.Handle || window == Surface.Handle || window == Handle;

    public override void Tick()
    {
        UpdateMap();
        // The shortcut turned it on or off
        if (LiveSwitch.IsOn != (_modes.Active == LiveMode)) SwitchTo(LiveSwitch.IsOn ? LiveMode : 0);
        if (_links.Version != _linksVersion)
        {
            _linksVersion = _links.Version;
            Repaint();
        }
        // The mouse stopped before the map or the patch editor was there
        if (_behind) Repaint();
        if (_target != null) PanIfDue();
        if (_map == null) return;
        if (_fog != null && _patch is { } seen && _fog.Tick(seen)) Repaint();
        if (_spotlight != null && _patch is { } patch && _spotlight.Tick(_map, patch.Canvas, _problemStops, DeviceDpi / 96f))
        {
            _tour?.Show(_spotlight.Stops);
            Repaint();
        }
        LiveSwitch.IsOnMap = _modes.Active == LiveMode && TopLevelControl is not Form { WindowState: FormWindowState.Minimized };
        if (LiveSwitch.IsOnMap && LiveSwitch.Map?.Tick(_map, DeviceDpi / 96f) == true) Repaint();
        if (_heatmap == null) return;
        if (TopLevelControl is Form { WindowState: FormWindowState.Minimized }) _heatmap.Pause(); // nobody sees it
        else if (_heatmap.Tick(_map, DeviceDpi / 96f))
        {
            _tour?.Show(_heatmap.Stops);
            Repaint();
        }
    }

    void UpdateMap()
    {
        var patch = ActivePatch.Current;
        if (patch?.View != _patch?.View)
        {
            Follow(patch);
            _nextRedraw = 0; // show the other patch at once
        }
        _patch = patch;

        var size = Surface.ClientSize;
        if (patch is not { } p || size.Width < 1 || size.Height < 1) return;
        var source = PatchShapes.SourceOf(p.Canvas);
        var viewSize = new SKSize(p.ViewSize.Width, p.ViewSize.Height);
        // A link that hangs on the mouse is part of the patch and changes it with each move. That isn't an edit yet.
        var patchChanged = source != _source && (_map == null || !_links.IsActive);
        if (_messages.Update(p.Canvas.Document)) UpdateAlerts();
        if (_selection.Update()) UpdateSelection();
        if (_edits.Any && Stopwatch.GetTimestamp() >= _nextFade) UpdateGlows();
        if (!patchChanged && !_themeChanged && _map != null && _map.WindowSize.Width == size.Width && _map.WindowSize.Height == size.Height && _map.ViewSize == viewSize && _map.HasGrid == Options.Grid.IsOn) return;

        // While dragging nodes the patch changes with every mouse move. Spend at most a tenth of the time on
        // redrawing, so that the editor stays fluid in very large patches too.
        var start = Stopwatch.GetTimestamp();
        if (start < _nextRedraw) return;
        var shapes = patchChanged || _themeChanged || _map == null ? PatchShapes.Of(source, p.Canvas, _themeChanged) : _map.Shapes;
        _map?.Dispose();
        _map = new MapImage(shapes, new SKSizeI(size.Width, size.Height), viewSize, DeviceDpi / 96f, hasGrid: Options.Grid.IsOn);
        if (patchChanged) _source = source;
        _themeChanged = false;
        if (patchChanged) _edits.Observe(shapes, p.Canvas.Identity);
        UpdateAlerts();
        UpdateSelection();
        UpdateGlows();
        var end = Stopwatch.GetTimestamp();
        _nextRedraw = end + 9 * (end - start);
        Repaint();
    }

    /// <summary>Finds out where on the map the current warnings and errors are.</summary>
    void UpdateAlerts()
    {
        if (_map == null) return;
        // Where many are close together the worst one is enough. This also limits how much there is to draw.
        var worst = new Dictionary<(int, int), Alert>();
        var cell = 4 * DeviceDpi / 96f;
        var shapes = _map.Shapes;
        var document = shapes.DocumentId;
        var messages = _messages.All.Where(m => m.Severity >= MessageSeverity.Warning && m.Location.DocumentId == document).ToList();
        shapes.FindDefinitions(messages.Select(m => m.Location).Where(l => shapes.PlaceOf(l) == null));
        _problems.Clear();
        UpdateProblemStops(messages);
        foreach (var message in messages)
        {
            SKPoint position;
            if (shapes.DefinitionOf(message.Location) is { } definition)
            {
                // In front of the label, so that the name stays readable
                position = _map.ToMap(new SKPoint(definition.Bounds.Left, definition.Bounds.MidY));
                position.X -= 5 * DeviceDpi / 96f;
                if (!_problems.TryGetValue(definition, out var problems)) _problems[definition] = problems = new();
                problems.Add(message);
            }
            else if (shapes.PlaceOf(message.Location) is { } place)
            {
                position = _map.ToMap(place);
                if (shapes.IsPatchPin(place)) position.X += 8 * DeviceDpi / 96f; // don't cover its marker
            }
            else continue;
            var key = ((int)(position.X / cell), (int)(position.Y / cell));
            if (!worst.TryGetValue(key, out var other) || other.Severity < message.Severity)
                worst[key] = new Alert(position, message.Severity);
        }
        var alerts = worst.Values.OrderBy(a => a.Severity).ThenBy(a => a.Position.Y).ThenBy(a => a.Position.X).ToList();
        if (alerts.SequenceEqual(_alerts)) return;
        _alerts = alerts;
        Repaint();
    }

    /// <summary>Warnings and errors to step through: one stop for each node or definition, with what its worst message says.</summary>
    void UpdateProblemStops(List<Message> messages)
    {
        var shapes = _map!.Shapes;
        _problemStops = messages
            .Select(m => (Message: m, Element: shapes.DefinitionOf(m.Location)?.Element ?? shapes.ElementOf(m.Location)))
            .Where(p => p.Element != null)
            .GroupBy(p => p.Element!.Identity)
            .Select(group =>
            {
                var (message, element) = group.OrderByDescending(p => p.Message.Severity).ThenBy(p => p.Message.IsFollowUp).First();
                var place = shapes.PlaceOf(message.Location);
                var area = shapes.PlaceOf(element!) ?? (place is { } p ? SKRect.Create(p.X - 5, p.Y - 5, 10, 10) : default);
                return new Stop(group.Key, area, ElementNames.Of(element!).Name, (message.What ?? "").Split('\n')[0].Trim());
            }).ToList();
    }

    /// <summary>Places the outlines of what is selected.</summary>
    void UpdateSelection()
    {
        if (_map == null || _selected.Count + _selectedLinks.Count == 0 && !_selection.Elements.Any()) return;
        _selected.Clear();
        _selectedLinks.Clear();
        var dpi = DeviceDpi / 96f;
        var taken = new HashSet<(int, int)>();
        foreach (var element in _selection.Elements)
        {
            if (_map.Shapes.Elements.TryGetValue(element.Identity, out var current) && current is Link link)
                PatchShapes.AddLine(link, _selectedLinks);
            else if (_map.Shapes.PlaceOf(element) is { } place)
                AddIfFree(_selected, _map.ToMap(place), taken, 7 * dpi);
        }
        for (var i = 0; i < _selectedLinks.Count; i++) _selectedLinks[i] = _map.ToMap(_selectedLinks[i]);
        Repaint();
    }

    /// <summary>Places the glow of recent edits, as bright as they are now.</summary>
    void UpdateGlows()
    {
        _nextFade = Stopwatch.GetTimestamp() + (long)(RecentEdits.Lifetime.TotalSeconds / FadeSteps * Stopwatch.Frequency);
        if (_map == null) return;
        var changed = false;
        foreach (var glow in _glows)
        {
            changed |= glow.Exists(IsGlowVisible);
            glow.Clear();
        }
        var taken = new HashSet<(int, int)>();
        var dpi = DeviceDpi / 96f;
        foreach (var (place, strength) in _edits.Current.OrderByDescending(e => e.Strength))
        {
            AddIfFree(_glows[Math.Clamp((int)(strength * FadeSteps), 0, FadeSteps - 1)], _map.ToMap(place), taken, 4 * dpi);
        }
        if (changed || _glows.Any(g => g.Exists(IsGlowVisible))) Repaint();
    }

    /// <summary>What you edit in front of you needs no marker. It shows the way back when you are somewhere else.</summary>
    bool IsGlowVisible(SKRect glow) => IsPointed || !_view.Contains(glow.MidX, glow.MidY);

    /// <summary>
    /// Adds a rectangle, enlarged to a visible size. In a dense patch many would end up on the same few pixels.
    /// One is enough there, which also limits how much there is to draw.
    /// </summary>
    static void AddIfFree(List<SKRect> rects, SKRect rect, HashSet<(int, int)> taken, float minSize)
    {
        rect.Inflate(Math.Max(0, (minSize - rect.Width) / 2), Math.Max(0, (minSize - rect.Height) / 2));
        // Large ones, like frames, are few and never in the way of others
        if (rect.Width > 2 * minSize || rect.Height > 2 * minSize || taken.Add(((int)(rect.MidX * 2 / minSize), (int)(rect.MidY * 2 / minSize)))) rects.Add(rect);
    }

    protected override void Render(CallerInfo caller)
    {
        _lastPaint = Stopwatch.GetTimestamp();
        _behind = false;
        var canvas = caller.Canvas;
        canvas.Clear(_map == null ? EditorTheme.Background : EditorTheme.Surround);
        var dpi = DeviceDpi / 96f;
        using var paint = new SKPaint { IsAntialias = true };

        if (_patch is not { } patch || _map == null)
        {
            using var font = new SKFont(SKTypeface.Default, 11 * dpi);
            paint.Color = EditorTheme.Text.WithAlpha(120);
            canvas.DrawText(ActivePatch.Problem ?? "Open a patch to see its map", 10 * dpi, 20 * dpi, font, paint);
            return;
        }

        _modes.Disabled = LiveSwitch.IsAvailable ? -1 : LiveMode;
        Arrange(dpi);
        // The map lies like a sheet on a slightly different ground, so you see where it ends
        var sheet = SKRect.Create(_map.Image.Width, _map.Image.Height);
        sheet.Inflate(-4 * dpi, -4 * dpi);
        canvas.Save();
        using var shape = new SKRoundRect(sheet, 4 * dpi);
        canvas.ClipRoundRect(shape, antialias: true);
        canvas.DrawImage(_map.Image, 0, 0);
        var linking = _links is { IsActive: true, Targets.Count: > 0 };
        // The pins or the heat get the attention. An ordinary link doesn't change the whole map, only stepping through the pins does.
        if (linking && (_links.Current >= 0 || _links.IsAiming) || !linking && _heatmap != null) canvas.DrawColor(EditorTheme.Background.WithAlpha(150), SKBlendMode.SrcOver);
        else _spotlight?.Render(canvas);

        if (_fog != null && !linking && _heatmap == null && _spotlight == null) _fog.Render(canvas, paint, _map);

        // What you don't see right now lies in the dark. The frame stays inside the map,
        // so if you get lost outside of the patch it still shows the direction.
        var visible = patch.VisibleArea;
        if (_target is { } target) visible.Location = new(target.X - visible.Width / 2, target.Y - visible.Height / 2);
        var view = _map.ToMap(SKRect.Create(visible.X, visible.Y, visible.Width, visible.Height));
        var map = sheet;
        map.Inflate(-0.75f * dpi, -0.75f * dpi);
        var min = 6 * dpi;
        // Zoomed in a lot, the frame would be too small to see. Let it grow around its center.
        view.Inflate(Math.Max(0, (min - view.Width) / 2), Math.Max(0, (min - view.Height) / 2));
        view.Left = Math.Clamp(view.Left, map.Left, map.Right - min);
        view.Top = Math.Clamp(view.Top, map.Top, map.Bottom - min);
        view.Right = Math.Clamp(view.Right, view.Left + min, map.Right);
        view.Bottom = Math.Clamp(view.Bottom, view.Top + min, map.Bottom);

        _view = view;

        canvas.Save();
        canvas.ClipRect(view, SKClipOperation.Difference);
        canvas.DrawColor(EditorTheme.Background.WithAlpha(110), SKBlendMode.SrcOver);
        canvas.Restore();
        canvas.Restore();

        // Not dimmed either: these help to find the way back
        if (linking) DrawTargets(canvas, paint, _map, dpi);
        else if (_heatmap != null) _heatmap.Render(canvas, paint, shape, ContentSize, dpi, [_beside, _above]);
        else if (LiveSwitch.IsOnMap) LiveSwitch.Map?.Render(canvas, paint, _map, dpi);
        else if (_spotlight == null) DrawGlows(canvas, paint, dpi);
        DrawSelection(canvas, paint, dpi);

        paint.IsStroke = true;
        paint.StrokeWidth = 1.5f * dpi;
        paint.Color = EditorTheme.Text;
        canvas.DrawRoundRect(view, 2 * dpi, 2 * dpi, paint);

        foreach (var alert in _alerts) DrawAlert(canvas, paint, alert, dpi);
        _modes.Render(canvas, paint, ContentSize, dpi, IsPointed);
        if (!linking) _banks.Render(canvas, paint, _spotlight?.Filter, ContentSize, dpi, IsPointed);

        // Last, because the name of where you are is what you want to read
        if (linking)
        {
            if (_links.Current < 0) return;
            var pin = _links.Targets[_links.Current];
            var (name, detail) = ElementNames.Of(pin.Pin.DataHub);
            DrawMarker(pin.Position, name, detail);
        }
        else if (_tour != null)
        {
            if (_spotlight != null) DrawStatus(canvas, paint, _spotlight.Filter.ToString(), dpi);
            _stepBar.Render(canvas, paint, _tour.Current >= 0 ? $"{_tour.Current + 1} of {_tour.Count}" : _tour.Count > 0 ? $"{_tour.Count} found" : "None here", _tour.Count > 0, ContentSize, dpi);
            if (_tour.CurrentStop is { } stop) DrawMarker(stop.Place, stop.Name, stop.Detail);
        }

        void DrawMarker(SKPoint place, string name, string detail) =>
            Marker.Draw(canvas, paint, _map.ToMap(place), name, detail, SKRect.Create(Surface.ClientSize.Width, ContentSize.Height), dpi);
    }

    SKRect _beside, _above; // where a line of text can be

    /// <summary>Decides where buttons and texts go in a window of this size.</summary>
    void Arrange(float dpi)
    {
        // The buttons share the lowest row. If the window is too narrow for that they are stacked, and what isn't needed goes.
        _banks.ShowsHint = _tour == null;
        _banks.Lift = ContentSize.Width < (FilterBanks.Width + _modes.Width) * dpi ? RoundButtons.Height - 7 + (_tour != null ? StepBar.Height : 0) : 0;
        _banks.IsHidden = _banks.Lift > 0 && ContentSize.Height < 200 * dpi;
        var hasBanks = !_banks.IsHidden && (IsPointed || _banks.IndexOf(_spotlight?.Filter) >= 0);
        // Where a line of text can be: next to the buttons, or above all of them
        _beside = new SKRect((_banks.Lift == 0 && hasBanks ? FilterBanks.Width + 3 : 8) * dpi, ContentSize.Height - RoundButtons.Height * dpi, ContentSize.Width - _modes.Width * dpi, ContentSize.Height);
        var row = ContentSize.Height - (RoundButtons.Height + (_tour != null ? StepBar.Height : 0) + (_banks.Lift > 0 && hasBanks ? 22 : 0)) * dpi;
        _above = ContentSize.Height < 140 * dpi ? default : new SKRect(8 * dpi, row - 18 * dpi, ContentSize.Width - 8 * dpi, row);
    }

    /// <summary>A line of text next to the round buttons, or above them if it is too long for that.</summary>
    void DrawStatus(SKCanvas canvas, SKPaint paint, string text, float dpi)
    {
        var (beside, above) = (_beside, _above);
        using var font = new SKFont(SKTypeface.Default, 11 * dpi);
        paint.TextSize = font.Size;
        paint.IsStroke = false;
        var place = paint.MeasureText(text) <= beside.Width - 6 * dpi || above.Width < beside.Width ? beside : above;
        var space = place.Width - 6 * dpi;
        if (space < 20 * dpi) return;
        if (paint.MeasureText(text) > space) text = text[..(int)paint.BreakText(text, Math.Max(0, space - paint.MeasureText("\u2026")))] + "\u2026";
        var bottom = place.MidY + 4 * dpi;
        paint.Color = EditorTheme.Background.WithAlpha(220);
        canvas.DrawRoundRect(SKRect.Create(place.Left - 3 * dpi, bottom - 12 * dpi, paint.MeasureText(text) + 6 * dpi, 16 * dpi), 3 * dpi, 3 * dpi, paint);
        paint.Color = EditorTheme.Text;
        canvas.DrawText(text, place.Left, bottom, font, paint);
    }

    /// <summary>The pins that accept the link the user draws: filled if they are free, a ring if they have a link already.</summary>
    void DrawTargets(SKCanvas canvas, SKPaint paint, MapImage map, float dpi)
    {
        var start = map.ToMap(_links.Start);
        // Where there are too many pins, they would cover the beam
        var isDense = _links.Targets.Count > 600;
        var radius = (isDense ? 2 : 3) * dpi;
        if (!isDense) DrawBeam();
        using (var pins = new Sonar.Pins())
        {
            for (var i = 0; i < _links.Targets.Count; i++) pins.Add(_links, i, map.ToMap(_links.Targets[i].Position), radius);
            if (_links.Current >= 0)
            {
                paint.IsStroke = true;
                paint.StrokeWidth = 2 * dpi;
                paint.Color = EditorTheme.Match;
                canvas.DrawLine(start, map.ToMap(_links.Targets[_links.Current].Position), paint);
            }
            pins.Draw(canvas, paint, radius, dpi);
        }
        if (isDense) DrawBeam();
        paint.Color = EditorTheme.Match;
        paint.IsStroke = false;
        canvas.DrawCircle(start, 3.5f * dpi, paint);

        if (_links.Current >= 0 && !_links.IsAiming) DrawStatus(canvas, paint, $"{_links.Current + 1} of {_links.Targets.Count}", dpi);

        void DrawBeam()
        {
            if (!_links.IsAiming || _links.Direction is not { } direction) return;
            var reach = SKPoint.Distance(start, map.ToMap(_links.Aim)); // the pin closest to there is chosen
            Sonar.DrawBeam(canvas, paint, start, direction, SKRect.Create(map.Image.Width, map.Image.Height), reach, 30 * dpi, dpi);
        }
    }

    void DrawGlows(SKCanvas canvas, SKPaint paint, float dpi)
    {
        paint.IsStroke = false;
        for (var i = 0; i < FadeSteps; i++)
        {
            if (_glows[i].Count == 0) continue;
            var strength = (i + 1f) / FadeSteps;
            using var core = new SKPath();
            using var halo = new SKPath { FillType = SKPathFillType.Winding };
            foreach (var rect in _glows[i])
            {
                if (!IsGlowVisible(rect)) continue;
                core.AddRoundRect(rect, dpi, dpi);
                halo.AddRoundRect(SKRect.Inflate(rect, 3 * dpi, 3 * dpi), 4 * dpi, 4 * dpi);
            }
            paint.Color = EditorTheme.Edited.WithAlpha((byte)(100 * strength));
            canvas.DrawPath(halo, paint);
            paint.Color = EditorTheme.Edited.WithAlpha((byte)(230 * strength));
            canvas.DrawPath(core, paint);
        }
    }

    void DrawSelection(SKCanvas canvas, SKPaint paint, float dpi)
    {
        if (_selected.Count + _selectedLinks.Count == 0) return;
        if (_selected.Count > MaxOutlines)
        {
            // So many outlines would hide the map
            using var area = new SKPath { FillType = SKPathFillType.Winding };
            foreach (var rect in _selected) area.AddRect(SKRect.Inflate(rect, dpi, dpi));
            paint.IsStroke = false;
            paint.Color = EditorTheme.Text.WithAlpha(70);
            canvas.DrawPath(area, paint);
            return;
        }
        using var shape = new SKPath();
        foreach (var rect in _selected) shape.AddRoundRect(SKRect.Inflate(rect, dpi, dpi), 1.5f * dpi, 1.5f * dpi);
        for (var i = 0; i < _selectedLinks.Count; i += 2)
        {
            shape.MoveTo(_selectedLinks[i]);
            shape.LineTo(_selectedLinks[i + 1]);
        }
        paint.IsStroke = true;
        paint.StrokeWidth = 3.5f * dpi;
        paint.Color = EditorTheme.Background;
        canvas.DrawPath(shape, paint);
        paint.StrokeWidth = 1.5f * dpi;
        paint.Color = EditorTheme.Text;
        canvas.DrawPath(shape, paint);
    }

    /// <summary>On top of everything and never dimmed: what's broken should catch the eye, wherever you are.</summary>
    static void DrawAlert(SKCanvas canvas, SKPaint paint, Alert alert, float dpi)
    {
        using var shape = new SKPath();
        var (x, y) = (alert.Position.X, alert.Position.Y);
        if (alert.Severity == MessageSeverity.Warning)
            shape.AddPoly([new(x, y - 4.5f * dpi), new(x + 4.5f * dpi, y + 3.5f * dpi), new(x - 4.5f * dpi, y + 3.5f * dpi)]);
        else
            shape.AddCircle(x, y, 4 * dpi);
        // The outline separates it from what is below
        paint.IsStroke = true;
        paint.StrokeWidth = 2 * dpi;
        paint.Color = EditorTheme.Background;
        canvas.DrawPath(shape, paint);
        paint.IsStroke = false;
        paint.Color = alert.Severity switch
        {
            MessageSeverity.Warning => EditorTheme.Warning,
            MessageSeverity.Error => EditorTheme.Error,
            _ => EditorTheme.RuntimeError,
        };
        canvas.DrawPath(shape, paint);
    }

    void GoTo(System.Drawing.Point location)
    {
        if (_map == null) return;
        var target = _map.ToPatch(new SKPoint(
            Math.Clamp(location.X, 0, _map.Image.Width),
            Math.Clamp(location.Y, 0, _map.Image.Height)));
        _target = new(target.X, target.Y);
        _behind = true;
        if (Stopwatch.GetElapsedTime(_lastPaint) >= s_paintInterval) // more often than that no screen shows it
        {
            Repaint();
            Surface.Update();
        }
        PanIfDue();
    }

    /// <summary>Drawing a large patch takes a while. Spend at most half of the time on it, so that the frame stays fluid.</summary>
    void PanIfDue()
    {
        if (_patch is not { } patch) return;
        var drawTime = 2 * patch.DrawTime;
        if (Stopwatch.GetElapsedTime(_lastPan) >= (drawTime > s_panInterval ? drawTime : s_panInterval)) Pan();
    }

    /// <summary>Moves the patch editor to where the frame is.</summary>
    void Pan()
    {
        if (_target is not { } target) return;
        _target = null;
        _lastPan = Stopwatch.GetTimestamp();
        _panning = true;
        _patch?.CenterOn(target);
        _panning = false;
    }

    /// <summary>Listens to the camera of the given patch only, and lets go of the one before.</summary>
    void Follow(ActivePatch? patch)
    {
        if (_patch is { } old)
        {
            old.View.CameraChanged -= OnViewChanged;
            old.Control.SizeChanged -= OnViewChanged;
        }
        _patch = patch;
        _target = null;
        _source = null;
        _map?.Dispose();
        _map = null;
        _alerts = new();
        _problems.Clear();
        _selected.Clear();
        _selectedLinks.Clear();
        foreach (var glow in _glows) glow.Clear();
        _edits.Pause();
        _heatmap?.Pause();
        LiveSwitch.IsOnMap = false;
        LiveSwitch.Map?.Forget();
        _spotlight?.Pause();
        _problemStops = [];
        _tour?.Show([]);
        if (patch is { } p)
        {
            p.View.CameraChanged += OnViewChanged;
            p.Control.SizeChanged += OnViewChanged;
        }
        Repaint();
    }

    void OnViewChanged(object? sender, EventArgs e)
    {
        if (_panning) return; // the frame is there already
        Repaint();
        if (_updatePosted || !IsHandleCreated || Stopwatch.GetElapsedTime(_lastPaint) < s_panInterval) return;
        _updatePosted = true;
        BeginInvoke(() => { _updatePosted = false; Surface.Update(); });
    }

    void OnThemeChanged(object? sender, EventArgs e) 
    {
        _themeChanged = true;
        _fog?.Forget();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            Follow(null); // closed: hold on to nothing
            _fog?.Save();
        }
        if (_tour != null) _tour.IsListening = Visible;
        _banks.IsListening = Visible;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_links.Map == this) _links.Map = null;
            Styles.Instance.OnStyleChanged -= OnThemeChanged;
            Follow(null);
            _heatmap?.Dispose();
            _spotlight?.Dispose();
            _fog?.Dispose();
            _tour?.Dispose();
            _banks.IsListening = false;
            _tooltip.Dispose();
        }
        base.Dispose(disposing);
    }
}
