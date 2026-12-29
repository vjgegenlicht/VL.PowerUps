using System.Collections.Immutable;
using System.Globalization;
using Stride.Core.Mathematics;
using VL.Core;
using VL.HDE.PatchEditor.Editors;
using VL.Lang.Symbols;
using VL.Lib.Collections;
using VL.Model;

namespace VL.PowerUps.Summon;

enum ThingKind { Box, Pad, Input, Output, NewNode, Process, Operation, Class, Record, Interface, Group, Category, GlobalCategory, Frame, Comment }

/// <summary>Something else than a node: an IO box, a pin, a definition, a comment.</summary>
sealed record Thing(ThingKind Kind, string Label, string Hint, params string[] Words)
{
    public Box? Box { get; init; }
    /// <summary>What it will be called, or the text of the comment.</summary>
    public string? Text { get; init; }
    public object? Value { get; init; }
    public string? ValueText { get; init; }
    public bool IsSpread { get; init; }

    /// <summary>The type is given by the link.</summary>
    public bool IsFixed { get; init; }
    /// <summary>One that isn't in the list of boxes, for a link that needs it.</summary>
    public TypeReference? OtherType { get; init; }

    public bool CanBeSpread => Box is { IsButton: false } && !IsFixed;
}

/// <summary>A type an IO box can show.</summary>
abstract record Box(string Name, TypeReference Type, params string[] Words)
{
    public ButtonModeEnum? Button { get; init; }
    public bool IsButton => Button != null;

    public abstract object Default { get; }
    public abstract object? Parse(string text);
    /// <summary>With several values, or with one if there are none. Null if one of them isn't valid.</summary>
    public abstract object? ParseSpread(string text);
    public abstract Type ClrType(bool isSpread);

    public TypeReference TypeOf(bool isSpread) => !isSpread ? Type
        : new TypeReference(TypeReference.SpreadRef.Name, TypeReference.SpreadRef.Kind) { TypeArguments = [Type] };
}

sealed record Box<T>(string Name, TypeReference Type, T Start, Func<string, (bool, T)> Read, params string[] Words) : Box(Name, Type, Words) where T : notnull
{
    public override object Default => Start;
    public override object? Parse(string text) => Read(text) is (true, var value) ? value : null;
    public override Type ClrType(bool isSpread) => isSpread ? typeof(Spread<T>) : typeof(T);

    public override object? ParseSpread(string text)
    {
        if (text.Length == 0) return Spread.Create(Start);
        var values = new List<T>();
        foreach (var part in text.Split(text.Contains(';') ? ';' : ',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Read(part) is not (true, var value)) return null;
            values.Add(value);
        }
        return values.Count == 0 ? null : values.ToSpread();
    }
}

static class Things
{
    static readonly CultureInfo s_plain = CultureInfo.InvariantCulture;

    static readonly Box
        Float = new Box<float>("Float32", TypeReference.Float32Ref, 0, t => (Floats(t, 1) is { } v ? (true, v[0]) : default), "float", "float32", "number"),
        Integer = new Box<int>("Integer32", TypeReference.Integer32Ref, 0, t => (int.TryParse(t, NumberStyles.AllowLeadingSign, s_plain, out var v), v), "int", "integer", "integer32"),
        Boolean = new Box<bool>("Boolean", TypeReference.BooleanRef, false, t => (bool.TryParse(t, out var v), v), "bool", "boolean", "toggle") { Button = ButtonModeEnum.Toggle },
        String = new Box<string>("String", TypeReference.StringRef, "", t => (true, t.Trim('"')), "string", "text"),
        Vector2 = new Box<Vector2>("Vector2", TypeReference.Vector2Ref, default, t => Floats(t, 2) is { } v ? (true, new(v[0], v[1])) : default, "vector2", "2d"),
        Vector3 = new Box<Vector3>("Vector3", TypeReference.Vector3Ref, default, t => Floats(t, 3) is { } v ? (true, new(v[0], v[1], v[2])) : default, "vector3", "3d"),
        Vector4 = new Box<Vector4>("Vector4", TypeReference.Vector4Ref, new(0, 0, 0, 1), t => Floats(t, 4) is { } v ? (true, new(v[0], v[1], v[2], v[3])) : default, "vector4"),
        Color = new Box<Color4>("RGBA", TypeReference.RGBARef, Color4.White, ReadColor, "color", "rgba"),
        Path = new Box<VL.Lib.IO.Path>("Path", TypeReference.PathRef, VL.Lib.IO.Path.Default, t => (true, new VL.Lib.IO.Path(t.Trim('"'))), "path", "file", "folder");

