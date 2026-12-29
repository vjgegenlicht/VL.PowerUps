using System.Diagnostics;
using System.Runtime.InteropServices;
using VL.Lang.Symbols;
using VL.Model;

namespace VL.PowerUps.Summon;

/// <summary>A node as it is written in a patch.</summary>
readonly record struct NodeName(string Name, string Category)
{
    public static NodeName Of(Node node) => new(node.NodeReference.Name.ToString(),
        node.NodeReference.LastCategoryFullName is { Length: > 0 } category ? category : (node.GetSymbol() as INodeSymbol)?.NodeDefinition?.ParentCategory?.Category.FullName ?? "");
}

/// <summary>What was connected below a node: from which output, to which input of what.</summary>
readonly record struct Move(NodeName Node, string Kind, string Output, string Input);

/// <summary>
/// The dictionary: which node usually comes below which. It comes from plain text files, those in the folder "habits" of the package
/// and the one of the user. Nothing is learned in the background, only the user adds patches, see <see cref="DictionaryDialog"/>.
/// </summary>
sealed class Habits
{
    const string Title = "# VL.PowerUps dictionary 1";
    const int OwnWeight = 5; // what the user added counts more than what is usual for others

    readonly Dictionary<NodeName, Dictionary<Move, int>> _moves = new();
    Dictionary<string, List<Move>>? _common;

    /// <summary>Changes when the user added something.</summary>
    public static int Version { get; private set; }

