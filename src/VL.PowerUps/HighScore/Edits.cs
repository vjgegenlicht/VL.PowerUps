using VL.Core;
using VL.Model;
using VL.PowerUps.Minimap;

namespace VL.PowerUps.HighScore;

/// <summary>
/// What an edit did, found by comparing the documents before and after it. What didn't change is the same object in both, so only
/// the way down to the change is looked at.
/// </summary>
sealed class Edits
{
    public List<Node> Placed { get; } = new();
    public List<Node> Deleted { get; } = new();
    public List<Node> Moved { get; } = new();
    /// <summary>The lengths of new links, in patch coordinates.</summary>
    public List<float> Links { get; } = new();
    public int Pads { get; private set; }
    /// <summary>Something else a user does, for example a value. When vvvv updates pins that isn't it.</summary>
    public bool HasOther { get; private set; }

    public bool Any => HasOther || Pads > 0 || Placed.Count > 0 || Deleted.Count > 0 || Moved.Count > 0 || Links.Count > 0;

    public static Edits Between(Solution before, Solution after)
    {
        var edits = new Edits();
        var old = before.Documents.ToDictionary(d => d.Identity);
        foreach (var document in after.Documents)
            if (old.TryGetValue(document.Identity, out var was) && document.ChangedSince(was) && !IsReloaded(was, document)) edits.Compare(was, document);
        // Into a region or out of it is a move
        if (edits.Placed.Count > 0 && edits.Deleted.Count > 0)
        {
            var both = edits.Placed.Select(n => n.Identity).Intersect(edits.Deleted.Select(n => n.Identity)).ToHashSet();
            edits.Moved.AddRange(edits.Placed.Where(n => both.Contains(n.Identity)));
            edits.Placed.RemoveAll(n => both.Contains(n.Identity));
            edits.Deleted.RemoveAll(n => both.Contains(n.Identity));
        }
        return edits;
    }

    /// <summary>Loaded from the file again: then everything in it is new, but nobody made it.</summary>
    static bool IsReloaded(Document before, Document after)
    {
        var old = before.Children.Select(c => c.Identity).ToHashSet();
        return old.Count > 0 && !after.Children.Any(c => old.Contains(c.Identity));
    }

    void Compare(Compound before, Compound after)
    {
        var (was0, now0) = (before.Children, after.Children);
        // Nearly all are the same and in the same order. Only what is left in the middle has to be looked up.
        int start = 0, wasEnd = was0.Length, nowEnd = now0.Length;
        for (; start < wasEnd && start < nowEnd && now0[start].Identity == was0[start].Identity; start++)
            if (now0[start].ChangedSince(was0[start])) Change(was0[start], now0[start]);
        for (; wasEnd > start && nowEnd > start && now0[nowEnd - 1].Identity == was0[wasEnd - 1].Identity; wasEnd--, nowEnd--)
            if (now0[nowEnd - 1].ChangedSince(was0[wasEnd - 1])) Change(was0[wasEnd - 1], now0[nowEnd - 1]);
        if (start == wasEnd && start == nowEnd) return;

        var old = new Dictionary<ElementId, Element>();
        for (var i = start; i < wasEnd; i++) old[was0[i].Identity] = was0[i];
        for (var i = start; i < nowEnd; i++)
        {
            var child = now0[i];
            if (!old.Remove(child.Identity, out var was)) Add(child);
            else if (child.ChangedSince(was)) Change(was, child);
        }
        foreach (var gone in old.Values)
        {
            if (gone is Node node) Deleted.Add(node);
            else if (gone is Pad or Link { IsReference: false } or Canvas) HasOther = true;
        }
    }

    void Add(Element element)
    {
        switch (element)
        {
            case Node node: Placed.Add(node); break; // with all that is in it
            case Pad: Pads++; break;
            case Link { IsReference: false } link: Links.Add(LengthOf(link)); break;
            case Canvas or Overlay or ControlPoint: HasOther = true; break;
        }
    }

    void Change(Element before, Element after)
    {
        switch (after)
        {
            case Node node when before is Node was:
                if (node.Bounds.Position != was.Bounds.Position) Moved.Add(node);
                if (node.Name.ToString() != was.Name.ToString()) HasOther = true;
                break;
            case Pad or Link { IsReference: false } or Overlay: HasOther = true; break;
        }
        if (after is Compound inside && before is Compound wasInside) Compare(wasInside, inside);
    }

    static float LengthOf(Link link)
    {
        var length = 0f;
        SkiaSharp.SKPoint? last = null;
        foreach (var hub in link.DataHubs)
        {
            if (PatchShapes.PositionOf(hub) is not { } point) continue;
            if (last is { } start) length += SkiaSharp.SKPoint.Distance(start, point);
            last = point;
        }
        return length;
    }
}
