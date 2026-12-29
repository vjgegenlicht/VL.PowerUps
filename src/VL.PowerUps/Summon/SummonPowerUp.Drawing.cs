using System.Collections.Immutable;
using System.Diagnostics;
using SkiaSharp;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;
using VL.Skia;

namespace VL.PowerUps.Summon;

public sealed partial class SummonPowerUp
{
    const float Width = 400, RowHeight = 21, FieldHeight = 30, KindsHeight = 20, HeadHeight = FieldHeight + KindsHeight, InfoHeight = 58, PinGap = 20;

    SKRect _box, _switch, _chips;
    int _visible;
    readonly float[] _kindEnds = new float[s_kinds.Length];

    void Render(CallerInfo caller)
    {
        if (_surface is not { } surface || ActivePatch.Current is not { } active) return;
        var canvas = caller.Canvas;
        var saved = canvas.Save();
        try
        {
            var dpi = surface.DeviceDpi / 96f;
            canvas.SetMatrix(SKMatrix.CreateScale(dpi, dpi));
            using var painter = new Painter(canvas);
            var ghost = DrawGhost(canvas, painter, active);
            Draw(painter, new SKSize(surface.ClientSize.Width / dpi, surface.ClientSize.Height / dpi), ghost);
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

    // ---- What the patch will look like

    /// <summary>Returns the area it needs, in the pixels of the window, so that the list doesn't cover it.</summary>
    SKRect DrawGhost(SKCanvas canvas, Painter painter, ActivePatch active)
    {
        var zoom = active.View.ZoomFactor;
        var area = active.VisibleArea;
        SKPoint On(PointF place) => new((place.X - area.X) * zoom, (place.Y - area.Y) * zoom);

        var at = On(_place);
        var row = _current < _rows.Count ? _rows[_current] : default;
        var definition = row.Entry?.Definition;
        var isRegion = row.Entry?.Kind == NodeKind.Region;
        var size = definition != null ? new SKSize(WidthOf(definition), isRegion ? 60 : 19) : row.Thing != null ? new SKSize(row.Thing.Kind == ThingKind.Frame ? 200 : 60, 19) : new SKSize(0, 19);
        // vvvv puts the middle of the first pin there, and an IO box has its dot in front
        if (isRegion || row.Thing is { Kind: not (ThingKind.Box or ThingKind.Pad or ThingKind.Comment) }) { }
        else if (row.Thing != null) at.Offset(7 * zoom, -8 * zoom);
        else at.Offset(-3 * zoom, -9 * zoom);
        if (_spot.Node is IPositionAndSizeable { } old)
        {
            at = On(old.Position);
            var bounds = old.Bounds.Size;
            size = new SKSize(Math.Max(size.Width, bounds.Width), Math.Max(19, bounds.Height));
        }
        var ghost = SKRect.Create(at.X, at.Y, size.Width * zoom, size.Height * zoom);
        var keep = ghost;
        // Into a link: what comes after it stays visible as well
        if (_spot is { Kind: SpotKind.Between, Sink: Pin { ParentNode: IPositionAndSizeable next } })
        {
            var below = On(next.Position);
            var end = below.Y + next.Bounds.Size.Height * zoom;
            if (end > ghost.Bottom && end - ghost.Bottom < 200) keep.Bottom = end;
        }
        if (row.Entry == null && row.Thing == null) return keep;

        painter.Fill(ghost, painter.Back.WithAlpha(235), 2);
        painter.Fill(ghost, EditorTheme.Match.WithAlpha(45), 2);
        painter.Frame(ghost, EditorTheme.Match, 2, 1.5f);
        if (zoom > 0.4f)
        {
            canvas.Save();
            canvas.ClipRect(ghost);
            painter.Text(row.Entry?.Definition.Name.NamePart ?? row.Thing!.Text ?? row.Thing.ValueText ?? row.Thing.Label, ghost.Left + 6 * zoom, ghost.Top + 13 * zoom, 1000, 9.5f * zoom);
            canvas.Restore();
        }
        var pins = definition == null ? null : _spot.PinsFor(row.Entry!);
        var input = definition == null ? new SKPoint(ghost.Left, ghost.Top) : DrawPins(definition.Inputs, ghost.Top - 1 * zoom, pins?.Input);
        var output = definition == null ? new SKPoint(ghost.Left, ghost.Bottom) : DrawPins(definition.Outputs, ghost.Bottom - 2 * zoom, pins?.Output);
        if (_spot.Kind is SpotKind.After or SpotKind.Between or SpotKind.Before)
            foreach (var hub in active.Connectables)
            {
                if (_spot.Source != null && hub.DataHub.Identity == _spot.Source.Identity) DrawLink(On(hub.Center), input);
                if (_spot.Sink != null && hub.DataHub.Identity == _spot.Sink.Identity) DrawLink(output, On(hub.Center));
            }
        return keep;

        SKPoint DrawPins(ImmutableArray<IPinDefinitionSymbol> all, float top, string? linked)
        {
            var x = ghost.Left;
            var place = new SKPoint(ghost.Left + 4 * zoom, top);
            foreach (var pin in all.Where(Spot.IsShown))
            {
                var isLinked = pin.Name == linked;
                var mark = SKRect.Create(x, top, 8 * zoom, 3 * zoom);
                painter.Fill(mark, isLinked ? EditorTheme.Match : painter.Color.WithAlpha(150));
                if (isLinked) place = new SKPoint(mark.MidX, mark.MidY);
                x += PinGap * zoom;
                if (x > ghost.Right - 4) break;
            }
            return place;
        }

        void DrawLink(SKPoint from, SKPoint to)
        {
            var bend = Math.Min(60 * zoom, Math.Abs(to.Y - from.Y) / 2 + 8 * zoom);
            using var path = new SKPath();
            path.MoveTo(from);
            path.CubicTo(from.X, from.Y + bend, to.X, to.Y - bend, to.X, to.Y);
            using var paint = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = 2, Color = EditorTheme.Match };
            canvas.DrawPath(path, paint);
        }
    }

    // ---- The list

    void Draw(Painter painter, SKSize size, SKRect ghost)
    {
        const float Distance = 14, Edge = 4;
        var width = Math.Min(Width, size.Width - 2 * Edge);
        var info = size.Height > 260 ? InfoHeight : 0;
        _visible = Math.Clamp((int)((size.Height - HeadHeight - info - 12) / RowHeight), 1, Math.Max(1, Shown));
        if (_current < _first) _first = _current;
        if (_current >= _first + _visible) _first = _current - _visible + 1;
        var height = HeadHeight + _visible * RowHeight + info + 6;
        // Below the ghost, or above it if there is more space. Always decided for a full list, so that it doesn't jump while typing.
        var full = HeadHeight + MaxRows * RowHeight + info + 6;
        var top = ghost.Bottom + Distance + full <= size.Height - Edge || ghost.Top - Distance - full < Edge ? ghost.Bottom + Distance : ghost.Top - Distance - height;
        _box = SKRect.Create(Math.Clamp(ghost.Left - 12, Edge, Math.Max(Edge, size.Width - width - Edge)), Math.Clamp(top, Edge, Math.Max(Edge, size.Height - height - Edge)), width, height);
        painter.Fill(SKRect.Inflate(_box, 1.5f, 1.5f), SKColors.Black.WithAlpha(45), 8);
        painter.Fill(_box, painter.Back, 7);
        painter.Frame(_box, painter.Color.WithAlpha(120), 7);
        _switch = default;

        DrawField(painter, width);
        DrawKinds(painter);
        painter.Fill(SKRect.Create(_box.Left + 1, _box.Top + HeadHeight - 1, width - 2, 1), painter.Color.WithAlpha(40));

        var isNumbered = Control.ModifierKeys == Keys.Control;
        for (var i = 0; i < _visible && _first + i < _rows.Count; i++)
        {
            var area = SKRect.Create(_box.Left + 3, _box.Top + HeadHeight + i * RowHeight, width - 6, RowHeight);
            DrawRow(painter, _rows[_first + i], area, _first + i == _current, isNumbered && i < 9 ? i + 1 : 0);
        }
        if (_rows.Count > _visible)
        {
            var track = _visible * RowHeight - 4;
            var length = Math.Max(14, track * _visible / _rows.Count);
            painter.Fill(SKRect.Create(_box.Right - 4, _box.Top + HeadHeight + 2 + (track - length) * _first / (_rows.Count - _visible), 2, length), painter.Color.WithAlpha(110), 1);
        }
        if (info > 0) DrawInfo(painter, SKRect.Create(_box.Left + 10, _box.Bottom - info - 2, width - 20, info));
    }

    /// <summary>Where it goes, what it stays in, and what is typed.</summary>
    void DrawField(Painter painter, float width)
    {
        var x = _box.Left + 10;
        var line = _box.Top + FieldHeight / 2 + 4.5f;
        var start = x;
        if (_spot.Kind != SpotKind.Free) Chip(_spot.Label, painter.Color, width * 0.4f);
        foreach (var filter in _filters) Chip(filter.IsLibrary ? filter.Name : filter.Name[(filter.Name.LastIndexOf('.') + 1)..], EditorTheme.Match, width * 0.3f);
        _chips = SKRect.Create(start, _box.Top, x - start, FieldHeight);
        if (_text.Length > 0) x += painter.Text(_text, x, line, _box.Right - x - 60, 13, true, fromStart: true) + 1;
        painter.Fill(SKRect.Create(x, _box.Top + 7, 1.5f, FieldHeight - 14), EditorTheme.Match);
        var right = _message ?? (!_isReady ? "reading\u2026" : _text.Length > 0 ? _rows.Count == 0 ? "nothing found" : _found.Count > 0 ? $"{_found.Count}" : "" : _kind == NodeKind.New ? "type a name or value" : _spot.Kind == SpotKind.Instead ? "another node" : _filters.Count == 0 ? "node, value or library" : $"{_found.Count}");
        var rightWidth = painter.Measure(right, 10);
        if (_box.Right - 10 - rightWidth > x + 8) painter.Text(right, _box.Right - 10 - rightWidth, line - 0.5f, rightWidth + 2, 10, alpha: 140);

        void Chip(string name, SKColor color, float max)
        {
            var chip = SKRect.Create(x, _box.Top + 6, Math.Min(painter.Measure(name, 11, true) + 14, max), FieldHeight - 12);
            painter.Fill(chip, color.WithAlpha((byte)(color == painter.Color ? 25 : 60)), 9);
            painter.Frame(chip, color.WithAlpha((byte)(color == painter.Color ? 120 : 255)), 9);
            painter.Text(name, chip.Left + 7, line - 0.5f, chip.Width - 12, 11, true);
            x = chip.Right + 6;
        }
    }

    void DrawKinds(Painter painter)
    {
        var x = _box.Left + 10;
        for (var i = 0; i < s_kinds.Length; i++)
        {
            var isOn = s_kinds[i] == _kind;
            var isPossible = s_kinds[i] == NodeKind.New ? _things.Count > 0 : _patch is { IsDataflow: true };
            var length = painter.Text(s_kinds[i].ToString(), x, _box.Top + FieldHeight + 12, 90, 10.5f, isOn, (byte)(isOn ? 255 : isPossible ? 130 : 50));
            if (isOn) painter.Fill(SKRect.Create(x, _box.Top + HeadHeight - 4, length, 2), EditorTheme.Match);
            _kindEnds[i] = x + length + 7;
            x += length + 14;
        }
    }

    void DrawRow(Painter painter, Row row, SKRect area, bool isCurrent, int number)
    {
        if (isCurrent) painter.Fill(area, painter.Color, 4);
        var color = isCurrent ? painter.Back : painter.Color;
        var accent = isCurrent ? color : EditorTheme.Match;
        var line = area.MidY + 4;
        var x = area.Left + 7;
        if (number > 0)
        {
            painter.Text($"{number}", x, line, 12, 11, true, color: accent);
            x += 14;
        }
        switch (row.Kind)
        {
            case RowKind.Filter:
                var isStep = _text.Length == 0;
                var name = row.Filter.Name;
                var from = _filters.Find(f => !f.IsLibrary).Name is { Length: > 0 } outer && name.StartsWith(outer + ".") ? outer.Length + 1 : 0;
                x += painter.Text(isStep ? name[from..] : $"Only {name}", x, line, area.Width - 120, 12, color: isStep ? color : accent, isBold: isStep) + 10;
                painter.Text($"{(isStep && !row.Filter.IsLibrary ? "" : row.Filter.IsLibrary ? "library, " : "category, ")}{row.Filter.Count} node{(row.Filter.Count == 1 ? "" : "s")}{(isStep ? "" : ", Tab")}", x, line, area.Right - x - 24, 10, alpha: 150, color: color);
                painter.Text("\u203a", area.Right - 14, line, 12, 13, color: accent);
                return;
            case RowKind.Library:
                x += painter.Text($"Add {row.Library}", x, line, area.Width - 150, 12, color: accent) + 10;
                painter.Text("installed, not in this document yet", x, line, area.Right - x - 8, 10, alpha: 150, color: color);
                return;
            case RowKind.All:
                painter.Text($"Place all {Together.Count()}", x, line, area.Width - 14, 12, color: accent);
                return;
            case RowKind.Thing:
                DrawThing(painter, row.Thing!, area, x, line, color, accent, isCurrent);
                return;
        }
        var entry = row.Entry!;
        var alpha = (byte)(entry.Aside == null ? 255 : 150);
        // The part that was typed stands out
        var text = _text.Trim();
        var at = text.Length == 0 ? -1 : entry.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            var start = x + painter.Measure(entry.Name[..at], 12, true);
            painter.Fill(SKRect.Create(start, area.Bottom - 4, painter.Measure(entry.Name.Substring(at, text.Length), 12, true), 1.5f), EditorTheme.Match);
        }
        x += painter.Text(entry.Name, x, line, area.Width * 0.62f, 12, true, alpha, color) + 8;
        var detail = row.Note ?? (entry.Aside is { } aside ? $"{entry.Category}, {aside}" : entry.Category);
        painter.Text(detail, x, line, area.Right - x - 8, 10, alpha: 150, color: color, fromStart: row.Note == null);
    }

