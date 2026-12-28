using VL.Lang.Symbols;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

enum FilterKind { InputBoxes, OutputBoxes, Pads, Inputs, Outputs, Regions, Channels, Problems, Type, Library, Node }

/// <summary>What the map shows brightly while the rest is dimmed.</summary>
/// <param name="Key">The name of the type, library or node.</param>
readonly record struct Filter(FilterKind Kind, string Key = "")
{
    public override string ToString() => Kind switch
    {
        FilterKind.InputBoxes => "Input boxes",
        FilterKind.OutputBoxes => "Output boxes",
        FilterKind.Pads => "Pads",
        FilterKind.Inputs => "Inputs of the patch",
        FilterKind.Outputs => "Outputs of the patch",
        FilterKind.Regions => "Regions",
        FilterKind.Channels => "Public channels",
        FilterKind.Problems => "Warnings and errors",
        _ => Key,
    };

    /// <summary>For the settings, for example "Type:Vector3".</summary>
    public string Serialize() => $"{Kind}:{Key}";

    /// <summary>The opposite. Null if there is none, or one of a newer version.</summary>
    public static Filter? Parse(string? text) =>
        text?.Split(':', 2) is [var kind, var key] && Enum.TryParse<FilterKind>(kind, out var k) && Enum.IsDefined(k) ? new Filter(k, key) : null;

    /// <summary>All filters an element passes, each one once. Problems aren't among them, they come from the map.</summary>
    public static IEnumerable<Filter> For(Element element)
    {
        switch (element)
        {
            case Node { IsAnyDefinition: false } node:
                if (node.IsAnyRegion) yield return new(FilterKind.Regions);
                if (node.Name.ToString() is { Length: > 0 } name)
                {
                    if (name.StartsWith("PublicChannel")) yield return new(FilterKind.Channels);
                    yield return new(FilterKind.Node, name);
                }
                if (LibraryOf(node) is { } library) yield return new(FilterKind.Library, library);
                foreach (var type in node.Pins.Where(p => !p.IsHidden).Select(ElementNames.TypeOf).OfType<string>().Distinct())
                    yield return new(FilterKind.Type, type);
                break;
            case Pad { IsComment: false, IsHyperLink: false } pad:
                var isFed = pad.IncomingLinks.Any();
                yield return new(!pad.IsIOBox || isFed && pad.OutgoingLinks.Any() ? FilterKind.Pads : isFed ? FilterKind.OutputBoxes : FilterKind.InputBoxes);
                if (ElementNames.TypeOf(pad) is { } padType) yield return new(FilterKind.Type, padType);
                break;
            case ControlPoint point:
                if (point.ReferencedHub is Pin pin) yield return new(pin.IsInput ? FilterKind.Inputs : FilterKind.Outputs);
                if (ElementNames.TypeOf(point) is { } pointType) yield return new(FilterKind.Type, pointType);
                break;
        }
    }

    /// <summary>The package a node comes from, or the file if it isn't in a package.</summary>
    static string? LibraryOf(Node node)
    {
        if ((node.GetSymbol() as INodeSymbol)?.NodeDefinition?.SymbolSource is not { } source) return null;
        return source.Package?.Id is { Length: > 0 } package ? package : Path.GetFileName(source.FilePath) is { Length: > 0 } file ? file : null;
    }
}
