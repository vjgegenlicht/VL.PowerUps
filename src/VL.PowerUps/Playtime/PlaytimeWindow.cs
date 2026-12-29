using System.Diagnostics;
using System.Globalization;
using System.Text;
using SkiaSharp;
using Stride.Core.Mathematics;
using VL.HDE;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Playtime;

/// <summary>
/// A month as one bar per day, colored by document, with the documents next to it or below. A click on a day shows its sessions.
/// Reads the names of the backups when it opens and after vvvv made a new one, and holds on to nothing when it is closed.
/// </summary>
public sealed class PlaytimeWindow : PowerUpWindow
{
    const float HeaderHeight = 74, DayHeight = 22, SessionHeight = 34, RowHeight = 22, FooterHeight = 36, DayLabel = 62, HoursLabel = 58;
    static readonly SKTypeface s_bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
    static readonly SKColor[] s_colors = { new(0x2E, 0x96, 0xE6), new(0xE8, 0xA3, 0x17), new(0x2F, 0xAE, 0x66), new(0x9B, 0x5D, 0xE5), new(0xE0, 0x5A, 0x4E), new(0x1F, 0xA8, 0xA8) };
    static readonly CultureInfo s_english = CultureInfo.InvariantCulture;

    enum Action { None, Earlier, Later, Months, Day, Counts, Only, ShowOthers, Break, Copy }
    readonly record struct Target(Action Action, string? Name = null, int Day = 0);
    sealed record Item(string Name, double Hours, SKColor? Color);

    readonly List<(SKRect Area, Target Target)> _targets = new();
    readonly ToolTip _tooltip = new();
    readonly NotWork _notWork = new();
    readonly SKFont _font = new(SKTypeface.Default, 11), _boldFont = new(s_bold, 12), _large = new(s_bold, 20);
    readonly SKPaint _paint = new() { IsAntialias = true };

    Task<List<Round>>? _reading;
    List<Round>? _rounds;
    DateTime _seen; // when vvvv last made a backup
    long _nextLook;

    DateTime _month; // the first day of it
    List<DateTime> _months = new();
    ILookup<DateTime, Session> _days = Enumerable.Empty<Session>().ToLookup(s => s.From.Date);
    List<Item> _items = new(), _others = new();
    Dictionary<string, SKColor> _colors = new();
    readonly HashSet<string> _faded = new(); // just decided that they don't count: they stay in place, until another month is shown
    int _firstHour, _lastHour = 24;

    int _openDay;
    string? _only; // the one document to look at
    bool _showsOthers, _isCopied;
    int _pause = (int)Options.Breaks.Number;
    Target _hovered;
    string? _hint;
    float _scroll, _sideScroll, _sideFrom = float.MaxValue;

