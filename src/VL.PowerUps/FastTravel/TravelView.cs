using SkiaSharp;
using VL.Core;
using VL.PowerUps.Core;

namespace VL.PowerUps.FastTravel;

/// <summary>
/// One way to show and walk through the application. The window does everything around it: search field, going there, coming back.
/// To try another idea, derive from this and add it to the list in <see cref="FastTravelWindow"/>.
/// </summary>
abstract class TravelView(FastTravelWindow window)
{
    protected FastTravelWindow Window => window;
    protected AppMap Map => window.Map;
    protected Place? Here => window.Here;
    protected Place? Selected => window.Selected;
    protected bool IsSearching => window.Query.Length > 0;

    public abstract string Name { get; }
    public abstract string Hint { get; }
    /// <summary>Leaves space for the picture of the selected patch.</summary>
    public virtual bool HasPreview => true;

    /// <summary>Draws into the area, in device independent pixels. While searching it shows the results.</summary>
    public abstract void Draw(Painter painter, SKCanvas canvas, SKRect area);

    /// <summary>Make sure that what is selected can be seen, the next time it draws.</summary>
    public bool Reveal { get; set; } = true;

    /// <summary>Runs on each frame. Returns true if it has to be drawn again.</summary>
    public virtual bool Animate() => false;

    public virtual void Wheel(SKPoint at, float steps, bool isZoom) { }

    /// <summary>Dragging with the left button.</summary>
    public virtual void Drag(SKPoint distance) { }

    /// <summary>An arrow key, while not searching.</summary>
    public virtual void Move(Keys key)
    {
        if (Selected is not { } selected) return;
        switch (key)
        {
            case Keys.Up: Window.Select(Sibling(selected, -1)); break;
            case Keys.Down: Window.Select(Sibling(selected, 1)); break;
            case Keys.PageUp: Window.Select(Sibling(selected, -10)); break;
            case Keys.PageDown: Window.Select(Sibling(selected, 10)); break;
            case Keys.Left when selected.Parent is { } outer: Window.Select(outer); break;
            case Keys.Right when FirstInside(selected) is { } inner: Window.Select(inner); break;
        }
    }

    Place Sibling(Place place, int steps)
    {
        var nodes = Window.NodesIn(place.Parent);
        if (nodes.Count == 0) return place;
        return new Place(nodes[Math.Clamp(nodes.FindIndex(n => n.Id == place.Node.Id) + steps, 0, nodes.Count - 1)], place.Parent);
    }

    /// <summary>Towards where the user is, if that lies this way.</summary>
    protected Place? FirstInside(Place place) =>
        Here?.Way.Find(p => p.Parent?.IsSame(place) == true) ?? (Window.NodesIn(place) is [var first, ..] ? new Place(first, place) : null);

    protected static float ScrollTo(float scroll, float from, float size, float space) =>
        from < scroll ? from : from + size > scroll + space ? from + size - space + 4 : scroll;

    protected static void Bar(Painter painter, float x, float top, float space, float scroll, float content)
    {
        if (content <= space) return;
        var length = Math.Max(16, space * space / content);
        painter.Fill(SKRect.Create(x, top + scroll / (content - space) * (space - length), 3, length), painter.Color.WithAlpha(90), 1.5f);
    }
}

/// <summary>Compares places by the way that leads there.</summary>
sealed class PlaceComparer : IEqualityComparer<Place>
{
    public static readonly PlaceComparer Instance = new();
    public bool Equals(Place? a, Place? b) => a == null ? b == null : a.IsSame(b);
    public int GetHashCode(Place place)
    {
        var hash = new HashCode();
        for (var p = place; p != null; p = p.Parent) hash.Add(p.Node.Id);
        return hash.ToHashCode();
    }
}
