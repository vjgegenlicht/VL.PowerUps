using System.Xml.Linq;
using VL.Model;

namespace VL.PowerUps.SavePoint;

enum ChangeLevel { None, Minor, Small, Medium, Heavy }

/// <summary>What is different between a document in the editor and its file.</summary>
/// <param name="Places">The definitions the changes are in, those with the most changes first. The id is empty for the document itself.</param>
/// <param name="Links">Links that were added, removed or connected differently.</param>
/// <param name="Repinned">Nodes that only got other pins. vvvv does that by itself when the definition of a node was changed, which is
/// why documents one didn't even touch want to be saved.</param>
sealed record DocumentChanges(int Added, int Removed, int Edited, int Links, int Repinned, int Moved, IReadOnlyList<(string Id, string Name, int Count)> Places)
{
    /// <summary>The document was never saved.</summary>
    public bool IsNew { get; init; }
    /// <summary>Why it couldn't be compared, or null.</summary>
    public string? Problem { get; init; }

    public int Count => Added + Removed + Edited + Links + Repinned + Moved;

    public ChangeLevel Level => (Added + Removed + Edited + Links) switch
    {
        0 => Moved + Repinned > 0 ? ChangeLevel.Minor : ChangeLevel.None,
        <= 8 => ChangeLevel.Small,
        <= 50 => ChangeLevel.Medium,
        _ => ChangeLevel.Heavy,
    };

    /// <summary>The verdict in one or two words.</summary>
    public string Verdict => Problem != null ? "Changed"
        : IsNew ? "Never saved"
        : Level switch
        {
            ChangeLevel.None => "No real changes",
            ChangeLevel.Minor => Repinned == 0 ? "Only moved" : "Nothing patched",
            ChangeLevel.Small => "Small edit",
            ChangeLevel.Medium => "Edited",
            _ => "Heavily edited",
        };

    public string Numbers => Problem ?? string.Join(", ", new[] { (Added, "added"), (Removed, "removed"), (Edited, "edited"), (Links, Links == 1 ? "link" : "links"), (Moved, "moved"), (Repinned, "got new pins") }
        .Where(n => n.Item1 > 0).Select(n => $"{n.Item1} {n.Item2}"));

    /// <summary>
    /// Compares a document with its file. Both get written the way vvvv saves them, so what an older file only spells differently
    /// doesn't count. Takes a moment for large documents, so don't call it on the editor's thread. A document never changes, so that's safe.
    /// </summary>
    public static async Task<DocumentChanges> FindAsync(Document document, SavedState saved)
    {
        try
        {
            var before = await saved.GetAsync(document.FilePath).ConfigureAwait(false);
            var after = Parts.Of(document);
            return before == null ? Compare(new Parts(), after) with { IsNew = true } : Compare(before, after);
        }
        catch (Exception e)
        {
            return new DocumentChanges(0, 0, 0, 0, 0, 0, []) { Problem = "Can't compare it with the file: " + e.Message };
        }
    }

    internal static DocumentChanges Compare(Parts before, Parts after)
    {
        HashSet<string> added = new(), removed = new(), edited = new(), links = new(), repinned = new(), moved = new();
        var places = new Dictionary<string, (string Name, HashSet<string> Things)>();
        foreach (var (id, part) in after.All)
        {
            if (!before.All.TryGetValue(id, out var old)) Note(part.Thing == id ? added : part.Kind == "Pin" ? repinned : edited, part, after);
            else if (old.Content != part.Content || old.Parent != part.Parent) Note(edited, part, after);
            else if (old.Bounds != part.Bounds) Note(moved, part, after);
        }
        foreach (var (id, part) in before.All)
            if (!after.All.ContainsKey(id)) Note(part.Thing == id ? removed : part.Kind == "Pin" ? repinned : edited, part, before);

        // Each thing counts once, with the most that happened to it. Pins come and go with their node.
        edited.ExceptWith(added);
        edited.ExceptWith(removed);
        repinned.ExceptWith(added);
        repinned.ExceptWith(removed);
        repinned.ExceptWith(edited);
        moved.ExceptWith(added);
        moved.ExceptWith(edited);
        repinned.ExceptWith(moved);
        return new DocumentChanges(added.Count, removed.Count, edited.Count, links.Count, repinned.Count, moved.Count,
            places.Select(p => (p.Key, p.Value.Name, p.Value.Things.Count)).OrderByDescending(p => p.Count).ToArray());

        void Note(HashSet<string> set, Part part, Parts source)
        {
            (part.Kind == "Link" ? links : set).Add(part.Thing);
            if (!places.TryGetValue(part.Place, out var place)) places[part.Place] = place = (source.Names.GetValueOrDefault(part.Place, ""), new());
            place.Things.Add(part.Thing);
        }
    }

