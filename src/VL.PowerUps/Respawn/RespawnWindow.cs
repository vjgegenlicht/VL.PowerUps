using System.Diagnostics;
using System.Globalization;
using SkiaSharp;
using Stride.Core.Mathematics;
using VL.HDE;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.SavePoint;
using VL.Skia;

namespace VL.PowerUps.Respawn;

/// <summary>
/// Two views: the backups of the active document as a timeline, with the file itself among them, and the documents of a project folder
/// that have a newer backup. Looks at the disk only while it is open: when something changed, and once in two seconds for that.
/// </summary>
public sealed class RespawnWindow : PowerUpWindow
{
    const float HeaderHeight = 62, RowHeight = 42, FileHeight = 26, FooterHeight = 40, ButtonSize = 26;
    static readonly SKTypeface s_bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);

    enum Action { None, ShowDocument, ShowProject, ChooseFolder, Choose, Tick, Versions, ShowAll, Replace, Undo }
    readonly record struct Target(Action Action, Entry? Entry = null, Candidate? Candidate = null);

    readonly Candidates _candidates = new();
    readonly List<(SKRect Area, Target Target)> _targets = new(); // what can be clicked, filled while drawing
    readonly ToolTip _tooltip = new();
    Target _hovered;
    string? _hint;
    float _scroll;
    bool _isProject, _showsAll;
    string? _file, _folder;
    string? _chosenFolder; // by the user, otherwise it is the one of the document
    (string?, bool, Document?, DateTime, DateTime) _state; // what the list was made for
    long _nextLook;
    Document? _seen; // to notice edits
    long _lastEdit;
    Replacement? _last;

    public RespawnWindow(WindowContext context, Int2 size) : base(context, "Respawn", size)
    {
        Surface.MouseMove += (_, e) => Hover(TargetAt(e.Location));
        Surface.MouseLeave += (_, _) => Hover(default);
        Surface.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Run(TargetAt(e.Location), e.Location);
            else if (e.Button == MouseButtons.Right) ShowMenu(e.Location);
        };
        Surface.MouseWheel += (_, e) =>
        {
            _scroll -= e.Delta / 120f * RowHeight;
            Repaint();
        };
        VL.Core.Viewer.Styles.Instance.OnStyleChanged += OnThemeChanged;
    }

    public override void Tick()
    {
        var document = ActivePatch.Current?.Canvas.Document is { } active ? VLSession.Instance?.CurrentSolution?.GetDocument(active.Identity) ?? active : null;
        var now = Stopwatch.GetTimestamp();
        if (now >= _nextLook || document?.FilePath != _file)
        {
            _nextLook = now + 2 * Stopwatch.Frequency;
            Look(document);
        }
        if (_last is { Count: > 0 } last && !last.CanUndo())
        {
            _last = null; // it was edited, from here on that would be lost
            Repaint();
        }
        if (!_candidates.Tick()) return;
        // Suggestions come one by one. What the user chose already stays.
        foreach (var entry in _candidates.Entries)
        {
            if (entry.WasSuggested || entry.Suggestion is not { } suggestion) continue;
            entry.WasSuggested = true;
            entry.Chosen = suggestion;
        }
        Repaint();
    }

    /// <summary>Searches again if something is different: the document, its file, or if vvvv made another backup.</summary>
    void Look(Document? document)
    {
        _file = document?.FilePath;
        var home = _file == null ? null : Path.GetDirectoryName(_file);
        _folder = _chosenFolder ?? home;
        var path = _isProject ? _folder : _file;
        var latest = Backups.AutoFolders.Select(f => Path.Combine(f, DateTime.Now.ToString("yyyy-MM-dd"))).Where(Directory.Exists).Select(Directory.GetLastWriteTimeUtc).DefaultIfEmpty().Max();
        // While patching, the document is another one after each edit. Comparing waits for a pause.
        if (document != _seen)
        {
            _seen = document;
            _lastEdit = Stopwatch.GetTimestamp();
        }
        var isPatching = path == _state.Item1 && Stopwatch.GetElapsedTime(_lastEdit).TotalSeconds < 3;
        var state = (path, _isProject, _isProject ? null : isPatching ? _state.Item3 : document, path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default, latest);
        if (state == _state) return;
        var isOther = state.Item1 != _state.Item1 || state.Item2 != _state.Item2;
        _state = state;
        if (isOther)
        {
            _scroll = 0;
            _showsAll = false;
        }
        Repaint();
        if (path == null)
        {
            _candidates.Clear();
            return;
        }
        var open = new Dictionary<string, Document>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in VLSession.Instance?.CurrentSolution?.Documents ?? []) open[d.FilePath] = d;
        _candidates.Search(path, _isProject, open, keep: !isOther);
    }

    void LookAgain()
    {
        _state = default;
        _nextLook = 0;
    }

    Target TargetAt(System.Drawing.Point point)
    {
        // The smaller ones were added later
        for (var i = _targets.Count - 1; i >= 0; i--)
            if (_targets[i].Area.Contains(point.X, point.Y)) return _targets[i].Target;
        return default;
    }

    protected override IEnumerable<ClickPlace> ClickPlaces => _targets.Select(t => new ClickPlace(t.Area, t.Target));
    protected override void PointAt(object? target) => Hover(target is Target place ? place : default);
    protected override void Press(object target, System.Drawing.Point at)
    {
        Run((Target)target, at);
        if (IsByKeys) Hover((Target)target);
    }
    protected override void OpenMenu(object? target, System.Drawing.Point at) => ShowMenu(at);
    protected override string? Hint => _hint;
    protected override void ScrollBy(SKPoint at, float by)
    {
        _scroll += by * 96f / DeviceDpi;
        Repaint();
    }

    void Hover(Target target)
    {
        if (target == _hovered) return;
        _hovered = target;
        Surface.Cursor = target.Action == Action.None ? Cursors.Default : Cursors.Hand;
        var hint = target.Action switch
        {
            Action.ShowDocument => _file,
            Action.ChooseFolder => $"{_folder}\nClick to choose another folder",
            Action.Choose => Describe(target.Candidate!),
            Action.Tick => target.Entry!.File + (target.Entry.Chosen is { } chosen ? "\n" + Describe(chosen) : ""),
            Action.Versions => "Choose another version",
            Action.Undo => $"Everything as before\n{_last?.Folder}",
            Action.Replace => "What is there now goes to a new folder in \"Backups\"",
            _ => null,
        };
        if (hint != _hint) _tooltip.SetToolTip(Surface, _hint = hint);
        Repaint();
    }

    static string Describe(Candidate candidate) =>
        $"{candidate.Backup.Time.ToString("dddd, d MMMM yyyy, HH:mm:ss", CultureInfo.InvariantCulture)}\n"
        + (candidate.Changes is not { } changes ? "Not compared yet" : changes.Problem ?? (candidate.IsSame ? "The same as what you have now" : $"Compared to what you have now: {changes.Numbers}"
            + string.Concat(changes.Places.Where(p => p.Name.Length > 0).Take(10).Select(p => $"\n    {p.Name}: {p.Count}"))));

    void Run(Target target, System.Drawing.Point location)
    {
        switch (target.Action)
        {
            case Action.ShowDocument or Action.ShowProject:
                _isProject = target.Action == Action.ShowProject;
                _last = null;
                _nextLook = 0;
                break;
            case Action.ChooseFolder: ChooseFolder(); break;
            case Action.Choose: target.Entry!.Chosen = target.Entry.Chosen == target.Candidate ? null : target.Candidate; break;
            case Action.Tick: target.Entry!.Chosen = target.Entry.Chosen != null ? null : target.Entry.Suggestion ?? target.Entry.Best; break;
            case Action.Versions: ShowVersions(target.Entry!, location); break;
            case Action.ShowAll: _showsAll = !_showsAll; break;
            case Action.Replace: Replace(); break;
            case Action.Undo: Undo(); break;
            default: return;
        }
        if (target.Action is Action.Choose or Action.Tick && target.Entry != null) target.Entry.WasSuggested = true;
        Hover(default);
        Repaint();
    }

    void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { InitialDirectory = _folder ?? "", Description = "Project folder", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _chosenFolder = dialog.SelectedPath;
        _nextLook = 0;
    }

    List<Entry> Chosen => _candidates.Entries.Where(e => e.Chosen != null).ToList();

    void Replace()
    {
        var chosen = Chosen;
        if (chosen.Count == 0) return;
        if (chosen.Where(e => e.Chosen!.Backup.From != null).ToList() is { Count: > 0 } foreign && MessageBox.Show(this,
            $"{(chosen.Count == 1 ? "This version was" : $"{foreign.Count} of these versions were")} saved by another vvvv ({string.Join(", ", foreign.Select(e => e.Chosen!.Backup.From).Distinct())}). "
            + "If that one is newer than this, the document may not work here any more.\n\nYour file is put aside first, so you can undo this. Use it anyway?",
            "Respawn", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        _last = Replacement.Run(_isProject ? _folder! : Path.GetDirectoryName(_file)!, chosen.Select(e => (e.File, e.Chosen!.Backup)).ToList());
        LookAgain();
        if (_last.Problem is not { } problem) return;
        if (_last.Count == 0) _last = null;
        MessageBox.Show(this, problem, "Respawn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    void Undo()
    {
        try
        {
            _last?.Undo();
        }
        catch (Exception e)
        {
            MessageBox.Show(this, $"Not everything could be undone. {e.Message}\n\nThe former versions are in\n{_last?.Folder}", "Respawn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        _last = null;
        LookAgain();
    }

    /// <summary>All versions of one of the documents of a project.</summary>
    void ShowVersions(Entry entry, System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(entry.Saved is { } saved ? $"Keep the file, saved {When(saved)}" : "Leave it", null, (_, _) => Choose(null)) { Checked = entry.Chosen == null });
        menu.Items.Add(new ToolStripSeparator());
        foreach (var candidate in entry.Candidates.Take(30))
            menu.Items.Add(new ToolStripMenuItem(When(candidate.Backup.Time) + (candidate.Backup.IsKept ? ", put aside" : candidate.Backup.From is { } from ? $", {from}" : ""), null, (_, _) => Choose(candidate))
            {
                ShortcutKeyDisplayString = GapTo(entry, candidate.Backup),
                Checked = entry.Chosen == candidate,
            });
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Surface, location);

        void Choose(Candidate? candidate)
        {
            entry.Chosen = candidate;
            entry.WasSuggested = true;
            if (candidate != null) candidate.IsWanted = true;
            Repaint();
        }
    }

    void ShowMenu(System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Open the folder of vvvv's backups", null, (_, _) => Explore(Backups.AutoFolder)) { Enabled = Directory.Exists(Backups.AutoFolder) });
        var kept = (_isProject ? _folder : Path.GetDirectoryName(_file)) is { } home ? Path.Combine(home, Backups.FolderName) : "";
        menu.Items.Add(new ToolStripMenuItem("Open the folder of replaced versions", null, (_, _) => Explore(kept)) { Enabled = Directory.Exists(kept) });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(this, PowerUpInfo.Respawn));
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Surface, location);

        static void Explore(string folder) => Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>As short as possible: the day only if it isn't today.</summary>
    static string When(DateTime time)
    {
        var days = (DateTime.Today - time.Date).Days;
        var format = days switch { 0 => "HH:mm", 1 => "'Yesterday' HH:mm", < 7 and > 0 => "ddd HH:mm", _ when time.Year == DateTime.Today.Year => "d MMM HH:mm", _ => "d MMM yyyy HH:mm" };
        return time.ToString(format, CultureInfo.InvariantCulture);
    }

    static string GapTo(Entry entry, Backup backup)
    {
        if (entry.Saved is not { } saved) return "";
        var gap = (backup.Time - saved).Duration();
        var text = gap switch
        {
            { TotalMinutes: < 1 } => $"{gap.Seconds} s",
            { TotalHours: < 1 } => $"{gap.Minutes} min",
            { TotalHours: < 48 } => $"{(int)gap.TotalHours} h" + (gap.TotalHours < 10 && gap.Minutes > 0 ? $" {gap.Minutes} min" : ""),
            _ => $"{(int)gap.TotalDays} days",
        };
        return $"{text} {(backup.Time > saved ? "newer" : "older")}";
    }

    static string Difference(Candidate candidate) => candidate.Changes switch
    {
        null => "Comparing\u2026",
        { Problem: not null } => "Can't be read",
        _ when candidate.IsSame => "Same as now",
        var changes => (changes with { Repinned = 0 }).Numbers,
    };

    protected override void Render(CallerInfo caller)
    {
        var canvas = caller.Canvas;
        var dpi = DeviceDpi / 96f;
        var (width, height) = (Surface.ClientSize.Width / dpi, Surface.ClientSize.Height / dpi);
        canvas.Clear(EditorTheme.Background);
        canvas.Save();
        canvas.Scale(dpi);
        _targets.Clear();
        using var paint = new SKPaint { IsAntialias = true };
        using var bold = new SKFont(s_bold, 12.5f);
        using var font = new SKFont(SKTypeface.Default, 11);
        var text = EditorTheme.Text;
        var entries = _candidates.Entries;
        var bottom = height;
        foreach (var candidate in entries.SelectMany(e => e.Candidates)) candidate.IsWanted = false;

        // A low window has the name next to the buttons
        var isFlat = height < 240 && width >= 260;
        var header = isFlat ? 36 : HeaderHeight;
        var (tab1, tab2) = width < 168 ? ((width - 24) / 2, (width - 24) / 2) : (78, 66);
        Button(SKRect.Create(10, 8, tab1, 22), new Target(Action.ShowDocument), Fit.First(t => Measure(t, font), tab1 - 8, "Document", "File"), !_isProject);
        Button(SKRect.Create(14 + tab1, 8, tab2, 22), new Target(Action.ShowProject), "Project", _isProject);
        if ((_isProject ? _folder : _file) is not { } path)
        {
            Text("Open a document to see its backups", 12, 54, font, 160, width - 24);
            canvas.Restore();
            return;
        }
        var (nameLeft, nameTop) = isFlat ? (14 + tab1 + tab2 + 12, 6) : (12, 34);
        if (_isProject) AddTarget(new SKRect(nameLeft - 12, nameTop, width, nameTop + 26), new Target(Action.ChooseFolder), 0, height);
        Text(Path.GetFileName(path) is { Length: > 0 } name ? name : path, nameLeft, nameTop + 17, bold, (byte)(_hovered.Action == Action.ChooseFolder ? 255 : 220), width - nameLeft - 12);

        var chosen = Chosen;
        var hasFooter = chosen.Count > 0 || _last is { Count: > 0 };
        bottom = height - (hasFooter ? FooterHeight : 0);
        canvas.Save();
        canvas.ClipRect(new SKRect(0, header, width, bottom));
        Scrolled.Add(new SKRect(0, header * dpi, width * dpi, bottom * dpi));
        var end = _isProject ? DrawProject() : DrawTimeline();
        canvas.Restore();
        Fit.Bar(canvas, paint, new SKRect(0, header, width, bottom), _scroll, end + _scroll - header);
        var limit = Math.Max(0, end + _scroll - bottom);
        if (_scroll < 0 || _scroll > limit)
        {
            _scroll = Math.Clamp(_scroll, 0, limit);
            Repaint(); // it was scrolled too far
        }

        if (hasFooter)
        {
            paint.Color = text.WithAlpha(40);
            canvas.DrawRect(0, bottom, width, 1, paint);
            var area = Fit.Button(bottom + 7, width, ButtonSize);
            if (chosen.Count > 0)
            {
                var time = When(chosen[0].Chosen!.Backup.Time);
                Button(area, new Target(Action.Replace), Fit.First(t => Measure(t, bold), area.Width - 8,
                    _isProject ? chosen.Count == 1 ? "Replace 1 document" : $"Replace {chosen.Count} documents" : $"Use the version of {time}",
                    _isProject ? $"Replace {chosen.Count}" : $"Use {time}", _isProject ? "Replace" : "Use this"), false);
            }
            else
            {
                Text(Fit.First(t => Measure(t, font), width - 100, _last!.Count == 1 ? "Done. Your version is put aside" : $"{_last.Count} done. Your versions are put aside", _last.Count == 1 ? "Done" : $"{_last.Count} done"), 12, bottom + 25, font, 220, width - 100);
                Button(new SKRect(width - 74, area.Top, width - 10, area.Bottom), new Target(Action.Undo), "Undo", false);
            }
        }
        canvas.Restore();

        float DrawTimeline()
        {
            var top = header - _scroll;
            var entry = entries.FirstOrDefault();
            if (entry == null || entry.Candidates.Count == 0)
            {
                Text(_candidates.IsSearching ? "Looking for backups\u2026" : "No backups of this document", 12, top + 16, font, 160, width - 24);
                return top;
            }
            var isFileDrawn = false;
            foreach (var candidate in entry.Candidates)
            {
                if (!isFileDrawn && !entry.IsNewer(candidate.Backup)) DrawFile();
                if (top + RowHeight > header && top < bottom) DrawVersion(entry, candidate, top);
                top += RowHeight;
            }
            if (!isFileDrawn) DrawFile();
            return top;

            // Above it is what's newer
            void DrawFile()
            {
                isFileDrawn = true;
                paint.IsStroke = false;
                paint.Color = text.WithAlpha(22);
                canvas.DrawRect(0, top, width, FileHeight, paint);
                Text(entry.Saved is not { } saved ? "Never saved" : $"Your file, saved {When(saved)}" + (entry.IsUnsaved ? ", with unsaved changes" : ""), 18, top + 17, bold, 255, width - 26);
                top += FileHeight;
            }
        }

        void DrawVersion(Entry entry, Candidate candidate, float top)
        {
            candidate.IsWanted = true;
            var area = SKRect.Create(0, top, width, RowHeight);
            var target = new Target(Action.Choose, entry, candidate);
            AddTarget(area, target, header, bottom);
            var isChosen = entry.Chosen == candidate;
            Row(area, _hovered == target, isChosen, candidate == entry.Suggestion);
            var alpha = (byte)(candidate.IsSame ? 130 : 255);
            var gap = GapTo(entry, candidate.Backup);
            var gapWidth = Measure(gap, font);
            var time = When(candidate.Backup.Time);
            var isBelow = Measure(time, bold) > width - 40 - gapWidth; // the time matters most
            time = Fit.First(t => Measure(t, bold), width - 28, time, time.Replace("Yesterday", "Yest."));
            Text(time + (candidate.Backup.IsKept ? ", put aside by Respawn" : candidate.Backup.From is { } from ? $", from {from}" : ""), 18, top + 17, bold, alpha, width - (isBelow ? 28 : 40 + gapWidth));
            if (!isBelow) Text(gap, width - 10 - gapWidth, top + 17, font, (byte)(alpha * 0.8f), gapWidth + 2);
            Text((isBelow && gap.Length > 0 ? gap + ": " : "") + Difference(candidate), 18, top + 33, font, (byte)(alpha * 0.8f), width - 28);
        }

        float DrawProject()
        {
            var top = header - _scroll;
            var isBusy = _candidates.IsSearching || entries.Any(e => e.Open != null);
            var rows = entries.Where(e => _showsAll || e.Suggestion != null || e.Chosen != null).OrderBy(e => e.Suggestion == null).ThenBy(e => e.File, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var entry in rows)
            {
                if (top + RowHeight > header && top < bottom) DrawDocument(entry, top);
                top += RowHeight;
            }
            var others = _candidates.Total - entries.Count(e => e.Suggestion != null || e.Chosen != null);
            var line = isBusy ? "Comparing with the backups\u2026" : _showsAll ? "Show only what has a newer backup"
                : others == 0 ? null : (rows.Count == 0 ? "Everything is up to date" : $"{Documents(others)} up to date");
            if (line == null) return top;
            var isLink = !isBusy && (_showsAll || entries.Count > rows.Count);
            var link = new Target(Action.ShowAll);
            if (isLink) AddTarget(SKRect.Create(0, top, width, FileHeight), link, header, bottom);
            var more = isLink && !_showsAll;
            Text(Fit.First(t => Measure(t, font), width - 24, line + (more ? ". Show older backups" : ""), more ? $"{others} up to date. Older ones" : line, more ? $"Older ones ({others})" : line), 12, top + 18, font, (byte)(isLink && _hovered == link ? 255 : 160), width - 24);
            return top + FileHeight;

            static string Documents(int count) => count == 1 ? "1 document is" : $"{count} documents are";
        }

        void DrawDocument(Entry entry, float top)
        {
            var area = SKRect.Create(0, top, width, RowHeight);
            var target = new Target(Action.Tick, entry);
            AddTarget(area, target, header, bottom);
            var shown = entry.Chosen ?? entry.Suggestion ?? entry.Best;
            shown.IsWanted = true;
            Row(area, _hovered.Entry == entry, false, entry.Suggestion != null);

            var box = SKRect.Create(18, top + 13, 15, 15);
            paint.IsStroke = entry.Chosen == null;
            paint.StrokeWidth = 1;
            paint.Color = text.WithAlpha((byte)(entry.Chosen == null ? 130 : 255));
            canvas.DrawRoundRect(box, 3, 3, paint);
            if (entry.Chosen != null)
            {
                using var tick = SKPath.ParseSvgPathData("M4 8 L7 11 L11.5 4.5");
                tick.Transform(SKMatrix.CreateTranslation(box.Left, box.Top));
                paint.IsStroke = true;
                paint.StrokeWidth = 2;
                paint.Color = EditorTheme.Background;
                canvas.DrawPath(tick, paint);
            }

            var time = entry.Chosen != null ? When(shown.Backup.Time) : "Keep file";
            if (width - 26 - Measure(time, font) - 50 < 80) time = "\u2026"; // the name needs the space
            var versions = SKRect.Create(width - 26 - Measure(time, font), top + 8, Measure(time, font) + 16, 22);
            if (_hovered.Entry == entry || entry.Chosen != null) Button(versions, new Target(Action.Versions, entry), time, false);
            var space = versions.Left - 42 - 8;
            Text(Path.GetRelativePath(_folder!, entry.File), 42, top + 17, bold, 255, space);
            Text(entry.IsUnsaved && entry.Chosen == null ? "Has unsaved changes in vvvv" : GapTo(entry, shown.Backup) + ": " + Difference(shown), 42, top + 33, font, 200, space);
        }

        void Row(SKRect area, bool isHovered, bool isChosen, bool isSuggested)
        {
            paint.IsStroke = false;
            if (isHovered || isChosen)
            {
                paint.Color = text.WithAlpha((byte)(isChosen ? 34 : 14));
                canvas.DrawRect(area, paint);
            }
            // Only what is worth bringing back stands out
            if (isSuggested)
            {
                paint.Color = EditorTheme.Match;
                canvas.DrawRoundRect(SKRect.Create(6, area.Top + 7, 4, area.Height - 14), 2, 2, paint);
            }
            paint.Color = text.WithAlpha(25);
            canvas.DrawRect(0, area.Bottom - 1, width, 1, paint);
        }

        void Button(SKRect area, Target target, string label, bool isActive)
        {
            AddTarget(area, target, target.Entry == null ? 0 : header, target.Entry == null ? height : bottom);
            var isHovered = _hovered == target;
            var isFull = isActive || isHovered;
            paint.IsStroke = false;
            paint.Color = isFull ? text : EditorTheme.Background;
            canvas.DrawRoundRect(area, 5, 5, paint);
            paint.IsStroke = true;
            paint.StrokeWidth = 1;
            paint.Color = text.WithAlpha((byte)(isFull ? 255 : 110));
            canvas.DrawRoundRect(area, 5, 5, paint);
            var f = area.Height < ButtonSize ? font : bold;
            paint.IsStroke = false;
            var length = Math.Min(Measure(label, f), area.Width - 6);
            Text(label, area.MidX - length / 2, area.MidY + f.Size * 0.36f, f, 255, length + 0.5f, isFull ? EditorTheme.Background : text);
        }

        void AddTarget(SKRect area, Target target, float from, float to)
        {
            area = new SKRect(area.Left, Math.Max(area.Top, from), area.Right, Math.Min(area.Bottom, to));
            if (area.Bottom > area.Top) _targets.Add((new SKRect(area.Left * dpi, area.Top * dpi, area.Right * dpi, area.Bottom * dpi), target));
        }

        float Measure(string value, SKFont f)
        {
            paint.Typeface = f.Typeface;
            paint.TextSize = f.Size;
            return paint.MeasureText(value);
        }

        void Text(string value, float x, float y, SKFont f, byte alpha, float available, SKColor? color = null)
        {
            paint.IsStroke = false;
            if (Measure(value, f) > available) value = value[..(int)paint.BreakText(value, Math.Max(0, available - paint.MeasureText("\u2026")))] + "\u2026";
            paint.Color = (color ?? text).WithAlpha(alpha);
            canvas.DrawText(value, x, y, f, paint);
        }
    }

    void OnThemeChanged(object? sender, EventArgs e) => Repaint();

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        _candidates.Clear(); // closed: hold on to nothing
        _last = null;
        _state = default;
        _seen = null;
        _nextLook = 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VL.Core.Viewer.Styles.Instance.OnStyleChanged -= OnThemeChanged;
            _candidates.Clear();
            _tooltip.Dispose();
        }
        base.Dispose(disposing);
    }
}