    static readonly Box[] s_boxes =
    [
        Float, Integer, Boolean,
        new Box<bool>("Bang", TypeReference.BooleanRef, false, _ => default, "bang", "button") { Button = ButtonModeEnum.Bang },
        new Box<bool>("Press", TypeReference.BooleanRef, false, _ => default, "press") { Button = ButtonModeEnum.Press },
        String, Vector2, Vector3, Vector4, Color, Path,
        new Box<double>("Float64", TypeReference.Float64Ref, 0, t => (double.TryParse(t, NumberStyles.Float, s_plain, out var v), v), "double", "float64"),
        new Box<long>("Integer64", TypeReference.Integer64Ref, 0, t => (long.TryParse(t, NumberStyles.AllowLeadingSign, s_plain, out var v), v), "long", "integer64"),
        new Box<byte>("Byte", TypeReference.ByteRef, 0, t => (byte.TryParse(t, out var v), v), "byte"),
        new Box<Int2>("Int2", TypeReference.Int2Ref, default, _ => default, "int2"),
        new Box<Int3>("Int3", TypeReference.Int3Ref, default, _ => default, "int3"),
        new Box<Quaternion>("Quaternion", TypeReference.QuaternionRef, Quaternion.Identity, _ => default, "quaternion"),
        new Box<Matrix>("Matrix", TypeReference.MatrixRef, Matrix.Identity, _ => default, "matrix")
    ];

    static Thing Of(Box box) => new(ThingKind.Box, box.Name, box.Button == ButtonModeEnum.Toggle ? "IO box, toggle" : "IO box", [.. box.Words, "iobox", "io box"]) { Box = box };

    static readonly Thing[] s_boxThings = s_boxes.Select(Of).ToArray();

    static readonly Thing[] s_others =
    [
        new(ThingKind.Input, "Input", "pin of this patch", "input", "inlet", "pin"),
        new(ThingKind.Output, "Output", "pin of this patch", "output", "outlet", "pin"),
        new(ThingKind.Pad, "Pad", "keeps a value", "pad", "field", "property"),
        new(ThingKind.NewNode, "Node", "new process, and one of it here", "node", "new", "patch"),
        new(ThingKind.Process, "Process", "new definition", "process", "new"),
        new(ThingKind.Operation, "Operation", "new definition", "operation", "new"),
        new(ThingKind.Class, "Class", "new definition", "class", "new", "type"),
        new(ThingKind.Record, "Record", "new definition", "record", "new", "type"),
        new(ThingKind.Interface, "Interface", "new definition", "interface", "new", "type"),
        new(ThingKind.Group, "Group", "canvas", "group", "canvas", "new"),
        new(ThingKind.Category, "Category", "canvas, below the one here", "category", "canvas", "new"),
        new(ThingKind.GlobalCategory, "Category (Global)", "canvas, with its full name", "category", "canvas", "new"),
        new(ThingKind.Frame, "Frame", "around a part of the patch", "frame", "overlay"),
        new(ThingKind.Comment, "Comment", "text in the patch", "comment", "note")
    ];

    /// <summary>What can be made at that place.</summary>
    public static List<Thing> For(Patch patch, Spot spot)
    {
        var things = new List<Thing>();
        if (spot.Kind == SpotKind.Instead) return things;
        var description = ((patch.GetSymbol() as IPatchSymbol) ?? Dummy.PatchSymbol).PatchDescription;
        var isFree = spot.Kind == SpotKind.Free;
        if (patch.IsDataflow) things.AddRange(BoxesFor(patch, spot));
        foreach (var thing in s_others)
        {
            var isPossible = thing.Kind switch
            {
                ThingKind.Input => patch.IsDataflow && description.SupportsPins && spot.Kind is SpotKind.Free or SpotKind.Before,
                ThingKind.Output => patch.IsDataflow && description.SupportsPins && spot.Kind is SpotKind.Free or SpotKind.After,
                ThingKind.Pad => patch.MasterPatch != null && patch.PatchTopo != PatchTopology.Independent,
                ThingKind.NewNode => isFree && patch.MasterPatch != null && patch.PatchTopo != PatchTopology.Independent,
                ThingKind.Process or ThingKind.Operation or ThingKind.Class or ThingKind.Record or ThingKind.Interface => isFree && (!patch.IsDataflow || description.SupportsPins && patch.PatchTopo != PatchTopology.Independent),
                ThingKind.Group or ThingKind.Category or ThingKind.GlobalCategory => isFree && !patch.IsDataflow,
                _ => isFree
            };
            if (isPossible) things.Add(thing);
        }
        return things;
    }

