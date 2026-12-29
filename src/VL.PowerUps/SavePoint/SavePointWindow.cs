using SkiaSharp;
using Stride.Core.Mathematics;
using VL.HDE;
using VL.Model;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.SavePoint;

public sealed class SavePointWindow : PowerUpWindow
{
    const float RowHeight = 44, FooterHeight = 40, ButtonSize = 26;

    static readonly SKPath s_saveIcon = SKPath.ParseSvgPathData("M4 4 L16.5 4 L20 7.5 L20 20 L4 20 Z M8 4 L8 9 L15 9 L15 4 M7.5 20 L7.5 13.5 L16.5 13.5 L16.5 20");
    static readonly SKPath s_resetIcon = SKPath.ParseSvgPathData("M4 5 L4 10 L9 10 M4.5 10 C6.5 5.5 12 3.5 16 6 C20.5 8.8 20.8 15 17 18 C13.5 20.7 8.5 20 6 16.5");
    static readonly SKTypeface s_bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);

    enum Action { None, Open, Save, SaveCopy, Reset, TakeBack, SaveAll }
    readonly record struct Target(Action Action, UnsavedDocuments.Entry? Entry);

    readonly UnsavedDocuments _documents = new();
    readonly List<(SKRect Area, Target Target)> _targets = new(); // what can be clicked, filled while drawing
    readonly ToolTip _tooltip = new();
    Target _hovered;
    string? _hint;
    float _scroll;
    bool _wasSaved; // from in here
    (List<Canvas> Around, Document Before, long Since)? _stay; // where the user was before a reset, from the patch out to the document

    public SavePointWindow(WindowContext context, Int2 size) : base(context, "Save Point", size)
    {
        Surface.MouseMove += (_, e) => Hover(TargetAt(e.Location));
        Surface.MouseLeave += (_, _) => Hover(default);
        Surface.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Run(TargetAt(e.Location));
            else if (e.Button == MouseButtons.Right) ShowMenu(e.Location);
        };
        Surface.MouseWheel += (_, e) =>
        {
            _scroll -= e.Delta / 120f * RowHeight / 2;
            Repaint();
        };
        VL.Core.Viewer.Styles.Instance.OnStyleChanged += OnThemeChanged;
    }

    public override void Tick()
    {
        if (_stay != null) Stay();
        if (!_documents.Tick()) return;
        var count = _documents.Count;
        Text = count == 0 ? "Save Point" : $"Save Point ({count})";
        Repaint();
        // Done. If something was reset, it stays, to bring that back.
        if (_wasSaved && _documents.Entries.Count == 0) BackToPatch();
        _wasSaved &= _documents.Entries.Count > 0;
    }

    Target TargetAt(System.Drawing.Point point)
    {
        // The buttons were added after the row they lie on
        for (var i = _targets.Count - 1; i >= 0; i--)
            if (_targets[i].Area.Contains(point.X, point.Y)) return _targets[i].Target;
        return default;
    }

    protected override IEnumerable<ClickPlace> ClickPlaces => _targets.Select(t => new ClickPlace(t.Area, t.Target));
    protected override void PointAt(object? target) => Hover(target is Target place ? place : default);
    protected override void Press(object target, System.Drawing.Point at) => Run((Target)target);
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
            Action.Save => "Save",
            Action.SaveCopy => "Save a copy\u2026 The file in the package stays as it is",
            Action.Reset => "Reset: go back to the saved file",
            Action.TakeBack => "Bring your changes back",
            Action.SaveAll => "Save all documents in the list",
            Action.Open => $"{target.Entry!.Document.FilePath}\n{(target.Entry.IsPackage ? "It belongs to an installed package. vvvv won't ask about it when it closes,\nso these changes will be lost. Save a copy to keep them.\n" : "")}{target.Entry.Changes?.Numbers}\n{(target.Entry.Age is { Length: > 0 } age ? $"Edited {age}\n" : "")}{(target.Entry.Changes?.Repinned > 0 ? "vvvv itself updates pins when the definition of a node was changed.\n" : "")}Click to open where most was changed" + PlacesOf(target.Entry),
            _ => null,
        };
        if (hint != _hint) _tooltip.SetToolTip(Surface, _hint = hint);
        Repaint();
    }

    static string PlacesOf(UnsavedDocuments.Entry entry) => entry.Changes is not { Places.Count: > 0 } changes ? ""
        : "\n\n" + string.Join("\n", changes.Places.Take(12).Select(p => $"{NameOf(p)}: {p.Count}"))
        + (changes.Places.Count > 12 ? $"\nand {changes.Places.Count - 12} more" : "");

    static string NameOf((string Id, string Name, int Count) place) => place.Name.Length > 0 ? place.Name : "Definitions and dependencies";

    void Run(Target target)
    {
        switch (target.Action)
        {
            case Action.Save: _wasSaved = true; _documents.Save(target.Entry!); break;
            case Action.SaveCopy: _documents.SaveCopy(target.Entry!); break;
            case Action.SaveAll: _wasSaved = true; _documents.SaveAll(); break;
            case Action.TakeBack: _documents.TakeBack(target.Entry!); break;
            case Action.Open: Open(target.Entry!); break;
            case Action.Reset:
                var changes = target.Entry!.Changes;
                var what = changes is { Count: > 0 } ? $"\n\n{changes.Numbers}" : "";
                if (MessageBox.Show(this, $"Go back to the saved version of {target.Entry.Document.FileName}?{what}\n\nYou can bring your changes back as long as this window is open and you don't edit the document.",
                    "Save Point", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK)
                {
                    if (ActivePatch.Current is { } patch && patch.Canvas.Document.Identity == target.Entry.Document.Identity)
                        StayAround(patch.Canvas);
                    _documents.Reset(target.Entry);
                }
                break;
            default: return;
        }
        Repaint();
    }

    /// <summary>Opens the patch with the most changes that still exists.</summary>
    static void Open(UnsavedDocuments.Entry entry)
    {
        if (VLSession.Instance?.CurrentSolution?.GetDocument(entry.Document.Identity) is not { } document) return;
        var nodes = document.Patch.GetSelfAndDescendents().OfType<Node>().Where(n => n.IsAnyDefinition).ToLookup(n => n.SerializedId);
        var canvas = entry.Changes?.Places.Select(p => nodes[p.Id].FirstOrDefault()?.InnerCanvas).FirstOrDefault(c => c != null);
        // Only if something was changed among the definitions themselves, that is the place to show
        var isAmongDefinitions = entry is { BeforeReset: null, Changes.Places: [{ Name.Length: 0 }, ..] };
        if (canvas == null && !isAmongDefinitions && ActivePatch.Current?.Canvas.Document.Identity == document.Identity) return; // there already
        ActivePatch.Open(canvas ?? (isAmongDefinitions ? document.Canvas : MainPatchOf(document)));
    }

    static Canvas MainPatchOf(Document document)
    {
        var definitions = document.Patch.GetSelfAndDescendents().OfType<Node>().Where(n => n is { IsAnyDefinition: true, InnerCanvas: not null });
        return (definitions.FirstOrDefault(n => n.IsApp) ?? definitions.FirstOrDefault())?.InnerCanvas ?? document.Canvas;
    }

    static List<Canvas> Around(Canvas canvas)
    {
        var all = new List<Canvas>();
        for (var c = canvas; c != null; c = c.ParentDefinition?.ParentCanvas) all.Add(c);
        return all;
    }

    /// <summary>
    /// After a reset the user stays where they were. If that patch was new and is gone now, its tab closes and vvvv shows any other one.
    /// Then the patch around it is the better place.
    /// </summary>
    void Stay()
    {
        var (around, before, since) = _stay!.Value;
        if (VLSession.Instance?.CurrentSolution is not { } solution || solution.GetDocument(before.Identity) is not { } document) return;
        var passed = System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalSeconds;
        if (since != 0 && passed > 1) _stay = null;
        if (since == 0)
        {
            if (ReferenceEquals(document, before)) return; // not loaded yet
            _stay = (around, before, System.Diagnostics.Stopwatch.GetTimestamp()); // vvvv closes and opens tabs for a moment after that
        }
        var wanted = around.Select(c => solution.GetNewElement(c)).FirstOrDefault(c => c != null);
        if (wanted == null || wanted == document.Canvas && around.Count > 1) wanted = MainPatchOf(document);
        if (ActivePatch.Current?.Canvas.Identity != wanted.Identity) ActivePatch.Open(wanted);
    }

    void StayAround(Canvas canvas)
    {
        if (VLSession.Instance?.CurrentSolution?.GetDocument(canvas.Document.Identity) is { } document) _stay = (Around(canvas), document, 0);
    }

    void ShowMenu(System.Drawing.Point location)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(this, PowerUpInfo.SavePoint));
        menu.Closed += (_, _) => menu.BeginInvoke(menu.Dispose);
        menu.Show(Surface, location);
    }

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

        var entries = _documents.Entries;
        if (entries.Count == 0)
        {
            Text("Everything is saved", 12, 24, bold, 220, width - 24);
            canvas.Restore();
            return;
        }

        var count = _documents.Count;
        var space = height - FooterHeight;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, entries.Count * RowHeight - space));
        canvas.Save();
        canvas.ClipRect(SKRect.Create(0, 0, width, space));
        Scrolled.Add(SKRect.Create(0, 0, width * dpi, space * dpi));
        for (var i = 0; i < entries.Count; i++)
        {
            var top = i * RowHeight - _scroll;
            if (top + RowHeight > 0 && top < space) DrawRow(entries[i], top);
        }
        canvas.Restore();
        Fit.Bar(canvas, paint, SKRect.Create(0, 0, width, space), _scroll, entries.Count * RowHeight);

        paint.Color = text.WithAlpha(40);
        canvas.DrawRect(0, space, width, 1, paint);
        if (count > 0) Button(Fit.Button(space + 7, width, ButtonSize), new Target(Action.SaveAll, null), null, count == 1 ? "Save" : $"Save all {count}");
        canvas.Restore();

        void DrawRow(UnsavedDocuments.Entry entry, float top)
        {
            var isReset = entry.BeforeReset != null;
            var hasSave = count > 1 || entry.IsPackage;
            var changes = entry.Changes;
            var area = SKRect.Create(0, top, width, RowHeight);
            var target = new Target(Action.Open, entry);
            AddTarget(area, target);
            paint.IsStroke = false;
            if (_hovered.Entry == entry)
            {
                paint.Color = text.WithAlpha(14);
                canvas.DrawRect(area, paint);
            }
            paint.Color = isReset ? text.WithAlpha(40) : entry.IsPending ? text : entry.IsPackage ? EditorTheme.Match : ColorOf(changes); // it lights up with each edit
            canvas.DrawRoundRect(SKRect.Create(6, top + 8, 4, RowHeight - 16), 2, 2, paint);
            paint.Color = text.WithAlpha(25);
            canvas.DrawRect(0, top + RowHeight - 1, width, 1, paint);

            // In a narrow window the buttons lie in the second line, so that the name can still be read
            var isNarrow = width < 230;
            var (size, buttonTop) = isNarrow ? (20, top + 21) : (ButtonSize, top + 9);
            var right = width - (isNarrow ? 6 : 10) - size;
            var undoLeft = right - (isNarrow ? 26 : 40);
            if (isReset) Button(new SKRect(undoLeft, buttonTop, right + size, buttonTop + size), new Target(Action.TakeBack, entry), null, "Undo");
            else if (_hovered.Entry == entry)
            {
                // With only one document the button below does the same
                if (hasSave) Button(SKRect.Create(right, buttonTop, size, size), new Target(entry.IsPackage ? Action.SaveCopy : Action.Save, entry), s_saveIcon, null);
                if (changes is not { IsNew: true }) Button(SKRect.Create(hasSave ? right - size - 5 : right, buttonTop, size, size), new Target(Action.Reset, entry), s_resetIcon, null);
            }
            var textWidth = (isReset ? undoLeft : _hovered.Entry == entry ? right - size - 5 : width - 2) - 18 - 8;
            Text(entry.Document.FileName, 18, top + 18, bold, 255, isNarrow ? width - 28 : textWidth);
            if (isReset)
            {
                (paint.Typeface, paint.TextSize) = (font.Typeface, font.Size);
                Text(Fit.First(paint.MeasureText, textWidth, "Back to the saved file", "Reset"), 18, top + 34, font, 170, textWidth);
                return;
            }
            var what = changes == null ? "Comparing with the file\u2026" : changes.Numbers is { Length: > 0 } numbers && !changes.IsNew ? $"{changes.Verdict}: {numbers}" : changes.Verdict;
            if (entry.IsPackage && changes != null) what = "In a package: " + (changes.Numbers.Length > 0 ? changes.Numbers : changes.Verdict);
            // When it was edited last goes to the right, if there is space
            if (entry.Age is { Length: > 0 } age)
            {
                (paint.Typeface, paint.TextSize) = (font.Typeface, font.Size);
                var ageWidth = paint.MeasureText(age);
                if (paint.MeasureText(what) + ageWidth + 12 <= textWidth) Text(age, 18 + textWidth - ageWidth, top + 34, font, 130, ageWidth + 1);
            }
            Text(what, 18, top + 34, font, 220, textWidth);
        }

        void Button(SKRect area, Target target, SKPath? icon, string? label)
        {
            AddTarget(area, target);
            var isHovered = _hovered == target;
            paint.IsStroke = false;
            paint.Color = isHovered ? text : EditorTheme.Background;
            canvas.DrawRoundRect(area, 5, 5, paint);
            paint.IsStroke = true;
            paint.StrokeWidth = 1;
            paint.Color = text.WithAlpha((byte)(isHovered ? 255 : 110));
            canvas.DrawRoundRect(area, 5, 5, paint);
            var front = isHovered ? EditorTheme.Background : text;
            if (icon != null)
            {
                canvas.Save();
                canvas.Translate(area.MidX, area.MidY);
                canvas.Scale(15 / 24f);
                canvas.Translate(-12, -12);
                paint.StrokeWidth = 2;
                paint.StrokeJoin = SKStrokeJoin.Round;
                paint.Color = front;
                canvas.DrawPath(icon, paint);
                canvas.Restore();
            }
            paint.IsStroke = false;
            if (label == null) return;
            paint.Typeface = s_bold;
            paint.TextSize = bold.Size;
            paint.Color = front;
            canvas.DrawText(label, area.MidX - paint.MeasureText(label) / 2, area.MidY + 4.5f, bold, paint);
        }

        void AddTarget(SKRect area, Target target) => _targets.Add((new SKRect(area.Left * dpi, area.Top * dpi, area.Right * dpi, Math.Min(area.Bottom, target.Action == Action.SaveAll ? height : space) * dpi), target));

        void Text(string value, float x, float y, SKFont f, byte alpha, float available)
        {
            paint.IsStroke = false;
            paint.Typeface = f.Typeface;
            paint.TextSize = f.Size;
            if (paint.MeasureText(value) > available) value = value[..(int)paint.BreakText(value, Math.Max(0, available - paint.MeasureText("\u2026")))] + "\u2026";
            paint.Color = text.WithAlpha(alpha);
            canvas.DrawText(value, x, y, f, paint);
        }
    }

    /// <summary>Only what would hurt to lose stands out: a lot of work, or a document that isn't on the disk at all.</summary>
    static SKColor ColorOf(DocumentChanges? changes) => changes == null ? EditorTheme.Text.WithAlpha(40)
        : changes.IsNew || changes.Problem != null ? EditorTheme.Match
        : changes.Level switch
        {
            ChangeLevel.None or ChangeLevel.Minor => EditorTheme.Text.WithAlpha(40),
            ChangeLevel.Small or ChangeLevel.Medium => EditorTheme.Text.WithAlpha(120),
            _ => EditorTheme.Match,
        };

    void OnThemeChanged(object? sender, EventArgs e) => Repaint();

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) _documents.Pause(); // closed: hold on to nothing
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VL.Core.Viewer.Styles.Instance.OnStyleChanged -= OnThemeChanged;
            _documents.Pause();
            _tooltip.Dispose();
        }
        base.Dispose(disposing);
    }
}
