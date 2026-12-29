using System.Globalization;
using SkiaSharp;
using Stride.Core.Mathematics;
using VL.HDE;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.HighScore;

/// <summary>Everything in one panel: the score of today, the sums, and the achievements next to them or below.</summary>
public sealed class HighScoreWindow : PowerUpWindow
{
    const float RowHeight = 20, TileWidth = 82, TileHeight = 88;
    const string SeenSetting = "HighScore.Seen";
    static readonly CultureInfo s_english = CultureInfo.InvariantCulture;

    // In meters
    static readonly (double Length, string Name)[]
        s_ways = [(105, "football pitches"), (400, "laps of a running track"), (2737, "Golden Gate Bridges"), (9800, "Central Park loops"), (42195, "marathons"), (343_000, "trips from Paris to London"), (3_474_000, "moon diameters"), (40_075_000, "times around the world")],
        s_heights = [(56, "Towers of Pisa"), (330, "Eiffel Towers"), (828, "Burj Khalifas"), (3776, "Mount Fujis"), (8849, "Mount Everests"), (100_000, "times to the edge of space")],
        s_cables = [(1.8, "vvvv users in a row"), (30, "blue whales"), (105, "football pitches"), (400, "laps of a running track"), (2737, "Golden Gate Bridges")];

    readonly record struct Target(string? Hint);

