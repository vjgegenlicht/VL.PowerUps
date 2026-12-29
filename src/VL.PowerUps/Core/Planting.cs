using System.Drawing;
using VL.Lang.Symbols;
using VL.Model;

namespace VL.PowerUps.Core;

/// <summary>Puts new nodes into the patch.</summary>
static class Planting
{
    /// <summary>
    /// Adds a node, and a link to it if there is an output. Returns what to make current: all in one, so one undo takes it back.
    /// Fails with an ArgumentException, InvalidOperationException or NullReferenceException if vvvv can't do that there.
    /// </summary>
    /// <param name="place">In patch coordinates.</param>
    /// <param name="input">The name of the input the link goes to.</param>
    public static Solution Add(Solution solution, Canvas canvas, Patch parent, PointF place, ChoiceBasedNodeReference reference, INodeDefinitionSymbol definition, Pin? output = null, string? input = null)
    {
        // Into the region at that place, if the link may go there
        if (ActivePatch.PatchAt(place) is { } there && solution.GetNewElement(there) is { } current && (output == null || output.CanBeSource(current))) parent = current;
        var made = parent.AddNode(place, reference, definition, canvas);
        if (output == null || input == null) return made.Solution;
        var pin = made.Solution.GetNewElement(made).GetOrAddPin(input, true);
        return pin.ParentDefinition.SinglePatch.GetOrAddLink(pin.Solution.GetNewElement(output), pin).Solution;
    }

    /// <summary>Whether a link from that output may go to an input of this type.</summary>
    public static bool? Fits(Pin output, IPinDefinitionSymbol input)
    {
        if (output.DataHubSymbol() is not { SourceType: { } source } symbol || input.Type is not { } sink) return null; // vvvv doesn't know yet
        return source.Equals(sink) || source.CanConnectToSink(sink, allowAdditionalConstraints: true, (symbol.SymbolSource as DocSymbols)?.DefaultScope);
    }
}
