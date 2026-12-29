using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace VL.PowerUps.Summon;

/// <summary>What was found in the patches the user chose, before any of it is kept.</summary>
sealed class Harvest
{
    const int MaxBytes = 32 << 20;
    public const string Unknown = "(not stated)";

    // Regions are in here too: an If below an IsAssigned is as good as a node
    static readonly HashSet<string> s_kinds = ["ProcessAppFlag", "OperationCallFlag", "ProcessNode", "OperationNode", "ApplicationStatefulRegion", "ProcessStatefulRegion"];

    /// <param name="Source">The file the node comes from.</param>
    readonly record struct Origin(NodeName Node, string Kind, string Source);

    public readonly record struct Habit(NodeName Node, Move Move, string Source, string NextSource);

    readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase); // names only

    /// <summary>In how many patches each one is.</summary>
    public Dictionary<Habit, int> Habits { get; } = new();
    public HashSet<string> Patches { get; } = new();
    public int Skipped { get; private set; }
    public int Unreadable { get; private set; }

    /// <summary>One of the patches themselves, so what comes from there isn't public, even if a library has a file with that name.</summary>
    public bool IsOwn(string source) => _files.Contains(source);

    /// <param name="known">The marks of patches that are in the dictionary already.</param>
    public static Harvest From(IEnumerable<string> paths, IReadOnlySet<string> known, CancellationToken cancel)
    {
        var harvest = new Harvest();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var file in paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*.vl", options) : [p]))
        {
            cancel.ThrowIfCancellationRequested();
            harvest.Add(file, known);
        }
        return harvest;
    }

    void Add(string file, IReadOnlySet<string> known)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            if (stream.Length > MaxBytes)
            {
                Unreadable++;
                return;
            }
            var (id, habits) = Read(stream);
            _files.Add(Path.GetFileName(file));
            // A copy has the same id, a backup the same name as well
            var mark = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id + Path.GetFileName(file).ToLowerInvariant())), 0, 8);
            if (known.Contains(mark) || !Patches.Add(mark))
            {
                Skipped++;
                return;
            }
            foreach (var habit in habits) CollectionsMarshal.GetValueRefOrAddDefault(Habits, habit, out _)++;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
        {
            Unreadable++;
        }
    }

    /// <summary>What is left if only nodes from these files are allowed. A habit needs both of its nodes.</summary>
    public Habits.Contents Take(IReadOnlySet<string> sources)
    {
        var contents = new Habits.Contents();
        foreach (var (habit, count) in Habits)
        {
            if (!sources.Contains(habit.Source) || !sources.Contains(habit.NextSource)) continue;
            CollectionsMarshal.GetValueRefOrAddDefault(contents.Moves, (habit.Node, habit.Move), out _) += count;
            contents.Sources.Add(habit.Source);
            contents.Sources.Add(habit.NextSource);
        }
        if (contents.Moves.Count > 0) contents.Patches.UnionWith(Patches);
        return contents;
    }

    sealed class Open
    {
        public int Depth;
        public string? Name, Kind, Category, Source;
        public readonly List<(string Id, string Name, bool IsOutput)> Pins = new();
    }

    static (string Id, HashSet<Habit> Habits) Read(Stream stream)
    {
        var id = "";
        var pins = new Dictionary<string, (Origin Origin, string Pin, bool IsOutput)>();
        var links = new List<(string From, string To)>();
        var nodes = new Stack<Open>();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true, DtdProcessing = DtdProcessing.Prohibit });
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && nodes.TryPeek(out var ended) && ended.Depth == reader.Depth)
            {
                nodes.Pop();
                if (ended is { Name: { } name, Kind: { } kind, Category: { } category } && s_kinds.Contains(kind))
                    foreach (var pin in ended.Pins) pins[pin.Id] = (new Origin(new NodeName(name, category), kind, ended.Source ?? Unknown), pin.Name, pin.IsOutput);
            }
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.Depth == 0) id = reader.GetAttribute("Id") ?? "";
            nodes.TryPeek(out var node);
            switch (reader.LocalName)
            {
                case "Node" when !reader.IsEmptyElement:
                    nodes.Push(new Open { Depth = reader.Depth });
                    break;
                case "NodeReference" when node?.Depth == reader.Depth - 1:
                    node.Category = reader.GetAttribute("LastCategoryFullName");
                    node.Source = reader.GetAttribute("LastDependency") ?? reader.GetAttribute("LastSymbolSource"); // older versions
                    break;
                // The first choice only says that it is a node
                case "Choice" when node?.Depth == reader.Depth - 2 && node.Pins.Count == 0 && reader.GetAttribute("Kind") is { } kind and not "NodeFlag":
                    (node.Name, node.Kind) = (reader.GetAttribute("Name"), kind);
                    break;
                case "Pin" when node?.Depth == reader.Depth - 1 && reader.GetAttribute("Id") is { } pin && reader.GetAttribute("Name") is { } name:
                    node.Pins.Add((pin, name, reader.GetAttribute("Kind")?.Contains("Output") == true));
                    break;
                case "Link" when reader.GetAttribute("IsHidden") != "true" && reader.GetAttribute("Ids")?.Split(',') is [var from, var to]:
                    links.Add((from, to));
                    break;
            }
        }
        var habits = new HashSet<Habit>();
        foreach (var (from, to) in links)
        {
            if (!pins.TryGetValue(from, out var a) || !pins.TryGetValue(to, out var b) || !a.IsOutput || b.IsOutput) continue;
            var habit = new Habit(a.Origin.Node, new Move(b.Origin.Node, b.Origin.Kind, a.Pin, b.Pin), a.Origin.Source, b.Origin.Source);
            if (IsPlain(habit)) habits.Add(habit);
        }
        return (id, habits);

        // Tabs and new lines separate them in the file
        static bool IsPlain(Habit h) => new[] { h.Node.Name, h.Node.Category, h.Move.Output, h.Move.Input, h.Move.Node.Name, h.Move.Node.Category, h.Source, h.NextSource }
            .All(t => t.AsSpan().IndexOfAny('\t', '\r', '\n') < 0);
    }
}