    /// <summary>The content of files, read when needed and again only if they were changed.</summary>
    public sealed class SavedState
    {
        readonly Dictionary<string, (DateTime Time, long Length, Parts Parts)> _files = new();

        internal async Task<Parts?> GetAsync(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            lock (_files)
                if (_files.TryGetValue(path, out var known) && known.Time == file.LastWriteTimeUtc && known.Length == file.Length) return known.Parts;
            var parts = Parts.Of(await Document.DeserializeFromAsync(path).ConfigureAwait(false));
            lock (_files) _files[path] = (file.LastWriteTimeUtc, file.Length, parts);
            return parts;
        }

        public void Clear()
        {
            lock (_files) _files.Clear();
        }
    }

    /// <param name="Thing">What the user would say was changed: the node a pin belongs to, for example.</param>
    /// <param name="Place">The definition it is in.</param>
    internal readonly record struct Part(string Kind, string Thing, string Place, string Parent, string Bounds, int Content);

    /// <summary>Everything in a document that has an id.</summary>
    internal sealed class Parts
    {
        public Dictionary<string, Part> All { get; } = new();
        public Dictionary<string, string> Names { get; } = new();

        public static Parts Of(Document document)
        {
            using var memory = new MemoryStream();
            document.SerializeTo(new WriteOnly(memory), document.FilePath);
            memory.Position = 0;
            return Of(XElement.Load(memory));
        }

        /// <summary>The same for a file, as it is. It may lie somewhere else than the document it belongs to.</summary>
        public static Parts Of(XElement document)
        {
            var parts = new Parts();
            // The document element itself holds the version of vvvv, that isn't an edit
            foreach (var child in document.Elements()) parts.Add(child, "", "", "");
            return parts;
        }

        void Add(XElement element, string thing, string place, string parent)
        {
            var id = (string?)element.Attribute("Id");
            if (id == null) return;
            var kind = element.Name.LocalName;
            // Pins, patches and the like belong to the node around them
            if (thing.Length == 0 || kind is "Node" or "Pad" or "Link" or "ControlPoint" or "Overlay" || kind == "Canvas" && element.Attribute("Name") != null) thing = id;

            var content = new HashCode();
            content.Add(kind);
            foreach (var attribute in element.Attributes())
                if (attribute.Name.LocalName is not ("Id" or "Bounds")) { content.Add(attribute.Name.LocalName); content.Add(attribute.Value); }
            if (!element.HasElements) content.Add(element.Value);
            foreach (var child in element.Elements())
                if (child.Attribute("Id") == null) content.Add(child.ToString(SaveOptions.DisableFormatting));
            All[id] = new Part(kind, thing, place, parent, (string?)element.Attribute("Bounds") ?? "", content.ToHashCode());

            if (kind == "Node" && IsDefinition(element))
            {
                place = id;
                Names[id] = (string?)element.Attribute("Name") ?? "";
            }
            foreach (var child in element.Elements()) Add(child, thing, place, id);
        }

        static bool IsDefinition(XElement node) => node.Elements().FirstOrDefault(e => e.Name.LocalName == "NodeReference")?.Elements()
            .Any(c => ((string?)c.Attribute("Kind"))?.EndsWith("Definition") == true) == true;
    }

    /// <summary>vvvv reports each document that is written to a stream one can read from as saved. This one it can't read.</summary>
    internal sealed class WriteOnly(Stream target) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => target.Length;
        public override long Position { get => target.Position; set => throw new NotSupportedException(); }
        public override void Flush() => target.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => target.Write(buffer, offset, count);
    }
}