    public int Count { get; private set; }
    public int OwnCount { get; private set; }
    /// <summary>The files public libraries consist of. A node from anywhere else may be private.</summary>
    public HashSet<string> PublicSources { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Named after Combo, the ring of suggestions this was made for. People may have such a file, so the name stays.</summary>
    public static string OwnFile => Path.Combine(VLSession.UserDocumentFolder, "VL.PowerUps.combo.tsv");

    // lib\net10.0-windows7.0\VL.PowerUps.dll
    static string Folder => Path.Combine(Path.GetDirectoryName(typeof(Habits).Assembly.Location) ?? "", "..", "..", "habits");

    public static Habits Load()
    {
        var habits = new Habits();
        foreach (var file in Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.tsv") : []) Add(file, 1);
        habits.OwnCount = Add(OwnFile, OwnWeight);
        return habits;

        int Add(string file, int weight)
        {
            if (Contents.Read(file) is not { } contents) return 0;
            foreach (var ((node, move), count) in contents.Moves)
            {
                if (!habits._moves.TryGetValue(node, out var moves)) habits._moves[node] = moves = new();
                ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(moves, move, out var isKnown);
                sum += count * weight;
                if (!isKnown) habits.Count++;
            }
            if (weight == 1) habits.PublicSources.UnionWith(contents.Sources);
            return contents.Moves.Count;
        }
    }

    static Task<Habits>? s_latest;
    static int s_latestVersion;

    /// <summary>Read when one needs it for the first time and after the user added something.</summary>
    public static Task<Habits> Get()
    {
        if (s_latest is null or { IsFaulted: true } || s_latestVersion != Version) (s_latest, s_latestVersion) = (Task.Run(Prepared), Version);
        return s_latest;

        static Habits Prepared()
        {
            var habits = Load();
            habits.Popularity(default); // these two take a moment the first time
            habits.AfterAny("");
            return habits;
        }
    }

    public static void Forget() => s_latest = null;

    Dictionary<NodeName, int>? _popularity;

    /// <summary>How often a node is used, above and below others.</summary>
    public int Popularity(NodeName node)
    {
        if (_popularity == null)
        {
            var all = new Dictionary<NodeName, int>();
            foreach (var (above, moves) in _moves)
                foreach (var (move, count) in moves)
                {
                    CollectionsMarshal.GetValueRefOrAddDefault(all, above, out _) += count;
                    CollectionsMarshal.GetValueRefOrAddDefault(all, move.Node, out _) += count;
                }
            _popularity = all;
        }
        return _popularity.GetValueOrDefault(node);
    }

    /// <summary>What usually comes after a node, the most frequent first. If it was never used, what comes after its relatives:
    /// those with the same name in the same main category, like the Damper of Animation and the one of Animation.FrameBased.</summary>
    public IEnumerable<Move> After(NodeName node)
    {
        if (!_moves.TryGetValue(node, out var moves))
        {
            moves = new();
            foreach (var (other, theirs) in _moves)
                if (other.Name == node.Name && Root(other) == Root(node))
                    foreach (var (move, count) in theirs) CollectionsMarshal.GetValueRefOrAddDefault(moves, move, out _) += count;
        }
        return moves.OrderByDescending(m => m.Value).Select(m => m.Key);

        static string Root(NodeName n) => n.Category.Split('.')[0];
    }

    /// <summary>What usually comes after an output with this name, whatever the node is. A guess for nodes nobody has used yet.</summary>
    public IReadOnlyList<Move> AfterAny(string output)
    {
        _common ??= _moves.Values.SelectMany(m => m).GroupBy(m => m.Key.Output).ToDictionary(g => g.Key,
            g => g.GroupBy(m => m.Key).OrderByDescending(m => m.Sum(x => x.Value)).Select(m => m.Key).Take(30).ToList());
        return _common.GetValueOrDefault(output) ?? [];
    }

    /// <summary>Adds to the file of the user. Returns how many habits it has now. Fails with an IOException if it can't be written.</summary>
    public static int AddToOwn(Contents added)
    {
        var all = Contents.Read(OwnFile) ?? new Contents();
        all.Add(added);
        all.Write(OwnFile);
        Version++;
        return all.Moves.Count;
    }

    /// <summary>
    /// What is in a file. One habit per line, sorted, with tabs in between: how many patches do it, node, its category, output, next node,
    /// its category, input, kind. That is easy to read, compare and merge, and loads fast.
    /// </summary>
    public sealed class Contents
    {
        public Dictionary<(NodeName Node, Move Move), int> Moves { get; } = new();
        /// <summary>Where the nodes come from.</summary>
        public SortedSet<string> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Marks of the patches in it, so that none counts twice. They don't tell which patches these are.</summary>
        public SortedSet<string> Patches { get; } = new(StringComparer.Ordinal);

        public void Add(Contents other)
        {
            foreach (var (key, count) in other.Moves) CollectionsMarshal.GetValueRefOrAddDefault(Moves, key, out _) += count;
            Sources.UnionWith(other.Sources);
            Patches.UnionWith(other.Patches);
        }

        /// <summary>Null if there is none.</summary>
        public static Contents? Read(string file)
        {
            if (!File.Exists(file)) return null;
            var contents = new Contents();
            var texts = new HashSet<string>(); // the same names come again and again
            try
            {
                foreach (var line in File.ReadLines(file))
                    switch (line.Split('\t'))
                    {
                        case ["source", var source]: contents.Sources.Add(source); break;
                        case ["patch", var patch]: contents.Patches.Add(patch); break;
                        case [var count, var name, var category, var output, var next, var nextCategory, var input, var kind] when int.TryParse(count, out var n) && n > 0:
                            CollectionsMarshal.GetValueRefOrAddDefault(contents.Moves,
                                (new(Same(name), Same(category)), new(new(Same(next), Same(nextCategory)), Same(kind), Same(output), Same(input))), out _) += n;
                            break;
                    }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"VL.PowerUps, Summon: {e.Message}");
            }
            return contents;

            string Same(string text)
            {
                if (texts.TryGetValue(text, out var known)) return known;
                texts.Add(text);
                return text;
            }
        }

        public void Write(string file)
        {
            var lines = Moves.Select(m => string.Join('\t', m.Value, m.Key.Node.Name, m.Key.Node.Category, m.Key.Move.Output,
                m.Key.Move.Node.Name, m.Key.Move.Node.Category, m.Key.Move.Input, m.Key.Move.Kind));
            // By name, so that a change stays a small difference
            var text = new List<string> { Title };
            text.AddRange(Sources.Select(s => $"source\t{s}"));
            text.AddRange(Patches.Select(p => $"patch\t{p}"));
            text.AddRange(lines.OrderBy(l => l[(l.IndexOf('\t') + 1)..], StringComparer.Ordinal));
            // Never half a file
            var temporary = $"{file}.{Environment.ProcessId}.tmp";
            File.WriteAllLines(temporary, text);
            File.Move(temporary, file, true);
        }
    }
}