    void DrawThing(Painter painter, Thing thing, SKRect area, float x, float line, SKColor color, SKColor accent, bool isCurrent)
    {
        x += painter.Text(thing.Label, x, line, area.Width * 0.4f, 12, true, color: color) + 8;
        if ((thing.Text ?? thing.ValueText) is { } detail) x += painter.Text(detail, x, line, area.Width * 0.4f, 12, color: accent) + 8;
        var right = area.Right - 8;
        if (thing.CanBeSpread && (isCurrent || thing.IsSpread))
        {
            // The switch, for Tab or a click
            var (one, many) = (painter.Measure("one", 10, true) + 12, painter.Measure("spread", 10, true) + 12);
            var all = SKRect.Create(right - one - many, area.Top + 3, one + many, area.Height - 6);
            painter.Frame(all, color.WithAlpha(150), 7);
            painter.Fill(thing.IsSpread ? SKRect.Create(all.Left + one, all.Top, many, all.Height) : SKRect.Create(all.Left, all.Top, one, all.Height), EditorTheme.Match, 7);
            painter.Text("one", all.Left + 6, line - 0.5f, one, 10, true, color: thing.IsSpread ? color : SKColors.Black);
            painter.Text("spread", all.Left + one + 6, line - 0.5f, many, 10, true, color: thing.IsSpread ? SKColors.Black : color);
            if (isCurrent) _switch = all;
            right = all.Left - 8;
        }
        painter.Text(thing.Hint, x, line, right - x, 10, alpha: 150, color: color);
    }

