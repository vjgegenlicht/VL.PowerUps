using SkiaSharp;
using VL.PowerUps.Core;

namespace VL.PowerUps.FastTravel;

/// <summary>
/// Each column lists the process nodes in one patch, the next one those inside the selected node. Search results are a list.
/// </summary>
sealed class ColumnsView(FastTravelWindow window) : TravelView(window)
{
    const float RowHeight = 22, ResultHeight = 34, MinWidth = 150;

    readonly List<float> _scroll = new(); // of each column
    float _resultScroll, _width = MinWidth;
    int _first;

    public override string Name => "Columns";
    public override string Hint => "One column for each patch on the way";

    public override void Wheel(SKPoint at, float steps, bool isZoom)
    {
        if (IsSearching) _resultScroll += steps * RowHeight * 3;
        else if (_first + (int)(at.X / _width) is var column && column < _scroll.Count) _scroll[column] += steps * RowHeight * 3;
    }

    public override void Draw(Painter painter, SKCanvas canvas, SKRect area)
    {
        if (IsSearching) DrawResults(painter, area);
        else DrawColumns(painter, area);
    }

    void DrawColumns(Painter painter, SKRect area)
    {
        if (Selected is not { } last) return;
        var text = painter.Color;
        var way = last.Way;
        var here = Here?.Way;
        var count = way.Count + (Window.NodesIn(last).Count > 0 ? 1 : 0);
        var visible = Math.Max(1, (int)(area.Width / MinWidth));
        _width = area.Width / visible;
        _first = Math.Max(0, count - visible);
        while (_scroll.Count < count) _scroll.Add(0);
        _scroll.RemoveRange(count, _scroll.Count - count);

        for (var i = _first; i < count; i++)
        {
            var parent = i == 0 ? null : way[i - 1];
            var nodes = Window.NodesIn(parent);
            var selected = i < way.Count ? nodes.FindIndex(n => n.Id == way[i].Node.Id) : -1;
            var hereNode = here != null && i < here.Count && (parent == null || here[i].Parent?.IsSame(parent) == true) ? here[i].Node.Id : default;
            var left = (i - _first) * _width;
            var scroll = _scroll[i];
            if (Reveal && selected >= 0) scroll = ScrollTo(scroll, selected * RowHeight, RowHeight, area.Height);
            _scroll[i] = scroll = Math.Clamp(scroll, 0, Math.Max(0, nodes.Count * RowHeight + 4 - area.Height));
            if (i > _first) painter.Fill(new SKRect(left, area.Top, left + 1, area.Bottom), text.WithAlpha(30));

            for (var row = (int)(scroll / RowHeight); row < nodes.Count && row * RowHeight - scroll < area.Height; row++)
            {
                var node = nodes[row];
                var place = new Place(node, parent);
                var line = SKRect.Create(left + 4, area.Top + row * RowHeight - scroll, _width - 8, RowHeight - 1);
                var isFocused = row == selected && i == way.Count - 1;
                if (isFocused) painter.Fill(line, text, 3);
                else if (row == selected || Window.IsHovered(place)) painter.Fill(line, text.WithAlpha((byte)(row == selected ? 45 : 20)), 3);
                DrawNode(painter, node, line, isFocused, node.Id == hereNode, FastTravelWindow.NumberOf(nodes, row));
                Window.AddTarget(line, place);
            }
            Bar(painter, left + _width - 4, area.Top, area.Height, scroll, nodes.Count * RowHeight + 4);
        }
        Reveal = false;
    }

    void DrawNode(Painter painter, PlacedNode node, SKRect area, bool isFocused, bool isHere, string number)
    {
        var color = isFocused ? painter.Back : painter.Color;
        var patch = Map.Known(node.Target);
        var right = area.Right - 6;
        if (patch?.Nodes.Count > 0)
        {
            right -= painter.Measure("\u203a", 12, true);
            painter.Text("\u203a", right, area.MidY + 4, 20, 12, true, 160, color);
            if (patch.CountBelow is { } count)
            {
                var inside = FastTravelWindow.Short(count);
                right -= painter.Measure(inside, 9.5f) + 5;
                painter.Text(inside, right, area.MidY + 4, 50, 9.5f, alpha: 130, color: color);
            }
        }
        if (patch?.HasError == true) painter.Dot(right -= 7, area.MidY, 3, EditorTheme.Error);
        var x = area.Left + 6;
        if (isHere)
        {
            painter.Dot(x + 2, area.MidY, 3, EditorTheme.Match);
            x += 10;
        }
        x += painter.Text(node.Name, x, area.MidY + 4, right - x - 4, 11, isHere, color: color);
        if (number.Length > 0) painter.Text(number, x + 4, area.MidY + 4, right - x - 8, 9.5f, alpha: 130, color: color);
    }

    void DrawResults(Painter painter, SKRect area)
    {
        var results = Window.Results;
        if (Reveal) _resultScroll = ScrollTo(Window.ResultIndex == 0 ? 0 : _resultScroll, Window.ResultIndex * ResultHeight, ResultHeight, area.Height);
        Reveal = false;
        _resultScroll = Math.Clamp(_resultScroll, 0, Math.Max(0, results.Count * ResultHeight + 4 - area.Height));
        for (var i = (int)(_resultScroll / ResultHeight); i < results.Count && i * ResultHeight - _resultScroll < area.Height; i++)
        {
            var place = results[i];
            var line = SKRect.Create(4, area.Top + i * ResultHeight - _resultScroll, area.Width - 10, ResultHeight - 1);
            var isFocused = i == Window.ResultIndex;
            if (isFocused || Window.IsHovered(place)) painter.Fill(line, isFocused ? painter.Color : painter.Color.WithAlpha(20), 3);
            var color = isFocused ? painter.Back : painter.Color;
            var x = line.Left + 6;
            if (Map.Known(place.Node.Target)?.HasError == true)
            {
                painter.Dot(x + 2, line.Top + 11, 3, EditorTheme.Error);
                x += 10;
            }
            painter.Text(Window.NameOf(place), x, line.Top + 15, line.Width - 20, 11.5f, true, color: color);
            painter.Text(place.Parent != null ? (FastTravelWindow.WordFor(place.Node.Kind) is { Length: > 0 } word ? char.ToUpper(word[0]) + word[1..] + " in " : "") + Window.WayTo(place.Parent) : "Application", line.Left + 6, line.Top + 28, line.Width - 12, 9.5f, alpha: 160, color: color, fromStart: true);
            Window.AddTarget(line, place, i);
        }
        Bar(painter, area.Right - 4, area.Top, area.Height, _resultScroll, results.Count * ResultHeight + 4);
    }
}
