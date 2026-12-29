using System.Diagnostics;
using VL.Core;
using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

public sealed partial class SummonPowerUp
{
    bool? _takesSoon; // Enter came before the nodes were read. The value: whether it goes on.
    bool _isAdding;

    /// <param name="goesOn">Stay open for the next node, which gets connected to this one.</param>
    void Take(bool goesOn)
    {
        if (_surface is not { } surface) return;
        if (!_isReady) _takesSoon = goesOn;
        if (_chosen.Count > 0)
        {
            PlaceAll(_chosen, false);
            return;
        }
        if (_current >= _rows.Count) return;
        var row = _rows[_current];
        switch (row.Kind)
        {
            case RowKind.Title:
                return;
            case RowKind.Up:
                GoBack();
                return;
            case RowKind.Aspect:
                SwitchAspect(row.Aspect);
                return;
            case RowKind.Filter:
                // Typed, it is a filter to keep. Without a text one only looks around.
                if (_text.Length > 0) Keep(row.Filter);
                else LookInto(row.Filter);
                return;
            case RowKind.Library:
                AddLibrary(row.Library!);
                return;
            case RowKind.All:
                PlaceAll(Together, true);
                return;
        }
        Try(() =>
        {
            var solution = VLSession.Instance!.CurrentSolution;
            if (_spot.In(solution) is not { } spot || solution.GetNewElement(_canvas!) is not { } canvas || PatchFor(spot, solution) is not { } patch)
            {
                Say("That isn't there any more");
                return;
            }
            Maker.Made made;
            var place = PlaceOf(row);
            INodeDefinitionSymbol? definition = null;
            var name = "";
            if (row.Thing is { Kind: ThingKind.NewNode } own)
            {
                // Needs a compiled definition first, vvvv knows how
                Finish(surface);
                ActivePatch.NewNode(canvas, place, own.Text ?? "Node");
                return;
            }
            if (row.Thing is { } thing) (made, name) = (Maker.Thing(thing, spot, patch, canvas, place, PlaceOf), thing.Label);
            else
            {
                var entry = row.Entry!;
                if (Resolve(entry, patch) is not { } resolved) return;
                (definition, name) = (resolved.Definition, entry.Name);
                made = Maker.Node(spot, patch, canvas, place, resolved.Reference, resolved.Definition, entry.Kind == NodeKind.Region, PlaceOf);
                _usage!.Add(entry.Id);
                _shelf!.Know([entry.Library]);
            }
            goesOn &= spot.Kind is not (SpotKind.Instead or SpotKind.Between or SpotKind.Before);
            Spot? next = null;
            if (goesOn && made.Element is Node or Pad or ControlPoint)
            {
                // Its output has to be there before the next node can be connected to it
                if (made.Element is Pad pad) next = Spot.After(pad);
                else if (made.Element is Node node && definition != null && row.Entry!.Kind != NodeKind.Region && definition.Outputs.FirstOrDefault(Spot.IsShown) is { } output)
                {
                    var pin = made.Solution.GetNewElement(node).GetOrAddPin(output.Name, false);
                    (made, next) = (new(pin.Solution, node), Spot.After(pin));
                }
            }
            var height = made.Element is IPositionAndSizeable { } sized ? sized.Bounds.Size.Height : 20;
            var isByKeys = _isByKeys;
            if (goesOn) EndLink(surface);
            else Finish(surface);
            made.Solution.MakeCurrent();
            if (goesOn && _surface != null)
            {
                _place.Y = place.Y + Math.Clamp(height, 20, 200) + 40;
                (_last, _text) = (_text, "");
                if (ActivePatch.Current is { } active)
                {
                    _place = Clear(active, _place);
                    if (!active.VisibleArea.Contains(_place)) active.CenterOn(_place);
                }
                var current = VLSession.Instance.CurrentSolution;
                (_free, _subject) = (_place, null);
                Go(next?.In(current) ?? Spot.Free, current);
                _message = $"{name} placed";
                surface.Invalidate();
            }
            else if (made.WantsName) ActivePatch.EditName(made.Element.Identity);
            else if (isByKeys) surface.BeginInvoke(() => ActivePatch.Current?.Select(made.Element.Identity)); // vvvv has to show it first
        });
    }