    public PlaytimeWindow(WindowContext context, Int2 size) : base(context, "Playtime", size)
    {
        Surface.MouseMove += (_, e) => Hover(TargetAt(e.Location));
        Surface.MouseLeave += (_, _) => Hover(default);
        Surface.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Run(TargetAt(e.Location), e.Location);
            else if (e.Button == MouseButtons.Right) ShowMenu(TargetAt(e.Location), e.Location);
        };
        Surface.MouseWheel += (_, e) =>
        {
            var by = -e.Delta / 120f * 3 * DayHeight;
            if (e.X >= _sideFrom) _sideScroll += by;
            else _scroll += by;
            Repaint();
        };
        VL.Core.Viewer.Styles.Instance.OnStyleChanged += OnThemeChanged;
    }

    public override void Tick()
    {
        if (_reading is { IsCompleted: true } done)
        {
            _reading = null;
            var isFirst = _rounds == null;
            _rounds = done.IsCompletedSuccessfully ? done.Result : _rounds ?? new();
            _months = _rounds.Select(r => new DateTime(r.Time.Year, r.Time.Month, 1)).Distinct().ToList();
            if (isFirst && _months.Count > 0 && !_months.Contains(_month)) _month = _months[^1];
            Count();
            return;
        }
        var now = Stopwatch.GetTimestamp();
        if (_reading != null || now < _nextLook) return;
        _nextLook = now + 5 * Stopwatch.Frequency;
        var folders = Worktime.Folders.ToList();
        var latest = folders.SelectMany(f => new[] { f, Path.Combine(f, DateTime.Now.ToString("yyyy-MM-dd")) }).Where(Directory.Exists).Select(Directory.GetLastWriteTimeUtc).DefaultIfEmpty().Max();
        if (_rounds != null && latest == _seen) return;
        _seen = latest;
        _reading = Task.Run(() => Worktime.Read(folders));
    }

    /// <summary>The month anew, after something changed that matters for the hours.</summary>
    void Count()
    {
        Repaint();
        _isCopied = false;
        if (_rounds == null) return;
        var end = _month.AddMonths(1);
        // A little of the days around it, for work across midnight
        var rounds = _rounds.Where(r => r.Time >= _month.AddDays(-1) && r.Time < end.AddDays(1)).ToList();
        var sessions = InMonth(_notWork.Counts);
        _days = sessions.ToLookup(s => s.From.Date);

        var hours = Hours(sessions.SelectMany(s => s.Stretches));
        var (places, colors) = (_items.Select((item, i) => (item.Name, i)).ToDictionary(p => p.Name, p => p.i), _colors);
        _items = hours.OrderByDescending(h => h.Value).Select((h, i) => new Item(h.Key, h.Value, _faded.Count == 0 ? i < s_colors.Length ? s_colors[i] : null : colors.TryGetValue(h.Key, out var color) ? color : null)).ToList();
        _colors = _items.Where(i => i.Color != null).ToDictionary(i => i.Name, i => i.Color!.Value);
        // For the others: what it would be if only those counted
        _others = Hours(InMonth(n => !_notWork.Counts(n)).SelectMany(s => s.Stretches)).OrderByDescending(h => h.Value).Select(h => new Item(h.Key, h.Value, null)).ToList();
        _faded.IntersectWith(_others.Select(o => o.Name));
        if (_faded.Count > 0)
        {
            _items = _items.Concat(_others.Where(o => _faded.Contains(o.Name))).OrderBy(i => places.GetValueOrDefault(i.Name, int.MaxValue)).ToList();
            _others.RemoveAll(o => _faded.Contains(o.Name));
        }
        if (_only != null && !hours.ContainsKey(_only)) _only = null;
        if (_openDay > 0 && !_days.Contains(_month.AddDays(_openDay - 1))) _openDay = 0;
        _firstHour = sessions.Count == 0 ? 0 : sessions.Min(s => s.From.Hour);
        _lastHour = sessions.Count == 0 ? 24 : Math.Max(_firstHour + 1, sessions.Max(s => (int)Math.Ceiling((s.To - s.From.Date).TotalHours)));

        List<Session> InMonth(Func<string, bool> counts) => Worktime.Sessions(rounds, counts, TimeSpan.FromMinutes(_pause)).Where(s => s.From >= _month && s.From < end).ToList();

        static Dictionary<string, double> Hours(IEnumerable<Stretch> stretches)
        {
            var hours = new Dictionary<string, double>();
            foreach (var stretch in stretches)
                foreach (var name in stretch.Names)
                    hours[name] = hours.GetValueOrDefault(name) + stretch.HoursOf(name);
            return hours;
        }
    }

    Target TargetAt(System.Drawing.Point point)
    {
        for (var i = _targets.Count - 1; i >= 0; i--)
            if (_targets[i].Area.Contains(point.X, point.Y)) return _targets[i].Target;
        return default;
    }

    protected override IEnumerable<ClickPlace> ClickPlaces => _targets.Select(t => new ClickPlace(t.Area, t.Target));
    protected override void PointAt(object? target) => Hover(target is Target place ? place : default);
    protected override void Press(object target, System.Drawing.Point at) => Run((Target)target, at);
    protected override void OpenMenu(object? target, System.Drawing.Point at) => ShowMenu(target is Target place ? place : default, at);
    protected override string? Hint => _hint;
    protected override void ScrollBy(SKPoint at, float by)
    {
        by *= 96f / DeviceDpi;
        if (at.X >= _sideFrom) _sideScroll += by;
        else _scroll += by;
        Repaint();
    }

    void Hover(Target target)
    {
        if (target == _hovered) return;
        _hovered = target;
        Surface.Cursor = target.Action == Action.None ? Cursors.Default : Cursors.Hand;
        var hint = target.Action switch
        {
            Action.Counts => _notWork.Counts(target.Name!) ? "Counts as work" : "Doesn't count as work",
            Action.Only => $"{target.Name}\nClick to see only this one, right-click for more",
            Action.Break => "How long nothing may be saved within a session",
            Action.Copy => "Copies one line for each session: date, from, to, hours, documents.\nPaste it into a spreadsheet.",
            _ => null,
        };
        if (hint != _hint) _tooltip.SetToolTip(Surface, _hint = hint);
        Repaint();
    }

    void Run(Target target, System.Drawing.Point location)
    {
        switch (target.Action)
        {
            case Action.Earlier or Action.Later:
                var next = target.Action == Action.Earlier ? _months.FindLast(m => m < _month) : _months.Find(m => m > _month);
                if (next == default) return;
                Show(next);
                break;
            case Action.Months: ShowMonths(); break;
            case Action.Day: _openDay = _openDay == target.Day ? 0 : target.Day; break;
            case Action.Counts:
                var isWork = !_notWork.Counts(target.Name!);
                if (isWork) _faded.Remove(target.Name!);
                else _faded.Add(target.Name!);
                _notWork.Set(target.Name!, isWork);
                Count();
                break;
            case Action.Only:
                _only = _only == target.Name || !_notWork.Counts(target.Name!) ? null : target.Name;
                _isCopied = false;
                break;
            case Action.ShowOthers: _showsOthers = !_showsOthers; break;
            case Action.Break: ShowBreaks(location); break;
            case Action.Copy: Copy(); break;
            default: return;
        }
        Repaint();
    }

    void Show(DateTime month)
    {
        _month = month;
        _openDay = 0;
        _scroll = _sideScroll = 0;
        _faded.Clear();
        Count();
    }

    /// <summary>All months with work in them, the latest first.</summary>
    void ShowMonths()
    {
        var menu = new ContextMenuStrip { MaximumSize = new Size(0, LogicalToDeviceUnits(420)) };
        var withWork = _rounds!.Where(r => r.Names.Any(_notWork.Counts)).Select(r => new DateTime(r.Time.Year, r.Time.Month, 1)).ToHashSet();
        withWork.Add(_month);
        foreach (var month in withWork.OrderDescending())
            menu.Items.Add(new ToolStripMenuItem(month.ToString("MMMM yyyy", s_english), null, (_, _) => Show(month)) { Checked = month == _month });
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Surface, new System.Drawing.Point(LogicalToDeviceUnits(56), LogicalToDeviceUnits(32)));
    }

    void ShowBreaks(System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([.. Breaks()]);
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Surface, location);
    }

    IEnumerable<ToolStripItem> Breaks() => Options.Breaks.Choices.Select(c => new ToolStripMenuItem(c.Text, null, (_, _) => Options.Breaks.Set(c.Value)) { Checked = c.Value == Options.Breaks.Value });

    public override void OnOptionsChanged()
    {
        if (_pause == (int)Options.Breaks.Number) return;
        _pause = (int)Options.Breaks.Number;
        Count();
    }

    void ShowMenu(Target target, System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        if (target.Name is { } name)
        {
            var counts = _notWork.Counts(name);
            Add(counts ? $"\"{name}\" isn't work" : $"\"{name}\" is work", () => _notWork.Set(name, !counts));
            if (NotWork.StartOf(name) is { } start && !_notWork.Groups.Contains(start + "*"))
                Add($"Nothing that starts with \"{start.TrimEnd()}\" is work", () => _notWork.SetGroup(start, false));
            menu.Items.Add(new ToolStripSeparator());
        }
        foreach (var group in _notWork.Groups.ToList())
            Add($"Count \"{group[..^1].TrimEnd()}\u2026\" again", () => _notWork.SetGroup(group[..^1], true));
        if (_notWork.Groups.Any()) menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Copy as table", null, (_, _) => { Copy(); Repaint(); }));
        menu.Items.Add(new ToolStripMenuItem("Breaks: more than", null, [.. Breaks()]));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(this, PowerUpInfo.Playtime));
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Surface, location);

        void Add(string text, System.Action action) => menu.Items.Add(new ToolStripMenuItem(text.Replace("&", "&&"), null, (_, _) =>
        {
            action();
            Count();
        }));
    }

    IEnumerable<Session> ShownSessions => _days.SelectMany(d => d).Where(s => _only == null || s.HoursOf(_only) > 0);

    /// <summary>As a spreadsheet wants it: with tabs in between, and the numbers as in the settings of Windows.</summary>
    string Table()
    {
        var text = new StringBuilder("Date\tFrom\tTo\tHours\tDocuments\r\n");
        foreach (var session in ShownSessions.OrderBy(s => s.From))
            text.Append($"{session.From:yyyy-MM-dd}\t{session.From:HH:mm}\t{Clock(session.To, session.From)}\t").Append(session.HoursOf(_only).ToString("0.00", CultureInfo.CurrentCulture))
                .Append('\t').Append(_only ?? NamesIn(session)).Append("\r\n");
        return text.ToString();
    }

    void Copy()
    {
        try
        {
            Clipboard.SetText(Table());
            _isCopied = true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program is using the clipboard, a second click will do
        }
    }

    static string Clock(DateTime time, DateTime from) => time.Date > from.Date ? "24:00" : time.ToString("HH:mm", s_english);
    /// <summary>What took most of the time comes first.</summary>
    static string NamesIn(Session session) => string.Join(", ", session.Stretches.SelectMany(s => s.Names).Distinct().OrderByDescending(session.HoursOf));
    static string Duration(double hours) => hours < 0.995 ? $"{Math.Round(hours * 60)} min" : string.Create(s_english, $"{hours:0.0} h");

    protected override void Render(CallerInfo caller)
    {
        var canvas = caller.Canvas;
        var dpi = DeviceDpi / 96f;
        var (width, height) = (Surface.ClientSize.Width / dpi, Surface.ClientSize.Height / dpi);
        canvas.Clear(EditorTheme.Background);
        canvas.Save();
        canvas.Scale(dpi);
        _targets.Clear();
        var text = EditorTheme.Text;
        SKRect clip = new(0, 0, width, height);

        if (_rounds == null || _months.Count == 0)
        {
            Text(_rounds == null ? "Reading the backups\u2026" : "vvvv hasn't made any backups yet", 12, 26, _font, 160, width - 24);
            canvas.Restore();
            return;
        }

        // The month and its sum
        Arrow(SKRect.Create(8, 8, 22, 24), new Target(Action.Earlier), -1, _months[0] < _month);
        Arrow(SKRect.Create(30, 8, 22, 24), new Target(Action.Later), 1, _months[^1] > _month);
        // A low window has the sum next to the month
        var isFlat = height < 240;
        var header = isFlat ? 36 : HeaderHeight;
        var month = Fit.First(t => Measure(t, _boldFont), width - (isFlat ? 120 : 70), _month.ToString("MMMM yyyy", s_english), _month.ToString("MMM yyyy", s_english), _month.ToString("MMM", s_english));
        var months = new Target(Action.Months);
        var monthWidth = Measure(month, _boldFont);
        if (_months.Count > 1) AddTarget(SKRect.Create(56, 8, monthWidth + 22, 24), months);
        Text(month, 60, 26, _boldFont, 255, width - 70);
        if (_months.Count > 1)
        {
            // A small triangle: there is a list
            using var triangle = new SKPath();
            triangle.AddPoly([new(66 + monthWidth, 19), new(74 + monthWidth, 19), new(70 + monthWidth, 24)]);
            _paint.IsStroke = false;
            _paint.Color = text.WithAlpha((byte)(_hovered == months ? 255 : 130));
            canvas.DrawPath(triangle, _paint);
        }
        var total = ShownSessions.Sum(s => s.HoursOf(_only));
        var dayCount = ShownSessions.Select(s => s.From.Date).Distinct().Count();
        var days = dayCount == 1 ? "on 1 day" : $"on {dayCount} days";
        if (isFlat)
        {
            var from = 60 + monthWidth + 26;
            var sum = Fit.First(t => Measure(t, _font), width - 12 - from, $"about {Duration(total)} {days}", "about " + Duration(total), Duration(total));
            Text(sum, Math.Max(from, width - 12 - Measure(sum, _font)), 26, _font, 220, width - 12 - from);
        }
        else
        {
            var sum = Fit.First(t => Measure(t, _large), width - 24, "about " + Duration(total), Duration(total));
            Text(sum, 12, 58, _large, 255, width - 24);
            var space = width - 32 - Measure(sum, _large);
            if (_only != null) days += $", only {_only}";
            if (space >= Math.Min(60, Measure(days, _font))) Text(days, 20 + Measure(sum, _large), 58, _font, 180, space);
        }

        var isWide = width >= 620;
        var hasFooter = height >= 150; // otherwise it's all in the menu
        var bottom = height - (hasFooter ? FooterHeight : 0);
        var chart = new SKRect(0, header, isWide ? width - Math.Clamp(width * 0.3f, 270, 380) : width, bottom);
        _sideFrom = isWide ? chart.Right * dpi : float.MaxValue;
        Column(chart, ref _scroll, top =>
        {
            top = DrawDays(top);
            return isWide ? top : DrawDocuments(top + 14, chart);
        });
        if (isWide)
        {
            var side = new SKRect(chart.Right, header, width, bottom);
            Column(side, ref _sideScroll, top => DrawDocuments(top, side));
        }

        if (!hasFooter)
        {
            canvas.Restore();
            return;
        }
        Line(0, bottom, width, 40);
        var copy = _isCopied ? "Copied" : width < 210 ? "Copy" : "Copy as table";
        var copyArea = SKRect.Create(width - 24 - Measure(copy, _font), bottom + 7, Measure(copy, _font) + 16, 22);
        Button(copyArea, new Target(Action.Copy), copy);
        var isBreakHovered = _hovered.Action == Action.Break;
        AddTarget(new SKRect(8, bottom + 6, copyArea.Left - 8, bottom + 30), new Target(Action.Break));
        Text(Fit.First(t => Measure(t, _font), copyArea.Left - 20, $"Breaks: more than {_pause} min", $"Breaks > {_pause} min", $"> {_pause} min"), 12, bottom + 22, _font, (byte)(isBreakHovered ? 255 : 160), copyArea.Left - 20);
        canvas.Restore();

        float Column(SKRect area, ref float scroll, Func<float, float> draw)
        {
            clip = area;
            Scrolled.Add(new SKRect(area.Left * dpi, area.Top * dpi, area.Right * dpi, area.Bottom * dpi));
            canvas.Save();
            canvas.ClipRect(area);
            var contentEnd = draw(area.Top - scroll);
            canvas.Restore();
            Fit.Bar(canvas, _paint, area, scroll, contentEnd + scroll - area.Top);
            clip = new(0, 0, width, height);
            var limit = Math.Max(0, contentEnd + scroll - area.Bottom);
            if (scroll < 0 || scroll > limit)
            {
                scroll = Math.Clamp(scroll, 0, limit);
                Repaint();
            }
            return contentEnd;
        }

        float DrawDays(float top)
        {
            // Without space for three columns the bar goes below
            var isStacked = chart.Width < 200;
            var (dayLabel, hoursLabel) = chart.Width < 280 ? (42, 46) : (DayLabel, HoursLabel);
            var (left, right) = isStacked ? (12, chart.Right - 12) : (dayLabel + 12, chart.Right - hoursLabel - 12);
            var (dayHeight, barTop) = isStacked ? (34, 20) : (DayHeight, 6f);
            float X(double hour) => (float)(left + (hour - _firstHour) / (_lastHour - _firstHour) * (right - left));
            var step = (right - left) / (_lastHour - _firstHour) is var perHour && perHour >= 26 ? 1 : perHour >= 13 ? 2 : perHour >= 8 ? 3 : perHour >= 4 ? 6 : 12;
            for (var hour = _firstHour; hour <= _lastHour; hour++)
                if (hour % step == 0) Text(hour.ToString(s_english), X(hour) - Measure(hour.ToString(s_english), _font) / 2, top + 11, _font, 130, 30);
            top += 18;
            if (!_days.Any()) Text("Nothing that counts as work", 12, top + 16, _font, 160, chart.Width - 24);

            var week = -1;
            foreach (var day in _days.OrderBy(d => d.Key))
            {
                var thisWeek = ISOWeek.GetWeekOfYear(day.Key);
                if (week >= 0 && week != thisWeek)
                {
                    Line(12, top + 2, chart.Right - 12, 30);
                    top += 5;
                }
                week = thisWeek;
                var number = day.Key.Day;
                var isOpen = number == _openDay;
                var openHeight = isOpen ? day.Count() * SessionHeight + 6 : 0;
                if (top + dayHeight + openHeight > clip.Top && top < clip.Bottom)
                {
                    var target = new Target(Action.Day, null, number);
                    var area = SKRect.Create(0, top, chart.Right, dayHeight);
                    AddTarget(area, target);
                    if (isOpen || _hovered == target) Fill(new SKRect(0, top, chart.Right, top + dayHeight + openHeight), text.WithAlpha((byte)(isOpen ? 22 : 14)), 0);
                    var isWeekend = day.Key.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                    Text(day.Key.ToString("ddd d", s_english), 12, top + 15, _font, (byte)(isWeekend ? 150 : 255), dayLabel);
                    Fill(new SKRect(left, top + barTop, right, top + dayHeight - 6), text.WithAlpha(20), 3);
                    foreach (var session in day)
                        foreach (var stretch in session.Stretches) DrawStretch(stretch, day.Key, top);
                    var hours = day.Sum(s => s.HoursOf(_only));
                    var label = hours > 0 ? Duration(hours) : "";
                    Text(label, chart.Right - 12 - Measure(label, _font), top + 15, _font, 255, hoursLabel + 4);
                }
                top += dayHeight;
                if (!isOpen) continue;
                foreach (var session in day)
                {
                    var times = $"{session.From:HH:mm} \u2013 {Clock(session.To, session.From)}";
                    var hours = session.HoursOf(_only);
                    Text(times, left, top + 13, _boldFont, (byte)(hours > 0 ? 255 : 110), chart.Right - left - 12);
                    if (hours > 0 && left + 92 + Measure(Duration(hours), _font) < chart.Right - 6) Text(Duration(hours), left + 92, top + 13, _font, 220, 80);
                    Text(NamesIn(session), left, top + 27, _font, (byte)(hours > 0 ? 190 : 90), chart.Right - left - 12);
                    top += SessionHeight;
                }
                top += 6;
            }
            return top;

            void DrawStretch(Stretch stretch, DateTime day, float at)
            {
                // Of several documents the one that took most of the month gives the color, so the picture stays calm
                var name = _only != null && stretch.Names.Contains(_only) ? _only : _items.Find(i => stretch.Names.Contains(i.Name))?.Name;
                var color = name != null && _colors.TryGetValue(name, out var known) ? known : Blend(text, EditorTheme.Background, 0.45f);
                if (_only != null && name != _only) color = text.WithAlpha(40);
                var (from, to) = (X((stretch.From - day).TotalHours), X((stretch.To - day).TotalHours));
                _paint.IsAntialias = false; // no seams between neighbors
                Fill(new SKRect(from, at + barTop, Math.Max(from + 1.5f, to), at + dayHeight - 6), color, 0);
                _paint.IsAntialias = true;
            }
        }

        float DrawDocuments(float top, SKRect area)
        {
            foreach (var item in _items) DrawItem(item, !_faded.Contains(item.Name));
            if (_others.Count == 0) return top;
            var target = new Target(Action.ShowOthers);
            AddTarget(new SKRect(area.Left, top, area.Right, top + 24), target);
            Text(_showsOthers ? "Hide what doesn't count" : _others.Count == 1 ? "1 more doesn't count. Show" : $"{_others.Count} more don't count. Show", area.Left + 12, top + 16, _font, (byte)(_hovered == target ? 255 : 150), area.Width - 24);
            top += 24;
            if (_showsOthers)
                foreach (var item in _others) DrawItem(item, false);
            return top;

            void DrawItem(Item item, bool counts)
            {
                var row = SKRect.Create(area.Left, top, area.Width, RowHeight);
                top += RowHeight;
                if (row.Bottom < clip.Top || row.Top > clip.Bottom) return;
                var (only, tick) = (new Target(Action.Only, item.Name), new Target(Action.Counts, item.Name));
                AddTarget(row, counts ? only : tick);
                AddTarget(SKRect.Create(row.Left, row.Top, 32, RowHeight), tick);
                if (_hovered.Name == item.Name || _only == item.Name) Fill(row, text.WithAlpha((byte)(_only == item.Name ? 34 : 14)), 0);
                var box = SKRect.Create(row.Left + 12, row.Top + 4.5f, 13, 13);
                if (counts)
                {
                    Fill(box, item.Color ?? Blend(text, EditorTheme.Background, 0.45f), 3);
                    canvas.Save();
                    canvas.Translate(box.Left, box.Top);
                    _paint.IsStroke = true;
                    _paint.StrokeWidth = 1.8f;
                    _paint.Color = EditorTheme.Background;
                    canvas.DrawLine(3, 7, 5.6f, 9.6f, _paint);
                    canvas.DrawLine(5.6f, 9.6f, 10, 3.8f, _paint);
                    canvas.Restore();
                }
                else
                {
                    _paint.IsStroke = true;
                    _paint.StrokeWidth = 1;
                    _paint.Color = text.WithAlpha(120);
                    canvas.DrawRoundRect(box, 3, 3, _paint);
                }
                var hours = Duration(item.Hours);
                var hoursWidth = Measure(hours, _font);
                var alpha = (byte)(!counts || _only != null && _only != item.Name ? 130 : 255);
                Text(item.Name, row.Left + 33, row.Top + 15, _font, alpha, row.Width - 33 - hoursWidth - 24);
                Text(hours, row.Right - 12 - hoursWidth, row.Top + 15, _font, alpha, hoursWidth + 2);
            }
        }

        void Arrow(SKRect area, Target target, int direction, bool isEnabled)
        {
            if (isEnabled) AddTarget(area, target);
            _paint.IsStroke = true;
            _paint.StrokeWidth = 2;
            _paint.Color = text.WithAlpha((byte)(!isEnabled ? 50 : _hovered == target ? 255 : 170));
            var x = area.MidX + direction * 2.5f;
            canvas.DrawLine(x - direction * 5, area.MidY - 5, x, area.MidY, _paint);
            canvas.DrawLine(x, area.MidY, x - direction * 5, area.MidY + 5, _paint);
        }

        void Button(SKRect area, Target target, string label)
        {
            AddTarget(area, target);
            var isHovered = _hovered == target;
            Fill(area, isHovered ? text : EditorTheme.Background, 5);
            _paint.IsStroke = true;
            _paint.StrokeWidth = 1;
            _paint.Color = text.WithAlpha((byte)(isHovered ? 255 : 110));
            canvas.DrawRoundRect(area, 5, 5, _paint);
            Draw(label, area.MidX - Measure(label, _font) / 2, area.MidY + 4, _font, isHovered ? EditorTheme.Background : text);
        }

        void AddTarget(SKRect area, Target target)
        {
            area.Intersect(clip);
            if (area.Width > 0 && area.Height > 0) _targets.Add((new SKRect(area.Left * dpi, area.Top * dpi, area.Right * dpi, area.Bottom * dpi), target));
        }

        void Fill(SKRect area, SKColor color, float radius)
        {
            _paint.IsStroke = false;
            _paint.Color = color;
            canvas.DrawRoundRect(area, radius, radius, _paint);
        }

        void Line(float from, float y, float to, byte alpha) => Fill(new SKRect(from, y, to, y + 1), text.WithAlpha(alpha), 0);

        void Text(string value, float x, float y, SKFont font, byte alpha, float available)
        {
            if (Measure(value, font) > available) value = value[..(int)_paint.BreakText(value, Math.Max(0, available - _paint.MeasureText("\u2026")))] + "\u2026";
            Draw(value, x, y, font, text.WithAlpha(alpha));
        }

        void Draw(string value, float x, float y, SKFont font, SKColor color)
        {
            _paint.IsStroke = false;
            _paint.Color = color;
            canvas.DrawText(value, x, y, font, _paint);
        }

        float Measure(string value, SKFont font)
        {
            _paint.Typeface = font.Typeface;
            _paint.TextSize = font.Size;
            return _paint.MeasureText(value);
        }

        static SKColor Blend(SKColor a, SKColor b, float amount) => new(
            (byte)(a.Red + (b.Red - a.Red) * amount), (byte)(a.Green + (b.Green - a.Green) * amount), (byte)(a.Blue + (b.Blue - a.Blue) * amount));
    }

    void OnThemeChanged(object? sender, EventArgs e) => Repaint();

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        _reading = null;
        _rounds = null; // closed: hold on to nothing
        _month = default;
        _days = Enumerable.Empty<Session>().ToLookup(s => s.From.Date);
        _items = new();
        _others = new();
        _openDay = 0;
        _only = null;
        _faded.Clear();
        _isCopied = false;
        _scroll = _sideScroll = 0;
        _nextLook = 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VL.Core.Viewer.Styles.Instance.OnStyleChanged -= OnThemeChanged;
            _tooltip.Dispose();
            _paint.Dispose();
            _font.Dispose();
            _boldFont.Dispose();
            _large.Dispose();
        }
        base.Dispose(disposing);
    }
}