    void DrawInfo(Painter painter, SKRect area)
    {
        painter.Fill(SKRect.Create(area.Left - 9, area.Top, area.Width + 18, 1), painter.Color.WithAlpha(40));
        var row = _current < _rows.Count ? _rows[_current] : default;
        var (first, second, third) = ("", "", "");
        if (row.Entry?.Definition is { } definition)
        {
            var kind = row.Entry.Kind == NodeKind.Type ? $"Belongs to {definition.ContainingType?.Name.ToString().Split('`')[0]}," : row.Entry.Kind.ToString();
            first = $"{kind} from {row.Entry.Library}{(row.Entry.Variants > 1 ? $", {row.Entry.Variants} variants" : "")}";
            if (definition.Summary?.ReplaceLineEndings(" ").Trim() is { Length: > 0 } summary) first = summary;
            var pins = _spot.PinsFor(row.Entry);
            DrawPinList(painter, "In", definition.Inputs, pins?.Input, area.Left, area.Top + 32, area.Width);
            DrawPinList(painter, "Out", definition.Outputs, pins?.Output, area.Left, area.Top + 47, area.Width);
        }
        else if (row.Thing is { } thing) (first, second) = thing.Kind == ThingKind.Box && !thing.CanBeSpread ? (_spot.Kind == SpotKind.Free ? "Shows a value." : "Shows the value, and connects to the link.", "") : thing.CanBeSpread ? ("Tab switches between one value and a spread.", "Type a value or a name: float 0.5, float Speed") : ($"{thing.Label}, {thing.Hint}.", thing.Text == null ? $"Type its name along: {thing.Words[0]} Foo" : "");
        else if (row.Kind == RowKind.Library) (first, second) = ("Adds it to this document, then lists what is in it.", "That can take a moment.");
        else if (row.Kind == RowKind.Filter && _rows.Count > 0) (first, second) = row.Filter.IsLibrary ? ("Shows only this library, until you remove it with Backspace.", "") : ("Shows only this category. Then you can also place all of it.", "Backspace goes back.");
        else if (row.Kind == RowKind.All) (first, second) = ($"{string.Join(", ", _filters.Select(f => f.Name))}, one block for each category.", "They run as soon as they are placed. One undo takes them back.");
        else (first, second) = ("Enter places it. Shift+Enter goes on with the next one.", "F1 shows its help patch, Ctrl+Enter opens vvvv's node browser.");
        painter.Text(first, area.Left, area.Top + 16, area.Width, 11);
        painter.Text(second, area.Left, area.Top + 32, area.Width, 10, alpha: 170);
        painter.Text(third, area.Left, area.Top + 47, area.Width, 10, alpha: 170);
    }