    void Finish(Control surface)
    {
        var place = _place;
        var isLinking = _handler != null;
        Close();
        _place = place;
        if (isLinking) SendMessage(surface.Handle, WM_KEYDOWN, (nint)Keys.Escape, 1); // vvvv's own link did its part
    }

    void EndLink(Control surface)
    {
        if (_handler == null) return;
        _handler = null;
        SendMessage(surface.Handle, WM_KEYDOWN, (nint)Keys.Escape, 1);
    }

    /// <summary>The region at that place, or the patch. A link can't go into every region, then it stays outside.</summary>
    Patch? PatchFor(Spot spot, Solution solution)
    {
        if (spot.Kind == SpotKind.Instead) return spot.Node!.ParentPatch;
        var patch = ActivePatch.PatchAt(_place) is { } there ? solution.GetNewElement(there) : solution.GetNewElement(_patch!);
        if (patch == null) return null;
        if (spot.Source is { } source && !source.CanBeSource(patch)) return (source as Pin)?.ParentNode?.ParentPatch ?? source.ParentPatch;
        if (spot.Sink is { } sink && !sink.CanBeSink(patch)) return (sink as Pin)?.ParentNode?.ParentPatch ?? sink.ParentPatch;
        return patch;
    }

    /// <summary>Where vvvv shows an element. New ones only know it themselves.</summary>
    static PointF PlaceOf(Element element)
    {
        if (ActivePatch.Current is { } active)
            foreach (var hub in active.Connectables)
                if (hub.DataHub.Identity == element.Identity) return hub.Center;
        return element is IPositionAndSizeable sized ? sized.Position : element is Pin { ParentNode: IPositionAndSizeable node } ? node.Position : default;
    }