    static IEnumerable<Thing> BoxesFor(Patch patch, Spot spot)
    {
        if (spot.LinkType is not { } type) return s_boxThings;
        var isSpread = type.Name.ToString() == TypeReference.SpreadRef.Name && type.Arguments is [IConcreteTypeSymbol];
        var name = (isSpread ? (IConcreteTypeSymbol)type.Arguments[0] : type).Name.ToString();
        var known = s_boxThings.Where(t => t.Box!.Name == name || t.Box.IsButton && name == "Boolean" && !isSpread)
            .Select(t => t with { IsFixed = true, IsSpread = isSpread, Hint = isSpread ? "IO box, spread" : t.Hint }).ToList();
        if (known.Count > 0) return known;
        return type.ToTypeReference(patch.GetResolver(), null, expandConstraints: false, useOriginalName: true) is TypeReference other
            ? [new Thing(ThingKind.Box, "IO box", name, "iobox", "io box", name.ToLowerInvariant()) { OtherType = other }] : [];
    }

    /// <summary>
    /// What the text could mean, and how well it matches, on the scale of <see cref="Search"/>. A value makes an IO box that has it. "process Foo" and "input Speed" give the name along.
    /// </summary>
    public static IEnumerable<(Thing Thing, float Score)> Find(IReadOnlyList<Thing> possible, string text)
    {
        text = text.Trim();
        if (text.Length == 0) yield break;
        if (possible.FirstOrDefault(t => t.Kind == ThingKind.Comment) is { } comment && (text.StartsWith("//") || text.StartsWith("http://") || text.StartsWith("https://")))
        {
            yield return (comment with { Text = text.StartsWith("//") ? text[2..].Trim() : text }, 500);
            yield break;
        }
        var hasBoxes = possible.Count > 0 && possible[0].Kind == ThingKind.Box;
        if (hasBoxes)
        {
            var rank = 0;
            foreach (var thing in Values(text))
            {
                if (possible.FirstOrDefault(p => p.Box == thing.Box) is not { } box) continue;
                if (!box.IsFixed || box.IsSpread == thing.IsSpread) yield return (thing with { IsFixed = box.IsFixed }, 400 - rank++);
                else if (box.IsSpread && thing.Box!.ParseSpread(thing.ValueText!) is { } values) yield return (thing with { IsFixed = true, IsSpread = true, Value = values }, 400 - rank++);
            }
        }
        if (text.Length < 2) yield break;

        var lower = text.ToLowerInvariant();
        // "spread float", "float spread": the word can be anywhere
        var words = lower.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var isSpread = hasBoxes && words.Count > 0 && words.RemoveAll(w => w.Length > 2 && "spread".StartsWith(w)) > 0;
        if (isSpread) lower = string.Join(' ', words);
        foreach (var thing in possible)
        {
            if (isSpread && !thing.CanBeSpread) continue;
            var found = isSpread ? thing with { IsSpread = true } : thing;
            if (lower.Length == 0)
            {
                yield return (found, 74);
                continue;
            }
            var score = 0f;
            foreach (var word in thing.Words.Append(thing.Label.ToLowerInvariant()))
                score = MathF.Max(score, word == lower ? thing.Box != null && word == thing.Words[0] ? 200 : 118 : lower.Length > 1 && word.StartsWith(lower, StringComparison.Ordinal) ? 72 + 15f * lower.Length / word.Length : 0);
            if (score > 0) yield return (found, isSpread ? score + 60 : score);
            else if (!isSpread && text.IndexOf(' ') is > 1 and var space && thing.Words.Contains(lower[..space]) && text[(space + 1)..].Trim() is { Length: > 0 } rest)
            {
                // The first word says what, the rest is its value or name
                if (thing.Box is { } box && (thing.IsSpread ? box.ParseSpread(rest) : box.Parse(rest)) is { } value && box != String) yield return (thing with { Value = value, ValueText = rest }, 126);
                else if (thing.Kind != ThingKind.Comment && !IsName(rest, thing.Kind)) continue;
                else yield return (thing with { Text = rest }, thing.Box == null || thing.Box.Words[0] == lower[..space] ? 64 : 58);
            }
        }
    }

