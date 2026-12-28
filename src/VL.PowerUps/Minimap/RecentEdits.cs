using System.Diagnostics;
using SkiaSharp;
using VL.Model;

namespace VL.PowerUps.Minimap;

/// <summary>
/// Remembers where in a patch something was edited lately, by comparing each new state of the patch with the one before.
/// Edits fade away over <see cref="Lifetime"/>. They are kept per patch, so they are still there after a look at another tab.
/// </summary>
sealed class RecentEdits
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    readonly record struct Edit(SKRect Place, long Time);

    readonly Dictionary<ElementId, Dictionary<ElementId, Edit>> _editsOfCanvas = new();
    Dictionary<ElementId, Edit>? _edits; // of the current canvas
    ElementId _canvas;
    PatchShapes? _before;
    long _opened;

    // After a patch opened, vvvv still measures and completes its elements. Those aren't edits.
    static readonly TimeSpan s_loading = TimeSpan.FromSeconds(1.5);

    public bool Any => _edits is { Count: > 0 };

    /// <summary>Forgets the state to compare with, but not the edits. For when changes can't be observed for a while.</summary>
    public void Pause()
    {
        _before = null;
        _edits = null;
    }

    /// <summary>Compares the patch with its state in the previous call.</summary>
    public void Observe(PatchShapes shapes, ElementId canvas)
    {
        var before = _before;
        _before = shapes;
        if (before == null || !_canvas.Equals(canvas))
        {
            // Another patch: nothing to compare with yet
            _canvas = canvas;
            _opened = Stopwatch.GetTimestamp();
            foreach (var (key, edits) in _editsOfCanvas)
            {
                RemoveExpired(edits);
                if (edits.Count == 0) _editsOfCanvas.Remove(key);
            }
            if (!_editsOfCanvas.TryGetValue(canvas, out _edits)) _editsOfCanvas[canvas] = _edits = new();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(_opened, now) < s_loading) return;
        foreach (var (id, element) in shapes.Elements)
        {
            before.Elements.TryGetValue(id, out var old);
            if (ReferenceEquals(element, old)) continue;
            switch (element)
            {
                case Link link:
                    // A new connection shows on both of its ends. Others only follow their nodes.
                    if (old == null) foreach (var hub in link.DataHubs) Add(hub is Pin { ParentNode: { } owner } ? owner : hub);
                    break;
                case Canvas or Node { IsAnyDefinition: true }:
                    // Change with everything inside, and also while vvvv loads. Tell only what shows on the label.
                    if (old == null || before.LabelOf(old) != shapes.LabelOf(element)) Add(element);
                    break;
                case Node { IsAnyRegion: true } region:
                    // Changes with everything inside, which shows on its own
                    if (old is not Node { IsAnyRegion: true } oldRegion || oldRegion.Bounds != region.Bounds) Add(region);
                    break;
                default:
                    if (old == null || element.ChangedSince(old)) Add(element);
                    break;
            }
        }
        foreach (var (id, old) in before.Elements)
        {
            if (old is not Link && !shapes.Elements.ContainsKey(id) && before.PlaceOf(old) is { } place)
                _edits![id] = new Edit(place, now);
        }

        void Add(Element element)
        {
            if (shapes.PlaceOf(element) is { } place) _edits![element.Identity] = new Edit(place, now);
        }
    }

    /// <summary>The places of the edits, with 1 for just now down to 0 for about to disappear.</summary>
    public IEnumerable<(SKRect Place, float Strength)> Current
    {
        get
        {
            if (_edits == null) yield break;
            RemoveExpired(_edits);
            foreach (var edit in _edits.Values)
                yield return (edit.Place, 1 - (float)(Stopwatch.GetElapsedTime(edit.Time) / Lifetime));
        }
    }

    static void RemoveExpired(Dictionary<ElementId, Edit> edits)
    {
        foreach (var (id, edit) in edits)
            if (Stopwatch.GetElapsedTime(edit.Time) >= Lifetime) edits.Remove(id);
    }
}