    void Try(System.Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException or KeyNotFoundException)
        {
            Trace.TraceError($"VL.PowerUps, Summon: {e}");
            Say("That didn't work here. Nothing was changed");
        }
    }

    void Say(string message)
    {
        _message = message;
        _surface?.Invalidate();
    }

    (ChoiceBasedNodeReference Reference, INodeDefinitionSymbol Definition)? Resolve(NodeEntry entry, Patch patch)
    {
        var resolver = patch.GetResolver();
        if (Maker.ReferenceTo(entry.Definition, resolver) is { } found) return found;
        Say($"vvvv doesn't find {entry.Name} from here");
        return null;
    }

    /// <summary>What "Place all" means. A member of a type can't do anything without one, so it is only there if the user looks at those.</summary>
    IEnumerable<NodeEntry> Together => _kind == NodeKind.Type ? _found : _found.Where(e => e.Kind != NodeKind.Type && !e.IsAside);

    /// <summary>Marks a node, to place it together with others. It stays marked while one looks for the next.</summary>
    void Choose(int row)
    {
        if (row < 0 || row >= _rows.Count || _rows[row].Entry is not { } entry || _spot.Kind != SpotKind.Free) return;
        if (_chosen.RemoveAll(e => e.Id == entry.Id) == 0 && _chosen.Count < MaxAtOnce) _chosen.Add(entry);
        _surface?.Invalidate();
    }

    /// <summary>In rows like a text.</summary>
    /// <param name="isSorted">One block for each category, otherwise in the given order.</param>
    void PlaceAll(IEnumerable<NodeEntry> nodes, bool isSorted) => Try(() =>
    {
        const float RowWidth = 900, Gap = 20, RowGap = 41;
        if (_surface is not { } surface || VLSession.Instance?.CurrentSolution is not { } solution) return;
        var entries = isSorted ? nodes.OrderBy(e => e.Category, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList() : nodes.ToList();
        var (x, y, height, count, category) = (0f, 0f, 0f, 0, (string?)null);
        foreach (var entry in entries)
        {
            var patch = solution.GetNewElement(_patch!);
            if (Resolve(entry, patch) is not { } resolved) continue;
            if (x > RowWidth || isSorted && category != null && category != entry.Category)
            {
                y += height + RowGap + (isSorted && category != entry.Category ? RowGap : 0);
                (x, height) = (0, 0);
            }
            category = entry.Category;
            var made = patch.AddNode(new PointF(_place.X + x, _place.Y + y), resolved.Reference, resolved.Definition, solution.GetNewElement(_canvas!));
            var bounds = made.Bounds;
            x += Math.Max(bounds.Size.Width, WidthOf(resolved.Definition)) + Gap;
            height = Math.Max(height, bounds.Size.Height);
            solution = made.Solution;
            count++;
            if (!isSorted) _usage!.Add(entry.Id);
        }
        if (count == 0) return;
        Close();
        solution.MakeCurrent(); // all in one, so one undo takes them back
    });

    /// <summary>vvvv only knows it after drawing the node: by its name or by its pins.</summary>
    static float WidthOf(INodeDefinitionSymbol definition) =>
        Math.Max(definition.Name.NamePart.Length * 6 + 16, Math.Max(definition.Inputs.Count(Spot.IsShown), definition.Outputs.Count(Spot.IsShown)) * 20 - 15);

    string? _asked; // the library that Enter would download now

    /// <summary>The document uses the library from then on, and the list stays in it.</summary>
    async void AddLibrary(Library library)
    {
        if (_surface is not { } surface || _isAdding || _patch is not { } patch) return;
        if (!library.IsInstalled && _asked != library.Id)
        {
            // Nothing comes from the internet by accident
            _asked = library.Id;
            surface.Invalidate();
            return;
        }
        (_isAdding, _asked) = (true, null);
        Say($"{(library.IsInstalled ? "adding" : "downloading")} {library.Id}\u2026");
        string? problem = null;
        try
        {
            await Libraries.Add(patch.Document, library.Id);
            if (Libraries.NeedsRestart) problem = $"{library.Id} is there after a restart of vvvv";
        }
        catch (Exception e)
        {
            Trace.TraceError($"VL.PowerUps, Summon: {e}");
            problem = $"{library.Id} couldn't be added";
        }
        _isAdding = false;
        if (_surface != surface || VLSession.Instance?.CurrentSolution is not { } solution || solution.GetNewElement(patch) is not { } now) return; // closed meanwhile
        ReadLibraries(now.Document);
        if (problem != null)
        {
            Say(problem);
            return;
        }
        _text = "";
        _inside = new Filter(library.Id, "");
        _shelf!.Know([library.Id]);
        if (_spot.In(solution) is { } spot) Go(spot, solution);
        surface.Invalidate();
    }

    /// <summary>The help patch of the node. For that vvvv needs one in a patch, so it gets one that never becomes current.</summary>
    void Help()
    {
        if (_current >= _rows.Count || _rows[_current].Entry is not { } entry || _surface == null) return;
        Try(() =>
        {
            var solution = VLSession.Instance!.CurrentSolution;
            if (solution.GetNewElement(_patch!) is not { } patch || Resolve(entry, patch) is not { } resolved) return;
            var node = patch.AddNode(_place, resolved.Reference, resolved.Definition, solution.GetNewElement(_canvas!));
            Say("looking for help\u2026");
            Open(node, entry.Name);
        });

        async void Open(Node node, string name)
        {
            System.Action? open = null;
            try
            {
                open = await VL.HDE.API.GetHelpPatchOpenerAsync(node);
            }
            catch (Exception e)
            {
                Trace.TraceWarning($"VL.PowerUps, Summon: {e}");
            }
            if (open == null)
            {
                Say($"no help patch for {name}");
                return;
            }
            Close();
            open();
        }
    }

    /// <summary>For what this one can't do, like choosing an overload. The text goes along.</summary>
    void HandOver()
    {
        if (_surface is not { } surface || ActivePatch.Current is not { } active || ActivePatch.CurrentView is not { } view) return;
        var (text, place, isLinking) = (_text, active.ToClient(_place), _handler != null);
        Close();
        if (isLinking) SendMessage(surface.Handle, WM_KEYDOWN, (nint)Keys.Tab, 1);
        else
        {
            foreach (var message in new[] { WM_LBUTTONDOWN, WM_LBUTTONUP, WM_LBUTTONDBLCLK, WM_LBUTTONUP })
                SendMessage(surface.Handle, message, message == WM_LBUTTONUP ? 0 : 1, At(place));
        }
        if (HighScore.Counter.s_getBrowser?.Invoke(view) is not { } browser || text.Length == 0) return;
        // vvvv empties the field when the window appears, so afterwards
        browser.Shown += (_, _) => browser.BeginInvoke(() =>
        {
            if (browser.Controls.OfType<TextBox>().FirstOrDefault() is not { } field) return;
            field.Text = text;
            field.SelectionStart = text.Length;
        });
    }
}