    readonly Counter _counter;
    readonly Sheet<Target> _sheet = new();
    readonly ToolTip _tooltip = new();
    Scores _scores = new();
    int _version = -1;
    string _day = "";
    long _nextLook;
    Target _hovered;
    float _scroll, _sideScroll, _sideFrom = float.MaxValue;
    HashSet<string> _seen = (Settings.Get(SeenSetting) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    internal HighScoreWindow(WindowContext context, Int2 size, Counter counter) : base(context, "High Score", size)
    {
        _counter = counter;
        Surface.MouseMove += (_, e) => Hover(_sheet.TargetAt(e.Location));
        Surface.MouseLeave += (_, _) => Hover(default);
        Surface.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) ShowMenu(e.Location); };
        Surface.MouseWheel += (_, e) =>
        {
            var by = -e.Delta / 120f * 3 * RowHeight;
            if (e.X >= _sideFrom) _sideScroll += by;
            else _scroll += by;
            Repaint();
        };
        VL.Core.Viewer.Styles.Instance.OnStyleChanged += OnThemeChanged;
    }

    public override void Tick()
    {
        var now = Environment.TickCount64;
        if (now < _nextLook) return;
        _nextLook = now + 1000;
        var day = Scores.DayOf(DateTime.Now);
        if (_version == _counter.Version && day == _day) return;
        (_version, _day) = (_counter.Version, day);
        _scores = _counter.All;
        Repaint();
    }

    protected override IEnumerable<ClickPlace> ClickPlaces => _sheet.Targets.Select(t => new ClickPlace(t.Area, t.Target));
    protected override void PointAt(object? target) => Hover(target is Target place ? place : default);
    protected override void OpenMenu(object? target, System.Drawing.Point at) => ShowMenu(at);
    protected override string? Hint => _hovered.Hint;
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
        _tooltip.SetToolTip(Surface, target.Hint);
    }

    void ShowMenu(System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Count", null, (_, _) =>
        {
            Options.Counting.Set(!Counter.IsOn);
            _nextLook = 0;
        }) { Checked = Counter.IsOn });
        menu.Items.Add("Start over\u2026", null, (_, _) =>
        {
            if (MessageBox.Show(this, "All sums, records and achievements get deleted. This can't be undone.", "High Score", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            _counter.StartOver();
            _seen.Clear();
            Settings.Set(SeenSetting, "");
            _nextLook = 0;
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(this, PowerUpInfo.HighScore));
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Surface, location);
    }

    static string Number(double value) => Math.Round(value).ToString("#,0", s_english);

    static string Distance(double millimeters) => millimeters switch
    {
        0 => "0 m",
        < 995 => string.Create(s_english, $"{millimeters / 10:0} cm"),
        < 99_950 => string.Create(s_english, $"{millimeters / 1000:0.0} m"),
        < 999_500 => string.Create(s_english, $"{millimeters / 1000:0} m"),
        _ => string.Create(s_english, $"{millimeters / 1_000_000:#,0.0} km"),
    };

    /// <summary>Something one can picture: "3.1 Eiffel Towers".</summary>
    static string Compare(double millimeters, (double Length, string Name)[] things)
    {
        var meters = millimeters / 1000;
        var (length, name) = Array.FindLast(things, t => t.Length <= meters) is { Name: not null } found ? found : things[0];
        var times = meters / length;
        return times < 0.05 ? "" : times.ToString(times < 10 ? "0.0" : "#,0", s_english) + " " + name;
    }

    static string DayName(string day) => DateTime.TryParse(day, s_english, out var date) ? date.ToString("d MMM", s_english) : day;

    protected override void Render(CallerInfo caller)
    {
        var dpi = DeviceDpi / 96f;
        var (width, height) = (Surface.ClientSize.Width / dpi, Surface.ClientSize.Height / dpi);
        _sheet.Begin(caller.Canvas, dpi, new SKRect(0, 0, width, height));
        var isWide = width >= 500;
        var split = isWide ? Math.Clamp(width * 0.5f, 270, 330) : width;
        _sideFrom = isWide ? split * dpi : float.MaxValue;
        Scrolled.Add(_sheet.Scaled(new SKRect(0, 0, split, height)));
        if (isWide) Scrolled.Add(_sheet.Scaled(new SKRect(split, 0, width, height)));
        var again = _sheet.Scroll(new SKRect(0, 0, split, height), ref _scroll, top =>
        {
            top = DrawNumbers(top, split);
            return isWide ? top : DrawAchievements(top + 10, 0, width);
        });
        if (isWide) again |= _sheet.Scroll(new SKRect(split, 0, width, height), ref _sideScroll, top => DrawAchievements(top + 12, split, width));
        if (again) Repaint();
    }

    float DrawNumbers(float top, float width)
    {
        var (s, all) = (_sheet, _scores);
        // Without space for three columns the numbers go below their names
        var isStacked = width < 200;
        var numberWidth = width < 300 ? 62 : 84;
        var inner = width - 28;
        var today = all.PointsOf(_day);
        var points = Number(today);
        s.Text(points, 14, top + 36, s.Large);
        s.Text(Fit.First(t => s.Measure(t, s.Font), width - 32 - s.Measure(points, s.Large), today == 1 ? "point today" : "points today", "today"), 22 + s.Measure(points, s.Large), top + 36, s.Font, 190, width - 32 - s.Measure(points, s.Large));
        var (bestDay, best) = all.Days.Keys.Select(d => (d, all.PointsOf(d))).OrderByDescending(d => d.Item2).FirstOrDefault();
        var record = !Counter.IsOn ? "Not counting" : best == 0 ? "Go and place a node" : bestDay == _day ? "This is your best day!" : $"Best day: {Number(best)}, {DayName(bestDay)}";
        s.Text(record, 14, top + 54, s.Font, 190, width - 28);
        s.AddTarget(new SKRect(0, top + 14, width, top + 60), new Target("10 points for each node, 5 for each link, 1 for any other edit"));
        top += 78;

        s.TextRight("Today", isStacked ? 14 + s.Measure("Today", s.Font) : width - 14 - numberWidth, top, s.Font, 130);
        s.TextRight("All time", width - 14, top, s.Font, 130);
        top += 6;
        Way("Mouse", Stat.Mouse, s_ways, "On the screen, within vvvv");
        Way("Scrolling", Stat.Scroll, s_heights, "As far as a page would move");
        Way("Panning", Stat.Pan, s_ways, "How far your patches moved on the screen");
        Way("Links", Stat.LinkLength, s_cables, "All links you drew, end to end, as they were when you drew them");
        Line();
        Count("Nodes placed", Stat.Nodes);
        Count("Nodes deleted", Stat.Deleted);
        Count("Links drawn", Stat.Links);
        Count("Pads and IO boxes", Stat.Pads);
        Count("Undos", Stat.Undos);
        Line();
        Count("Deleted, then missed", Stat.BroughtBack, "Nodes that undo brought back");
        Count("Browsed for nothing", Stat.Hesitations, "Opened the node browser and closed it without choosing");
        Pair("Edits without a new error", Number(_counter.Flawless), Number(all.Of(Best.Flawless)), "In a row: now, and the most ever");
        Fact("Longest link", all.Bests.TryGetValue(Best.Link, out var link) ? Distance(link.Value) + string.Create(s_english, $", {link.Value / (1920 * 25.4 / 96):0.0} screens") : null);
        Fact("Can't leave it alone", all.Bests.TryGetValue(Best.Moves, out var moves) && moves.Value > 1 ? $"{moves.Name}, moved {Number(moves.Value)} times" : null, "The node you moved most often in one go of vvvv");
        Fact("Favorite node", Top(all.Placed));
        Fact("Deleted most", Top(all.Deleted));
        return top + 8;

        static string? Top(Dictionary<string, int> names) => names.Count == 0 ? null : names.MaxBy(n => n.Value) is var top ? $"{top.Key}, {Number(top.Value)} times" : null;

        void Way(string label, Stat stat, (double, string)[] things, string hint)
        {
            Pair(label, Distance(all.Of(_day, stat)), Distance(all.Total(stat)), hint);
            if (Compare(all.Total(stat), things) is not { Length: > 0 } comparison) return;
            s.TextRight(comparison, width - 14, top + 9, s.Font, 130, inner);
            top += 15;
        }

        void Count(string label, Stat stat, string? hint = null) => Pair(label, Number(all.Of(_day, stat)), Number(all.Total(stat)), hint);

        void Pair(string label, string now, string total, string? hint)
        {
            var from = top;
            if (isStacked)
            {
                s.Text(label, 14, top + 14, s.Font, 150, inner);
                top += 15;
                s.Text(now, 14, top + 14, s.Font);
            }
            else
            {
                var right = width - 14 - Math.Max(numberWidth, s.Measure(total, s.Bold) + 10);
                s.Text(label, 14, top + 14, s.Font, 220, right - s.Measure(now, s.Font) - 8 - 14);
                s.TextRight(now, right, top + 14, s.Font);
            }
            s.TextRight(total, width - 14, top + 14, s.Bold);
            top += RowHeight;
            if (hint != null) s.AddTarget(new SKRect(0, from, width, top), new Target(hint));
        }

        void Fact(string label, string? fact, string? hint = null)
        {
            if (fact == null) return;
            var from = top;
            var isBelow = s.Measure(label, s.Font) + 12 + s.Measure(fact, s.Bold) > inner;
            s.Text(label, 14, top + 14, s.Font, (byte)(isBelow ? 150 : 220), inner);
            if (isBelow) top += 15;
            s.TextRight(fact, width - 14, top + 14, s.Bold, available: inner);
            top += RowHeight;
            if (hint != null) s.AddTarget(new SKRect(0, from, width, top), new Target(hint));
        }

        void Line()
        {
            s.Fill(SKRect.Create(14, top + 5, width - 28, 1), s.Ink.WithAlpha(35));
            top += 11;
        }
    }

    float DrawAchievements(float top, float left, float right)
    {
        var s = _sheet;
        var done = Achievement.All.Count(a => _scores.Achieved.ContainsKey(a.Id));
        s.Text($"{done} of {Achievement.All.Length} achievements", left + 14, top + 14, s.Bold, 255, right - left - 28);
        top += 26;
        var columns = Math.Max(1, (int)((right - left - 16) / TileWidth));
        var step = (right - left - 16) / columns;
        var index = 0;
        // What was achieved comes first, then what is closest
        foreach (var (achievement, day, progress) in Achievement.All.Select(a => (a, Day: _scores.Achieved.GetValueOrDefault(a.Id), Progress: Math.Clamp(a.Progress(_scores), 0, 1)))
                     .OrderBy(a => a.Day == null).ThenByDescending(a => a.Day).ThenByDescending(a => a.Progress))
        {
            var (x, y) = (left + 8 + step * (index % columns + 0.5f), top + index / columns * TileHeight);
            index++;
            using var hexagon = Hexagon(x, y + 28, 26);
            var isNew = day != null && !_seen.Contains(achievement.Id);
            if (day != null)
            {
                s.Fill(hexagon, isNew ? EditorTheme.Match : s.Ink);
                s.Pixels(achievement.Picture, x - 12, y + 16, 3, EditorTheme.Background);
            }
            else
            {
                s.Outline(hexagon, s.Ink.WithAlpha(70), 1.5f);
                s.Pixels(achievement.Picture, x - 12, y + 16, 3, s.Ink.WithAlpha(60));
                if (progress > 0)
                {
                    // It fills up from the bottom
                    s.Canvas.Save();
                    s.Canvas.ClipRect(new SKRect(x - 30, y + 54 - 52 * (float)progress, x + 30, y + 56));
                    s.Fill(hexagon, s.Ink.WithAlpha(45));
                    s.Canvas.Restore();
                }
            }
            var length = Math.Min(s.Measure(achievement.Name, s.Font), step - 4);
            s.Text(achievement.Name, x - length / 2, y + 70, s.Font, (byte)(day != null ? 255 : 130), length + 0.5f);
            s.AddTarget(SKRect.Create(x - step / 2, y, step, TileHeight - 8), new Target($"{achievement.Name}\n{achievement.Condition}\n" + (day != null ? $"Done on {DayName(day)}" : string.Create(s_english, $"{Math.Floor(progress * 100)} %"))));
        }
        return top + (index + columns - 1) / columns * TileHeight;
    }

    /// <summary>The shape of the package icon.</summary>
    static SKPath Hexagon(float x, float y, float radius)
    {
        var path = new SKPath();
        path.AddPoly(Enumerable.Range(0, 6).Select(i => new SKPoint(x + radius * MathF.Sin(MathF.PI / 3 * i), y - radius * MathF.Cos(MathF.PI / 3 * i))).ToArray());
        return path;
    }

    void OnThemeChanged(object? sender, EventArgs e) => Repaint();

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            _version = -1;
            return;
        }
        // What was new isn't the next time
        if (_scores.Achieved.Keys.Any(a => !_seen.Contains(a)))
        {
            _seen.UnionWith(_scores.Achieved.Keys);
            Settings.Set(SeenSetting, string.Join(',', _seen));
        }
        _scores = new();
        _scroll = _sideScroll = 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VL.Core.Viewer.Styles.Instance.OnStyleChanged -= OnThemeChanged;
            _tooltip.Dispose();
            _sheet.Dispose();
        }
        base.Dispose(disposing);
    }
}
