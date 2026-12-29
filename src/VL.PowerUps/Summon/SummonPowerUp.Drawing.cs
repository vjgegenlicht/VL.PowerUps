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
    const float Width = 460, RowHeight = 23, FieldHeight = 36, ShelfHeight = 27, KindsHeight = 24, FilterHeight = 27, InfoHeight = 76, PinGap = 20;

    /// <summary>Something to click, and what it says when the mouse is on it.</summary>
    readonly record struct Area(SKRect Box, string Hint, System.Action Run, string? Label = null)
    {
        public string Key => Label ?? Hint;
    }

    SKRect _box;
    float _head; // where the list starts
    int _visible;
    bool _hasFilters; // the line with the filters is open
    readonly List<Area> _areas = new();
    string? _hovered;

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
            var size = new SKSize(surface.ClientSize.Width / dpi, surface.ClientSize.Height / dpi);
            DrawGhost(canvas, painter, active, size);
            Draw(canvas, painter, size);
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

    const float NodeHeight = 19, NodeOffset = -9; // vvvv puts the middle of the first pin at the place

    /// <summary>A normal node at this place, or the one that gets replaced. The list keeps to it, so that nothing moves while typing.</summary>
    SKRect ReferenceArea(Func<PointF, SKPoint> on, float zoom)
    {
        if (_spot.Node is IPositionAndSizeable { } old)
        {
            var corner = on(old.Position);
            return SKRect.Create(corner.X, corner.Y, old.Bounds.Size.Width * zoom, Math.Max(NodeHeight, old.Bounds.Size.Height) * zoom);
        }
        var at = on(_place);
        return SKRect.Create(at.X - 3 * zoom, at.Y + NodeOffset * zoom, 60 * zoom, NodeHeight * zoom);
    }

    /// <summary>An IO box, a pad and a comment have a dot in front.</summary>
    static bool HasDot(in Row row) => row.Thing is { Kind: ThingKind.Box or ThingKind.Pad or ThingKind.Comment };

    /// <summary>Where the top is, seen from its place, and how high it is.</summary>
    static (float Offset, float Height) ShapeOf(in Row row)
    {
        if (row.Entry?.Kind == NodeKind.Region) return (0, 60);
        return HasDot(row) ? (-8, NodeHeight - 1) : row.Thing != null ? (0, NodeHeight) : (NodeOffset, NodeHeight);
    }

    /// <summary>A region before a node: vvvv puts its bottom at the place.</summary>
    bool IsHanging(in Row row) => row.Entry?.Kind == NodeKind.Region && _spot.Kind == SpotKind.Before;

    /// <summary>Where it goes. What is higher than a node goes up, so that its bottom is where that of a node would be.</summary>
    PointF PlaceOf(in Row row)
    {
        const float Bottom = NodeOffset + NodeHeight, Below = 20;
        if (_spot.Kind == SpotKind.Instead) return _place;
        if (IsHanging(row)) return new(_place.X, _place.Y + Bottom);
        var (offset, height) = ShapeOf(row);
        var rise = offset + height - Bottom;
        if (_isAbove || rise <= 0 || ActivePatch.Current is not { } active) return _place;
        var place = new PointF(_place.X, _place.Y - rise);
        // Not over the node the link comes from
        if (_spot.Source is { } source)
            foreach (var hub in active.Connectables)
                if (hub.DataHub.Identity == source.Identity) place.Y = Math.Min(_place.Y, Math.Max(place.Y, hub.Center.Y + Below));
        return ActivePatch.PatchAt(place)?.Identity == ActivePatch.PatchAt(_place)?.Identity ? place : _place;
    }

    void DrawGhost(SKCanvas canvas, Painter painter, ActivePatch active, SKSize size)
    {
        var zoom = active.View.ZoomFactor;
        var area = active.VisibleArea;
        SKPoint On(PointF place) => new((place.X - area.X) * zoom, (place.Y - area.Y) * zoom);

        var row = _current < _rows.Count ? _rows[_current] : default;
        var definition = row.Entry?.Definition;
        var node = ReferenceArea(On, zoom);
        var keep = node;
        // Into a link: what comes after it stays visible as well
        if (_spot is { Kind: SpotKind.Between, Sink: Pin { ParentNode: IPositionAndSizeable next } })
        {
            var below = On(next.Position);
            var end = below.Y + next.Bounds.Size.Height * zoom;
            if (end > node.Bottom && end - node.Bottom < 200) keep.Bottom = end;
        }
        Lay(size, keep);
        if (row.Entry == null && row.Thing == null) return;

        var width = definition != null ? WidthOf(definition) : row.Thing!.Kind == ThingKind.Frame ? 200 : 60;
        var ghost = SKRect.Create(node.Left, node.Top, Math.Max(width * zoom, _spot.Node != null ? node.Width : 0), node.Height);
        if (_spot.Node == null)
        {
            var (offset, height) = ShapeOf(row);
            var at = On(PlaceOf(row));
            if (row.Thing != null) ghost.Offset((HasDot(row) ? 7 : 0) * zoom + at.X - node.Left, 0);
            else if (row.Entry!.Kind == NodeKind.Region) ghost.Offset(at.X - node.Left, 0);
            // The bottom stays where it is, next to the list. What is higher grows away from it.
            if (_isAbove) ghost.Bottom = ghost.Top + height * zoom;
            else ghost.Top = IsHanging(row) ? ghost.Bottom - height * zoom : Math.Min(at.Y + offset * zoom, ghost.Bottom - 6 * zoom);
        }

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
        return;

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

    const float Edge = 4, BelowRows = 6;
    SKPoint _corner;
    bool _isAbove; // the list is above the place

    float InfoFor(SKSize size) => size.Height > 300 ? InfoHeight : 0;
    /// <summary>How many rows fit when everything above them is open.</summary>
    int Fitting(SKSize size) => Math.Clamp((int)((size.Height - FullHead - InfoFor(size) - 12) / RowHeight), 1, MaxRows);
    const float FullHead = FieldHeight + ShelfHeight + KindsHeight + FilterHeight + 3;

    /// <summary>
    /// Finds the upper left corner of the list: below the node, or above it if there is more space. It only depends on the place
    /// and the window, never on what is in the list. So the field one types in stays where it is.
    /// </summary>
    void Lay(SKSize size, SKRect node)
    {
        const float Distance = 14, NodeSpace = 160;
        var width = Math.Min(Width, size.Width - 2 * Edge);
        var full = FullHead + Fitting(size) * RowHeight + InfoFor(size) + BelowRows;
        _isAbove = node.Bottom + Distance + full > size.Height - Edge && node.Top - Distance - full >= Edge;
        var top = _isAbove ? node.Top - Distance - full : node.Bottom + Distance;
        _corner = new(Math.Clamp(node.Left - 12, Edge, Math.Max(Edge, size.Width - width - Edge)), Math.Clamp(top, Edge, Math.Max(Edge, size.Height - full - Edge)));
        // In a small window it can be too high for both. Then beside the node, if there is space.
        if (_corner.Y >= node.Bottom || _corner.Y + full <= node.Top) return;
        var right = node.Left + Math.Max(node.Width, NodeSpace) + Distance;
        if (right + width <= size.Width - Edge) _corner.X = right;
        else if (node.Left - Distance - width >= Edge) _corner.X = node.Left - Distance - width;
    }

    void Draw(SKCanvas canvas, Painter painter, SKSize size)
    {
        _areas.Clear();
        var width = Math.Min(Width, size.Width - 2 * Edge);
        var info = InfoFor(size);
        _head = FieldHeight + (HasShelf ? ShelfHeight : 0) + KindsHeight + (_hasFilters ? FilterHeight : 0) + 3;
        _visible = Math.Clamp(Shown, 1, Fitting(size));
        if (_current < _first) _first = _current;
        if (_current >= _first + _visible) _first = _current - _visible + 1;
        if (_first == 1 && _rows[0].Kind == RowKind.Title && _current < _visible) _first = 0;
        var height = _head + _visible * RowHeight + info + BelowRows;
        _box = SKRect.Create(_corner.X, _corner.Y, width, height);
        for (var i = 3; i > 0; i--) painter.Fill(SKRect.Create(_box.Left - i, _box.Top - i + 2, width + 2 * i, height + 2 * i), SKColors.Black.WithAlpha(18), 9 + i);
        // A bit lighter than the patch, so that it lies above it
        painter.Fill(_box, Painter.Mix(painter.Back, SKColors.White, painter.Back.Red > 127 ? 0.5f : 0.06f), 9);
        painter.Frame(_box, painter.Color.WithAlpha(90), 9);

        DrawField(painter);
        var y = _box.Top + FieldHeight;
        if (HasShelf)
        {
            DrawShelf(painter, y);
            y += ShelfHeight;
        }
        DrawKinds(canvas, painter, y);
        if (_hasFilters) DrawFilters(painter, y + KindsHeight);
        painter.Fill(SKRect.Create(_box.Left + 1, _box.Top + _head - 2, width - 2, 1), painter.Color.WithAlpha(35));

        var isNumbered = Control.ModifierKeys == Keys.Control;
        var number = 0;
        canvas.Save();
        canvas.ClipRect(SKRect.Create(_box.Left, _box.Top + _head, width, _visible * RowHeight));
        for (var i = 0; i < _visible && _first + i < _rows.Count; i++)
        {
            var area = SKRect.Create(_box.Left + 4, _box.Top + _head + i * RowHeight, width - 10, RowHeight);
            if (_rows[_first + i].Kind != RowKind.Title) number++;
            DrawRow(canvas, painter, _rows[_first + i], area, _first + i == _current, isNumbered && number < 10 ? number : 0);
        }
        canvas.Restore();
        if (_rows.Count > _visible)
        {
            var track = _visible * RowHeight - 4;
            var length = Math.Max(14, track * _visible / _rows.Count);
            painter.Fill(SKRect.Create(_box.Right - 5, _box.Top + _head + 2 + (track - length) * _first / (_rows.Count - _visible), 2.5f, length), painter.Color.WithAlpha(90), 1);
        }
        if (info > 0) DrawInfo(painter, SKRect.Create(_box.Left + 12, _box.Bottom - info - 2, width - 24, info));
    }

    /// <summary>A name in a pill. It is filled if it is on.</summary>
    static SKRect Pill(Painter painter, string name, float x, float y, float height, float max, bool isOn, float size = 11, bool isBold = true, float right = 0, bool isPale = false)
    {
        var pill = SKRect.Create(x, y, Math.Min(painter.Measure(name, size, isBold) + 16 + right, max), height);
        painter.Fill(pill, isOn ? EditorTheme.Match : painter.Color.WithAlpha(16), height / 2);
        if (!isOn) painter.Frame(pill, painter.Color.WithAlpha(55), height / 2);
        painter.Text(name, pill.Left + 8, pill.MidY + size * 0.36f, pill.Width - 14 - right, size, isBold, (byte)(isOn ? 255 : isPale ? 80 : 170), isOn ? SKColors.Black : null, fromStart: true);
        return pill;
    }

    /// <summary>Where it goes, and what is typed.</summary>
    void DrawField(Painter painter)
    {
        var x = _box.Left + 12;
        var line = _box.Top + FieldHeight / 2 + 5.5f;
        if (_spot.Kind != SpotKind.Free)
        {
            var pill = Pill(painter, _spot.Label, x, _box.Top + 8, FieldHeight - 16, _box.Width * 0.42f, false);
            if (_handler == null) _areas.Add(new(pill, "Click, and it is just placed. Alt+C goes through all the places.", Leave));
            x = pill.Right + 8;
        }
        if (_text.Length > 0) x += painter.Text(_text, x, line, _box.Right - x - 90, 15, true, fromStart: true) + 1;
        painter.Fill(SKRect.Create(x, _box.Top + 9, 1.5f, FieldHeight - 18), EditorTheme.Match);
        var right = _message ?? (!_isReady ? "reading\u2026" : _chosen.Count > 0 ? $"{_chosen.Count} chosen" : _text.Length > 0 && _rows.Count == 0 ? "nothing found" : _found.Count > 0 ? $"{_found.Count:N0}" : "");
        var rightWidth = painter.Measure(right, 10.5f);
        var space = _box.Right - 12 - rightWidth - x - 8;
        if (space > 0) painter.Text(right, _box.Right - 12 - rightWidth, line - 1, rightWidth + 2, 10.5f, alpha: 140, color: _chosen.Count > 0 && _message == null ? EditorTheme.Match : null);
        if (_text.Length > 0 || _message != null) return;
        var hint = _kind == NodeKind.New ? "What should it be?" : _kind == NodeKind.Starred ? "Search your favorites" : Inside is { } inside ? $"Search {ShortName(inside)}" : _filters.Count > 0 ? _shelf!.Bank > 0 ? $"Search bank {_shelf.Bank}" : "Search all that is on" : _spot.Kind == SpotKind.Instead ? "Another node" : "Node, value or library";
        painter.Text(hint, x + 5, line, space - 5, 14, alpha: 85);
    }

    /// <summary>VL.Fuse and then the folder in it. The way in between is in the list.</summary>
    static string ShortName(Filter filter)
    {
        if (!filter.IsPlace) return filter.Name;
        var last = filter.Category[(filter.Category.LastIndexOf('.') + 1)..];
        return filter.IsLibrary ? filter.Library : filter.Library.Length == 0 ? last : $"{filter.Library} \u203a {last}";
    }

    /// <summary>The banks, then what is in the one that is on. A click switches a label on or off.</summary>
    void DrawShelf(Painter painter, float y)
    {
        const float Gap = 5, Close = 12, Size = 19;
        var shelf = _shelf!;
        var x = _box.Left + 12;
        for (var bank = 1; bank <= Shelf.Banks; bank++)
        {
            var (number, key) = (bank, $"bank{bank}");
            var button = SKRect.Create(x, y + 2, Size, Size);
            var labels = shelf.LabelsOf(bank);
            var isOn = shelf.Bank == bank;
            if (isOn) painter.Fill(button, EditorTheme.Match, 4);
            else if (labels.Count > 0 || _hovered == key) painter.Fill(button, painter.Color.WithAlpha((byte)(_hovered == key ? 45 : 22)), 4);
            var name = $"{bank}";
            painter.Text(name, button.MidX - painter.Measure(name, 11, true) / 2, button.MidY + 4, Size, 11, true, (byte)(isOn ? 255 : labels.Count > 0 ? 200 : 75), isOn ? SKColors.Black : null);
            var what = labels.Count > 0 ? string.Join(", ", labels.Select(l => ShortName(l.Filter))) : "empty. What you add while it is on stays in it";
            _areas.Add(new(button, isOn ? $"Click for all nodes. Alt+{NameOfBesideOne()}, or Alt+{bank}" : $"Bank {bank}: {what}. Alt+{bank}", () => SwitchBank(number), key));
            x += Size + 3;
        }
        x += 7;

        var isNumbered = _isRemoving || (Control.ModifierKeys & (Keys.Alt | Keys.Shift)) == (Keys.Alt | Keys.Shift);
        var names = _labels.Select((l, i) => (isNumbered ? $"{i + 1}  " : "") + ShortName(l.Filter)).ToList();
        if (_inside is { } looked) names.Add("\u203a " + ShortName(looked));
        if (names.Count == 0)
        {
            painter.Text(shelf.Bank == 0 ? "All nodes" : "Empty: type a library, a category or >type, then Tab", x, y + 15.5f, _box.Right - x - 12, 10.5f, alpha: 120);
            return;
        }
        // Short ones keep their size, the long ones share the rest
        var widths = names.ConvertAll(n => painter.Measure(n, 11, true) + 16 + Close);
        var space = _box.Right - 12 - x - Gap * (names.Count - 1);
        var max = space;
        foreach (var (width, i) in widths.Order().Select((w, i) => (w, i)))
        {
            max = space / (names.Count - i);
            if (width > max) break;
            space -= width;
            max = float.MaxValue;
        }
        for (var i = 0; i < names.Count; i++)
        {
            if (i == _labels.Count)
            {
                // Where one only looks around. It isn't in the bank, but the plus puts it there.
                var folder = Pill(painter, names[i], x, y + 2, ShelfHeight - 8, max, false, right: Close);
                painter.Frame(folder, EditorTheme.Match, folder.Height / 2);
                painter.Text("+", folder.Right - Close - 2, folder.MidY + 4.5f, 12, 13, true, (byte)(_hovered == "keep" ? 255 : 150));
                _areas.Add(new(folder, $"You are looking into {_inside!.Value.Name}. Click or Alt+F keeps it as a filter.", KeepInside, "keep"));
                return;
            }
            var label = _labels[i];
            var isHere = IsHere(label);
            var isOn = label.IsOn && isHere && (_inside == null || !label.Filter.IsPlace);
            var pill = Pill(painter, names[i], x, y + 2, ShelfHeight - 8, max, isOn, right: Close, isPale: !isHere);
            var close = SKRect.Create(pill.Right - Close - 5, pill.Top, Close + 5, pill.Height);
            var key = $"label{i}";
            painter.Text("\u00d7", close.Left + 4, pill.MidY + 4.5f, 12, 13, true, (byte)(_hovered == key + "x" ? 255 : 90), isOn ? SKColors.Black : null);
            _areas.Add(new(close, "Removes it from the bank. Alt+X, and Alt+Z undoes it", () => RemoveLabel(label), key + "x"));
            _areas.Add(new(pill, !isHere ? $"{label.Filter.Name}: this document has none of it, so it doesn't count here." : $"{label.Filter.Name}: click to {(label.IsOn ? "leave it out" : "look in there too")}. Alt+Shift+{i + 1}", () => SwitchLabel(label), key));
            x = pill.Right + Gap;
        }
    }

    void DrawKinds(SKCanvas canvas, Painter painter, float y)
    {
        var x = _box.Left + 12;
        foreach (var kind in s_kinds)
        {
            var isOn = kind == _kind;
            var isPossible = kind == NodeKind.New ? _things.Count > 0 : _patch is { IsDataflow: true };
            var alpha = (byte)(isOn ? 255 : !isPossible ? 50 : _hovered == kind.ToString() ? 220 : 135);
            var length = 12f;
            if (kind == NodeKind.Starred) DrawIcon(canvas, s_star, x, y + 5, 12, painter.Color.WithAlpha(alpha), isOn);
            else length = painter.Text(kind.ToString(), x, y + 15, 90, 11, isOn, alpha);
            if (isOn) painter.Fill(SKRect.Create(x, y + 19, length, 2.5f), EditorTheme.Match, 1);
            var hint = kind switch
            {
                NodeKind.All => "Everything.",
                NodeKind.Starred => "Your favorites. Ctrl+D gives a node a star, or a click on its star.",
                NodeKind.Process => "Nodes that remember something from frame to frame.",
                NodeKind.Operation => "Nodes that only calculate.",
                NodeKind.Type => "What belongs to a class, record or interface.",
                NodeKind.Region => "Regions, like ForEach and If.",
                _ => "IO boxes, pins, pads, comments and new definitions."
            };
            if (isPossible) _areas.Add(new(SKRect.Create(x - 6, y, length + 12, KindsHeight), hint, () => Show(kind), kind.ToString()));
            x += length + 14;
        }
        if (_shelf == null || _patch is not { IsDataflow: true }) return;
        // Tells if it changes anything, also while the line is closed
        var isChanged = _shelf.Shown[1..].Contains(true);
        var button = SKRect.Create(_box.Right - 34, y, 26, KindsHeight - 2);
        DrawIcon(canvas, s_funnel, button.Left + 7, y + 5, 12, isChanged ? EditorTheme.Match : painter.Color.WithAlpha((byte)(_hasFilters || _hovered == "funnel" ? 255 : 135)), _hasFilters || isChanged);
        _areas.Add(new(button, "Advanced, experimental and obsolete nodes, and types of pins. Ctrl+F", SwitchFilters, "funnel"));
    }

    void SwitchFilters()
    {
        _hasFilters = !_hasFilters;
        _surface?.Invalidate();
    }

    void DrawFilters(Painter painter, float y)
    {
        var x = _box.Left + 12;
        x += painter.Text("Also list", x, y + 16, 80, 10, alpha: 130) + 7;
        foreach (var aspect in new[] { Aspect.Advanced, Aspect.Experimental, Aspect.Obsolete })
        {
            var count = _index?.Aspects[(int)aspect] ?? 0;
            var pill = Pill(painter, $"{NameOf(aspect)} {count:N0}", x, y + 3, 19, 130, _shelf!.Shown[(int)aspect], 10, false);
            _areas.Add(new(pill, aspect switch
            {
                Aspect.Advanced => "Low level nodes. Their authors think that you rarely need them. F2",
                Aspect.Experimental => "They may change or go away in a later version. F3",
                _ => "Old ones, there is something better by now. F4"
            }, () => SwitchAspect(aspect)));
            x = pill.Right + 5;
        }
        x += 8;
        foreach (var (name, sign, hint) in new[] { ("< takes", '<', "Only nodes with an input of a type: <texture"), ("> gives", '>', "Only nodes with an output of a type: >spread") })
        {
            if (x + 50 > _box.Right - 6) return;
            var pill = Pill(painter, name, x, y + 3, 19, 70, _text.Contains(sign), 10, false);
            _areas.Add(new(pill, hint, () => SetText(_text.Length == 0 || _text.EndsWith(' ') ? _text + sign : $"{_text} {sign}")));
            x = pill.Right + 5;
        }
    }

    // ---- Icons, in a box of 12 x 12

    static readonly SKPath s_star = SKPath.ParseSvgPathData("M6 0.6 L7.6 4.2 L11.6 4.6 L8.6 7.2 L9.5 11.2 L6 9.1 L2.5 11.2 L3.4 7.2 L0.4 4.6 L4.4 4.2 Z"),
        s_funnel = SKPath.ParseSvgPathData("M0.8 1.5 L11.2 1.5 L7.3 6.4 L7.3 10.8 L4.7 9.4 L4.7 6.4 Z"),
        s_folder = SKPath.ParseSvgPathData("M0.8 2 L4.6 2 L5.8 3.4 L11.2 3.4 L11.2 10.4 L0.8 10.4 Z"),
        s_library = SKPath.ParseSvgPathData("M6 0.7 L11 3.3 L11 8.8 L6 11.4 L1 8.8 L1 3.3 Z M1 3.3 L6 6 L11 3.3 M6 6 L6 11.4"),
        s_process = SKPath.ParseSvgPathData("M1 3 L11 3 L11 9 L1 9 Z"),
        s_region = SKPath.ParseSvgPathData("M1 1 L11 1 L11 11 L1 11 Z M1 3.2 L11 3.2 M1 8.8 L11 8.8"),
        s_type = SKPath.ParseSvgPathData("M6 0.8 L11.2 6 L6 11.2 L0.8 6 Z"),
        s_plus = SKPath.ParseSvgPathData("M6 1.5 L6 10.5 M1.5 6 L10.5 6"),
        s_back = SKPath.ParseSvgPathData("M7.5 1.8 L3.3 6 L7.5 10.2"),
        s_cloud = SKPath.ParseSvgPathData("M6 0.8 L6 8 M2.8 5 L6 8.2 L9.2 5 M1 11 L11 11"),
        s_dots = SKPath.ParseSvgPathData("M1.5 6 L2.5 6 M5.5 6 L6.5 6 M9.5 6 L10.5 6");

    static void DrawIcon(SKCanvas canvas, SKPath icon, float x, float y, float size, SKColor color, bool isFilled)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color, IsStroke = !isFilled, StrokeWidth = 1.2f, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(size / 12);
        canvas.DrawPath(icon, paint);
        canvas.Restore();
    }

    void DrawRow(SKCanvas canvas, Painter painter, Row row, SKRect area, bool isCurrent, int number)
    {
        var line = area.MidY + 4.5f;
        if (row.Kind == RowKind.Title)
        {
            var length = painter.Text(row.Note!, area.Left + 8, line + 1, area.Width - 20, 10, true, 120);
            painter.Fill(SKRect.Create(area.Left + 16 + length, area.MidY + 1, area.Width - length - 24, 1), painter.Color.WithAlpha(25));
            return;
        }
        if (isCurrent)
        {
            painter.Fill(area, EditorTheme.Match.WithAlpha(55), 5);
            painter.Fill(SKRect.Create(area.Left, area.Top + 4, 3, area.Height - 8), EditorTheme.Match, 1.5f);
        }
        var x = area.Left + 28;
        var right = area.Right - 8;
        var pale = painter.Color.WithAlpha(150);
        var (icon, isFilled) = row.Kind switch
        {
            RowKind.Filter => row.Filter.Sort switch { FilterSort.Star => (s_star, true), FilterSort.Place => (row.Filter.IsLibrary ? s_library : s_folder, false), _ => (s_funnel, false) },
            RowKind.Library => (row.Library!.IsInstalled ? s_plus : s_cloud, false),
            RowKind.All => (s_plus, false),
            RowKind.Up => (s_back, false),
            RowKind.Aspect => (s_dots, false),
            RowKind.Thing => (s_plus, false),
            _ => row.Entry!.Kind switch { NodeKind.Process => (s_process, true), NodeKind.Region => (s_region, false), NodeKind.Type => (s_type, false), _ => (s_process, false) }
        };
        var chosen = row.Entry is { } marked ? _chosen.FindIndex(e => e.Id == marked.Id) : -1;
        if (number > 0) painter.Text($"{number}", area.Left + 11, line, 14, 12, true, color: EditorTheme.Match);
        else if (chosen >= 0)
        {
            painter.Fill(SKRect.Create(area.Left + 6, area.MidY - 8, 16, 16), EditorTheme.Match, 4);
            var place = $"{chosen + 1}";
            painter.Text(place, area.Left + 14 - painter.Measure(place, 10, true) / 2, area.MidY + 3.6f, 16, 10, true, color: SKColors.Black);
        }
        else DrawIcon(canvas, icon, area.Left + 9, area.MidY - 5.5f, 11, painter.Color.WithAlpha((byte)(row.Entry is { IsAside: true } ? 80 : isCurrent ? 230 : 130)), isFilled);

        switch (row.Kind)
        {
            case RowKind.Filter:
                var isStep = _text.Length == 0;
                x += painter.Text(isStep ? row.Note ?? row.Filter.Name : $"Only {row.Filter.What}", x, line, area.Width - 150, 12.5f, isStep) + 8;
                if (row.Filter.IsLibrary && _shelf!.IsNew(row.Filter.Library)) x += New(x);
                if (row.Filter.IsLibrary && row.Filter.Library == _own) painter.Text("this document", x, line, right - x - 60, 10.5f, alpha: 150);
                var end = isStep ? $"{row.Filter.Count:N0}" : $"{row.Filter.Count:N0} nodes, Tab";
                painter.Text(end, right - 14 - painter.Measure(end, 10.5f), line, 120, 10.5f, alpha: 130);
                painter.Text("\u203a", right - 7, line, 12, 14, color: pale);
                return;
            case RowKind.Library:
                x += painter.Text(row.Library!.Id, x, line, area.Width - 190, 12.5f, true) + 8;
                if (row.Library.IsInstalled && _shelf!.IsNew(row.Library.Id)) x += New(x);
                var state = _asked == row.Library.Id ? "Enter again downloads it" : row.Library.IsInstalled ? "add to this document" : "not installed, on nuget.org";
                painter.Text(state, Math.Max(x, right - painter.Measure(state, 10.5f)), line, right - x, 10.5f, alpha: 150, color: _asked == row.Library.Id ? EditorTheme.Match.WithAlpha(255) : null);
                return;
            case RowKind.All:
                painter.Text($"Place all {Together.Count()}", x, line, area.Width - 40, 12.5f);
                return;
            case RowKind.Up:
                painter.Text(row.Note!, x, line, area.Width - 40, 12, alpha: 170);
                return;
            case RowKind.Aspect:
                painter.Text($"List {row.Note} too", x, line, area.Width - 40, 12, alpha: 170);
                return;
            case RowKind.Thing:
                DrawThing(painter, row.Thing!, area, x, line, isCurrent);
                return;
        }

        var entry = row.Entry!;
        var hasStar = _shelf!.HasStar(entry.Id);
        if (hasStar || isCurrent)
        {
            var isHovered = isCurrent && _hovered == "star";
            DrawIcon(canvas, s_star, right - 11, area.MidY - 6, 12, hasStar ? EditorTheme.Match : painter.Color.WithAlpha((byte)(isHovered ? 255 : 110)), hasStar || isHovered);
            if (isCurrent) _areas.Add(new(SKRect.Create(right - 18, area.Top, 26, area.Height), hasStar ? "Takes the star away. Ctrl+D" : "Makes it a favorite. Ctrl+D", () => SwitchStar(entry), "star"));
        }
        right -= 19;
        // Which library, unless that's clear
        if (Inside is not { Library.Length: > 0 } inside || !inside.Has(entry))
        {
            var library = entry.Library.StartsWith("VL.", StringComparison.Ordinal) ? entry.Library[3..] : entry.Library;
            right -= painter.Text(library, right - Math.Min(90, painter.Measure(library, 10)), line, 90, 10, alpha: 110) + 10;
        }
        if (entry.IsAside)
        {
            var aspect = NameOf(entry.Aspect);
            var length = painter.Measure(aspect, 9) + 10;
            painter.Frame(SKRect.Create(right - length, area.MidY - 7, length, 14), painter.Color.WithAlpha(70), 7);
            painter.Text(aspect, right - length + 5, area.MidY + 3.2f, length, 9, alpha: 150);
            right -= length + 8;
        }
        // The part that was typed stands out
        var text = _search?.Words ?? "";
        var available = Math.Min(right - x, area.Width * 0.6f);
        var at = _text.Length == 0 || text.Length == 0 ? -1 : entry.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        if (at >= 0 && painter.Measure(entry.Name, 12.5f, true) <= available)
        {
            var start = x + painter.Measure(entry.Name[..at], 12.5f, true);
            painter.Fill(SKRect.Create(start - 1, area.MidY - 7.5f, painter.Measure(entry.Name.Substring(at, text.Length), 12.5f, true) + 2, 15), EditorTheme.Match.WithAlpha((byte)(isCurrent ? 90 : 60)), 3);
        }
        x += painter.Text(entry.Name, x, line, available, 12.5f, true, (byte)(entry.IsAside ? 170 : 255)) + 8;
        painter.Text(row.Note ?? entry.Category, x, line, right - x, 10.5f, alpha: 140, fromStart: row.Note == null);

        float New(float left)
        {
            painter.Fill(SKRect.Create(left, area.MidY - 7, 28, 14), EditorTheme.Output, 7);
            painter.Text("new", left + 5, area.MidY + 3.4f, 28, 9.5f, true, color: SKColors.White);
            return 34;
        }
    }

    void DrawThing(Painter painter, Thing thing, SKRect area, float x, float line, bool isCurrent)
    {
        x += painter.Text(thing.Label, x, line, area.Width * 0.4f, 12.5f, true) + 8;
        if ((thing.Text ?? thing.ValueText) is { } detail) x += painter.Text(detail, x, line, area.Width * 0.4f, 12.5f, color: EditorTheme.Match) + 8;
        var right = area.Right - 8;
        if (thing.CanBeSpread && (isCurrent || thing.IsSpread))
        {
            // The switch, for Tab or a click
            var (one, many) = (painter.Measure("one", 10, true) + 14, painter.Measure("spread", 10, true) + 14);
            var all = SKRect.Create(right - one - many, area.Top + 3, one + many, area.Height - 6);
            painter.Fill(all, painter.Back, 8);
            painter.Fill(thing.IsSpread ? SKRect.Create(all.Left + one, all.Top, many, all.Height) : SKRect.Create(all.Left, all.Top, one, all.Height), EditorTheme.Match, 8);
            painter.Frame(all, painter.Color.WithAlpha(90), 8);
            painter.Text("one", all.Left + 7, area.MidY + 3.6f, one, 10, true, color: thing.IsSpread ? null : SKColors.Black);
            painter.Text("spread", all.Left + one + 7, area.MidY + 3.6f, many, 10, true, color: thing.IsSpread ? SKColors.Black : null);
            if (isCurrent) _areas.Add(new(all, "One value, or a spread of them. Tab", SwitchSpread, "spread"));
            right = all.Left - 8;
        }
        painter.Text(thing.Hint, x, line, right - x, 10.5f, alpha: 140);
    }

    /// <summary>What the line does, or what is under the mouse. And the keys that help right now.</summary>
    void DrawInfo(Painter painter, SKRect area)
    {
        painter.Fill(SKRect.Create(area.Left - 11, area.Top, area.Width + 22, 1), painter.Color.WithAlpha(35));
        if (HeldKeys is { } held)
        {
            // Three rows of three
            for (var i = 0; i < held.Length; i++)
            {
                var x = area.Left + i % 3 * (area.Width / 3 + 4);
                var line = area.Top + 20 + i / 3 * 21;
                x += painter.Text(held[i].Key, x, line, area.Width / 3, 11, true, color: EditorTheme.Match) + 6;
                painter.Text(held[i].What, x, line, area.Left + (i % 3 + 1) * (area.Width / 3 + 4) - x - 4, 10.5f, alpha: 190);
            }
            return;
        }
        var row = _current < _rows.Count ? _rows[_current] : default;
        var (first, second, keys) = ("", "", "Enter  opens it      Backspace  back");
        if (row.Entry is { Definition: var definition } entry)
        {
            var kind = entry.Kind == NodeKind.Type ? $"Belongs to {definition.ContainingType?.Name.ToString().Split('`')[0]}," : entry.Kind.ToString();
            first = $"{kind} from {entry.Library}{(entry.Variants > 1 ? $", {entry.Variants} variants" : "")}";
            if (definition.Summary?.ReplaceLineEndings(" ").Trim() is { Length: > 0 } summary) first = summary;
            keys = _chosen.Count > 0 ? "Enter  places all that are chosen      Ctrl+Space  chooses more" : _spot.Kind switch
            {
                SpotKind.Instead => "Enter  swaps      Ctrl+D  star      F1  help",
                SpotKind.Between => "Enter  puts it in between      Ctrl+D  star      F1  help",
                SpotKind.Before => "Enter  connects      Ctrl+D  star      F1  help",
                _ => "Enter  places      Shift+Enter  and goes on      F1  help      Hold Ctrl or Alt  more keys"
            };
            var pins = _spot.PinsFor(entry);
            DrawPinList(painter, "In", definition.Inputs, pins?.Input, area.Left, area.Top + 34, area.Width);
            DrawPinList(painter, "Out", definition.Outputs, pins?.Output, area.Left, area.Top + 49, area.Width);
        }
        else if (row.Thing is { } thing)
        {
            keys = thing.CanBeSpread ? "Enter  places      Tab  one or spread" : "Enter  places";
            (first, second) = thing.CanBeSpread ? ("Shows and sets a value.", "Type a value or a name along: float 0.5, float Speed")
                : thing.Kind == ThingKind.Box ? (_spot.Kind == SpotKind.Free ? "Shows a value." : "Shows the value, and connects to the link.", "") : ($"{thing.Label}, {thing.Hint}.", thing.Text == null ? $"Type its name along: {thing.Words[0]} Foo" : "");
        }
        else if (row.Library is { } library)
        {
            first = library.About.Length > 0 ? library.About : library.Id;
            second = library.IsInstalled ? "It is installed. Enter adds it to this document." : _asked == library.Id ? "Press Enter again to download it from nuget.org and add it to this document." : "It isn't installed. vvvv can get it from nuget.org.";
            keys = library.IsInstalled ? "Enter  adds it" : "Enter  asks first";
        }
        else if (row.Kind == RowKind.Filter && _text.Length == 0) (first, second, keys) = ($"Looks into {row.Filter.Name}.", "Tab keeps it as a filter instead, then you start in there the next time.", "Enter  looks into it      Tab  keeps it      Backspace  back");
        else if (row.Kind == RowKind.Filter) (first, second, keys) = ($"Lists only {row.Filter.What}, and keeps that as a filter.", _shelf!.Bank > 0 ? $"It stays in bank {_shelf.Bank}, also when you close this." : _shelf.HasEmpty ? "It goes into the first empty bank, and stays there when you close this." : "All banks are in use, so it is only for now. Alt+1 to 4 opens one first.", "Tab  or  Enter  keeps it");
        else if (row.Kind == RowKind.All) (first, second, keys) = ("One block for each category. One undo takes them back.", "They run as soon as they are placed.", "Enter  places them");
        else if (row.Kind == RowKind.Aspect) (first, second, keys) = ("vvvv hides them too at first. Ctrl+F shows this filter.", "", "Enter  lists them");
        else if (row.Kind == RowKind.Up) (first, keys) = ("One step out of here.", "Backspace  does the same");
        else if (_kind == NodeKind.Starred) (first, second, keys) = ("No favorites here yet.", "Ctrl+D gives a node a star, or click the star at the end of its line.", "");
        else if (_isReady) (first, second, keys) = ("Nothing with that name.", "", "Backspace  back      Ctrl+Enter  vvvv's node browser");
        else keys = "";

        if (_hovered != null && _areas.Find(a => a.Key == _hovered) is { Hint: { } hint }) (first, second) = (hint, "");
        painter.Text(first, area.Left, area.Top + 18, area.Width, 11.5f);
        painter.Text(second, area.Left, area.Top + 34, area.Width, 10.5f, alpha: 170);
        painter.Text(keys, area.Left, area.Bottom - 7, area.Width, 9.5f, alpha: 105);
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

    internal static string NameOf(ITypeSymbol? type)
    {
        if (type is not IConcreteTypeSymbol concrete) return "any";
        var name = concrete.Name.ToString();
        return concrete.Arguments.IsDefaultOrEmpty ? name : $"{name}<{string.Join(", ", concrete.Arguments.Select(NameOf))}>";
    }
}
