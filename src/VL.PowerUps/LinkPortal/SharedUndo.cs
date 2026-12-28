using VL.Core;
using VL.Model;

namespace VL.PowerUps.LinkPortal;

/// <summary>
/// vvvv keeps an undo history for each patch. A link through several patches would need an undo in each of them, and until then it would be broken.
/// So when the user takes it back in one patch, this does the same in the others. The same for redo.
/// </summary>
sealed class SharedUndo
{
    /// <summary>What was made for one link. It is either there in all patches or in none.</summary>
    sealed class Wire(List<(Canvas Canvas, List<ElementId> Elements)> parts)
    {
        public List<(Canvas Canvas, List<ElementId> Elements)> Parts => parts;
        public bool IsCurrent, IsThere = true;
    }

    readonly List<Wire> _wires = new(); // the latest last
    Solution? _seen;
    bool _isWorking;

    /// <summary>Call before the change becomes current, so that each patch has a history that starts before it.</summary>
    public static void Prepare(IEnumerable<Canvas> canvases)
    {
        if (VLSession.Instance is not { CurrentSolution: { } solution } session) return;
        foreach (var canvas in canvases)
            if (solution.GetNewElement(canvas) is { } current) session.EnsureTracked(current);
    }

    public void Add(Wiring.Result wiring)
    {
        _wires.Add(new Wire(wiring.Made));
        if (_wires.Count > 20) _wires.RemoveAt(0);
    }

    /// <summary>Call each frame. Does something only after an edit.</summary>
    public void Tick()
    {
        // While it works, some patches are done and others aren't. That must not look like the next undo.
        if (_isWorking || _wires.Count == 0 || VLSession.Instance is not { CurrentSolution: { } solution } session || ReferenceEquals(solution, _seen)) return;
        _seen = solution;
        for (var i = _wires.Count - 1; i >= 0; i--)
        {
            var wire = _wires[i];
            var changed = wire.Parts.Where(p => IsThere(solution, p) != wire.IsThere).ToList();
            if (!wire.IsCurrent)
            {
                wire.IsCurrent = changed.Count == 0; // vvvv takes a moment until the change is current
                continue;
            }
            if (changed.Count == 0) continue;
            // Deleting it by hand is something else than taking it back: only after an undo there is something to redo
            if (wire.IsThere && changed.Exists(p => solution.GetNewElement(p.Canvas) is { } canvas && session.CanRedo(canvas)) || !wire.IsThere)
            {
                _isWorking = true;
                session.RunAndForget(() => FollowAsync(session, wire));
                return;
            }
            _wires.RemoveAt(i);
        }
    }

    static bool IsThere(Solution solution, (Canvas Canvas, List<ElementId> Elements) part) =>
        solution.GetNewElement(part.Canvas)?.ParentDefinition is { } definition && part.Elements.Exists(e => definition.GetDescendent(e) != null);

    /// <summary>
    /// Undoes or redoes one step in each of the other patches. Where something else was edited since, that step is another one:
    /// there only the wire is removed.
    /// </summary>
    async Task FollowAsync(VLSession session, Wire wire)
    {
        var isWanted = !wire.IsThere;
        try
        {
            foreach (var part in wire.Parts)
            {
                if (IsThere(session.CurrentSolution, part) == isWanted || session.CurrentSolution.GetNewElement(part.Canvas) is not { } canvas) continue;
                if (isWanted ? session.CanRedo(canvas) : session.CanUndo(canvas))
                {
                    await (isWanted ? session.RedoAsync(canvas) : session.UndoAsync(canvas));
                    if (IsThere(session.CurrentSolution, part) == isWanted) continue;
                    // That was another edit: put it back
                    if (session.CurrentSolution.GetNewElement(part.Canvas) is { } wrong) await (isWanted ? session.UndoAsync(wrong) : session.RedoAsync(wrong));
                }
                if (isWanted || session.CurrentSolution.GetNewElement(part.Canvas)?.ParentDefinition is not { } definition) continue;
                var left = part.Elements.Select(e => definition.GetDescendent(e)).Where(e => e != null).ToList();
                if (left.Count > 0) await session.UpdateAsync(definition.RemoveDescendents(left).Solution);
            }
        }
        finally
        {
            wire.IsThere = isWanted;
            // Not the same everywhere: better leave it to the user than try again and again
            if (wire.Parts.Exists(p => IsThere(session.CurrentSolution, p) != isWanted)) _wires.Remove(wire);
            _seen = session.CurrentSolution;
            _isWorking = false;
        }
    }
}
