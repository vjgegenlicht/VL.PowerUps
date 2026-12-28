using VL.Lang.Symbols;
using VL.Model;

namespace VL.PowerUps.Core;

/// <summary>Readable names for what is in a patch.</summary>
public static class ElementNames
{
    /// <summary>What it is, and what of it: the node and its pin, or the pad and its type.</summary>
    public static (string Name, string Detail) Of(Element element)
    {
        switch (element)
        {
            case Pin { ParentNode: { } node } pin:
                return (Of(node).Name, Join(pin.Name, TypeOf(pin)));
            case Pad pad:
                var name = pad.Name is { Length: > 0 } property ? property
                    : pad.Comment is { Length: > 0 } comment ? comment
                    : pad.IsIOBox ? "IO box" : "Pad";
                // Most IO boxes have no name. Then it helps to know what they feed in, or where from they get what they show.
                var hint = !pad.IsIOBox ? null
                    : pad.IncomingLinks.FirstOrDefault()?.Source is { } source ? source is Pin { ParentNode: { } from } ? "from " + Of(from).Name : null
                    : pad.SerializedValue?.ToString() is { Length: > 0 and <= 40 } value ? value : null;
                return (name, Join(hint, TypeOf(pad)));
            case ControlPoint point:
                var what = point.ReferencedHub is Pin { IsInput: var isInput } ? isInput ? "Input" : "Output" : null;
                return (point.Name is { Length: > 0 } own ? own : what ?? "Border point", Join(what, TypeOf(point)));
            case DataHub hub:
                return (hub.Name ?? "", TypeOf(hub) ?? "");
            case Canvas canvas:
                return (canvas.Name ?? "", "Group");
            case Node node:
                return (node.Name.ToString(), "");
            default:
                return (element.GetType().Name, "");
        }
    }

    /// <summary>The type of the data that goes through a pin or pad. Null if vvvv doesn't know it (yet).</summary>
    public static string? TypeOf(DataHub hub)
    {
        if (hub.GetSymbol() is not IDataHubSymbol symbol) return null;
        return (symbol.SourceType ?? symbol.SinkType) is { } type and not ITypeParameterSymbol && type.GetInfoString() is var name and not "No type" ? name : null;
    }

    static string Join(string? a, string? b) => string.IsNullOrEmpty(a) ? b ?? "" : string.IsNullOrEmpty(b) ? a : $"{a} \u00b7 {b}";
}