    /// <summary>The names with their types in pale. The one the link goes to stands out.</summary>
    static void DrawPinList(Painter painter, string label, ImmutableArray<IPinDefinitionSymbol> pins, string? linked, float x, float line, float width)
    {
        var end = x + width;
        x += painter.Text(label, x, line, width, 10, alpha: 110) + 7;
        var isFirst = true;
        foreach (var pin in pins.Where(Spot.IsShown).OrderByDescending(p => p.Name == linked))
        {
            if (end - x < 24)
            {
                painter.Text("\u2026", x, line, end - x, 10, alpha: 170);
                return;
            }
            var isLinked = pin.Name == linked;
            if (!isFirst) x += 9;
            isFirst = false;
            x += painter.Text(pin.Name, x, line, end - x, 10, isLinked, (byte)(isLinked ? 255 : 200), isLinked ? EditorTheme.Match : null) + 3;
            x += painter.Text(NameOf(pin.Type), x, line, end - x, 9, alpha: 110);
        }
        if (isFirst) painter.Text("nothing", x, line, end - x, 10, alpha: 110);
    }

    static string NameOf(ITypeSymbol? type)
    {
        if (type is not IConcreteTypeSymbol concrete) return "any";
        var name = concrete.Name.ToString();
        return concrete.Arguments.IsDefaultOrEmpty ? name : $"{name}<{string.Join(", ", concrete.Arguments.Select(NameOf))}>";
    }
}
