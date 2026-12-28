using System.Collections.Immutable;
using System.Diagnostics;
using VL.Core;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;
using WeifenLuo.WinFormsUI.Docking;

namespace VL.PowerUps.FastTravel;

/// <summary>
/// Goes to places and remembers where the user was, no matter how they got there. Tabs it had to open on the way close
/// again when the journey goes on, so that travelling doesn't leave a trail of them.
/// </summary>
sealed class Traveler
{
    /// <param name="Path">Which instance it was. Null if only the definition was open.</param>
    readonly record struct Visit(UniqueId Canvas, ImmutableStack<UniqueId>? Path);
    readonly record struct Look(PointF Center, float Zoom);
    readonly record struct PassedTab(DockContent Window, UniqueId Canvas, Compound Source);

    readonly Dictionary<UniqueId, Look> _looks = new(); // what one saw of a patch the last time
    readonly List<PassedTab> _passed = new(); // tabs that were opened only to travel, oldest first
    Visit? _current, _previous;
    long _nextLook;

    /// <summary>Leave the tabs open.</summary>
    public bool KeepsTabs { get; set; }
    public bool CanGoBack => _previous != null;

    /// <summary>Call each frame, also with the window closed. Looks a few times per second where the user is.</summary>
    public void Tick()
    {
        var now = Stopwatch.GetTimestamp();
        if (now < _nextLook) return;
        _nextLook = now + Stopwatch.Frequency / 5;
        NoteCurrent();
    }

    void NoteCurrent()
    {
        if (ActivePatch.Current is not { } patch) return;
        var id = patch.Canvas.UniqueId;
        var area = patch.VisibleArea;
        if (area.Width > 0) _looks[id] = new Look(new PointF(area.X + area.Width / 2, area.Y + area.Height / 2), patch.View.ZoomFactor);
        var visit = new Visit(id, ActivePatch.InstancePath);
        if (_current is not { } current || current.Canvas != visit.Canvas || !IsSame(current.Path, visit.Path) && visit.Path != null && current.Path != null)
            _previous = _current;
        _current = visit;
    }

    static bool IsSame(ImmutableStack<UniqueId>? a, ImmutableStack<UniqueId>? b) => a == b || a != null && b != null && a.SequenceEqual(b);

    /// <summary>Shows the patch of a place and connects it to that instance, so that vvvv shows its values.</summary>
    /// <param name="cameFrom">On the way up: this node gets selected, so that one sees where one was.</param>
    public void GoTo(Canvas canvas, ImmutableStack<UniqueId>? path, UniqueId? cameFrom = null)
    {
        NoteCurrent();
        var panel = (ActivePatch.Current?.Control.FindForm() as DockContent)?.DockPanel;
        var before = panel != null ? EditorTabs.In(panel) : [];
        if (ActivePatch.Open(canvas, path) is not { } window) return;
        var isNew = !before.Contains(window);
        if (isNew) _passed.Add(new PassedTab(window, canvas.UniqueId, PatchShapes.SourceOf(canvas)));

        if (ActivePatch.Current is { } patch && patch.Canvas.UniqueId == canvas.UniqueId)
        {
            if (isNew && _looks.TryGetValue(canvas.UniqueId, out var look))
            {
                patch.Zoom(look.Zoom / patch.View.ZoomFactor);
                patch.CenterOn(look.Center);
            }
            if (cameFrom is { } id && patch.Canvas.Solution.GetDescendent(id) is Node node)
            {
                patch.Select(node.Identity);
                patch.BringIntoView(new PointF(node.Bounds.Center.X, node.Bounds.Center.Y));
            }
            patch.Control.Focus();
        }
        NoteCurrent();
        CloseTabsPassed(window);
    }

    /// <summary>Goes to where the user was before. Doing it again returns.</summary>
    public void GoBack()
    {
        NoteCurrent();
        if (_previous is not { } previous || VLSession.Instance?.CurrentSolution is not { } solution) return;
        if (solution.GetDescendent(previous.Canvas) is not Canvas canvas)
        {
            _previous = null; // deleted or closed meanwhile
            return;
        }
        // Up to a place around this one: show where one comes from
        UniqueId? cameFrom = null;
        if (previous.Path is { } outer && _current?.Path is { } inner)
        {
            var (from, to) = (inner.Reverse().ToList(), outer.Reverse().ToList());
            if (from.Count > to.Count && from.Take(to.Count).SequenceEqual(to)) cameFrom = from[to.Count];
        }
        GoTo(canvas, previous.Path, cameFrom);
    }

    /// <summary>
    /// The tab one is in and the one before stay, so that going back is instant. A tab stays for good if its patch was edited.
    /// </summary>
    void CloseTabsPassed(DockContent current)
    {
        if (VLSession.Instance?.CurrentSolution is not { } solution) return;
        for (var i = _passed.Count - 1; i >= 0; i--)
        {
            var (window, id, source) = _passed[i];
            var isUntouched = !window.IsDisposed && solution.GetDescendent(id) is Canvas canvas && !IsEdited(PatchShapes.SourceOf(canvas), source);
            if (KeepsTabs || !isUntouched) _passed.RemoveAt(i);
            else if (window != current && id != _previous?.Canvas && !EditorTabs.ClosesDocument(window))
            {
                _passed.RemoveAt(i);
                window.Close();
            }
        }
    }

    /// <summary>vvvv itself tidies up the process definition when it opens a patch for the first time. That isn't an edit.</summary>
    static bool IsEdited(Compound now, Compound before) => now.ChangedSince(before)
        && (now.Children.Length != before.Children.Length || now.Children.Zip(before.Children).Any(c => c.First is not ProcessDefinition && c.First.ChangedSince(c.Second)));
}