    /// <summary>For a text that is no node: what could get that name.</summary>
    public static IEnumerable<Thing> Named(IReadOnlyList<Thing> possible, string text)
    {
        text = text.Trim();
        if (text.Length < 2) yield break;
        foreach (var thing in possible)
            if (thing.Kind is not ThingKind.Box && (thing.Kind == ThingKind.Comment || IsName(text, thing.Kind))) yield return thing with { Text = text };
    }

    static bool IsName(string text, ThingKind kind) => kind switch
    {
        ThingKind.Frame or ThingKind.Box => true,
        ThingKind.Input or ThingKind.Output or ThingKind.Pad => VL.Lang.UserInputParsing.IsValidIdentifierWithSpaces(text),
        _ => VL.Lang.UserInputParsing.IsValidIdentifierWithVersion(text)
    };

    static IEnumerable<Thing> Values(string text)
    {
        if (text[0] == '"')
        {
            yield return With(String, false, text.Trim('"'));
            yield break;
        }
        if (text[0] == '#')
        {
            if (Color.Parse(text) != null) yield return With(Color, false, text);
            yield break;
        }
        if (text.Length > 2 && text[1] == ':' && text[2] is '\\' or '/' || text.StartsWith("./") || text.StartsWith(".\\"))
        {
            yield return With(Path, false, text);
            yield break;
        }
        if (text is "true" or "false")
        {
            yield return With(Boolean, false, text);
            yield break;
        }
        if (!char.IsAsciiDigit(text[0]) && text[0] is not ('-' or '.') || !char.IsAsciiDigit(text[^1]) && text[^1] is not ('.' or ',')) yield break;
        if (text == "-" || text == ".") yield break;
        if (!text.Contains(','))
        {
            // 5 can be both, so both are offered
            if (Integer.Parse(text) != null)
            {
                yield return With(Integer, false, text);
                if (Float.Parse(text) != null) yield return With(Float, false, text);
            }
            else if (Float.Parse(text) != null) yield return With(Float, false, text);
            yield break;
        }
        foreach (var box in new[] { Vector2, Vector3, Vector4 })
            if (box.Parse(text) != null) yield return With(box, false, text);
        if (Integer.ParseSpread(text) != null) yield return With(Integer, true, text);
        if (Float.ParseSpread(text) != null) yield return With(Float, true, text);
    }

    static Thing With(Box box, bool isSpread, string text) => Of(box) with { IsSpread = isSpread, Value = isSpread ? box.ParseSpread(text) : box.Parse(text), ValueText = text };

    static float[]? Floats(string text, int count)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != count) return null;
        var values = new float[count];
        for (var i = 0; i < count; i++)
            if (!float.TryParse(parts[i], NumberStyles.Float, s_plain, out values[i]) || !float.IsFinite(values[i])) return null;
        return values;
    }

    /// <summary>#F80, #FF8800, #FF880080 (the last two are alpha), or four numbers.</summary>
    static (bool, Color4) ReadColor(string text)
    {
        if (Floats(text, 4) is { } v) return (true, new Color4(v[0], v[1], v[2], v[3]));
        if (text.Length == 0 || text[0] != '#') return default;
        var digits = text[1..];
        if (digits.Length is 3 or 4) digits = string.Concat(digits.Select(d => $"{d}{d}"));
        if (digits.Length == 6) digits += "FF";
        if (digits.Length != 8 || !uint.TryParse(digits, NumberStyles.HexNumber, s_plain, out var all)) return default;
        return (true, new Color4((all >> 24) / 255f, (all >> 16 & 255) / 255f, (all >> 8 & 255) / 255f, (all & 255) / 255f));
    }
}
