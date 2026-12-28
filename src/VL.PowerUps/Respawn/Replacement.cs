using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using VL.Model;

namespace VL.PowerUps.Respawn;

/// <summary>
/// Replaces documents by backups. What was there before is put aside first, so nothing gets lost: if that isn't possible for all of them,
/// none is touched. Documents that are open in vvvv get loaded again.
/// </summary>
sealed class Replacement
{
    readonly record struct Item(string File, string? Kept, Document? Before)
    {
        public Document? After { get; init; }
    }

    readonly List<Item> _items = new();
    readonly List<string> _problems = new();
    long _done;

    /// <summary>After loading a document vvvv updates its pins. That isn't an edit of the user.</summary>
    static readonly TimeSpan s_settling = TimeSpan.FromSeconds(5);

    /// <summary>Where the former versions are.</summary>
    public string Folder { get; private init; } = "";
    public int Count => _items.Count;
    /// <summary>What didn't work, or null.</summary>
    public string? Problem => _problems.Count == 0 ? null : string.Join("\n", _problems);

    /// <param name="root">The folder of the document or the project.</param>
    public static Replacement Run(string root, IReadOnlyList<(string File, Backup Backup)> changes)
    {
        var parent = Path.Combine(root, Backups.FolderName);
        var stamp = DateTime.Now.ToString(Backups.StampFormat, CultureInfo.InvariantCulture);
        var folder = Path.Combine(parent, stamp);
        for (var i = 2; Directory.Exists(folder); i++) folder = Path.Combine(parent, $"{stamp} {i}");
        var result = new Replacement { Folder = folder };
        var prepared = new List<(Item Item, byte[] Content)>();
        try
        {
            foreach (var (file, backup) in changes)
            {
                var content = File.ReadAllBytes(backup.Path);
                using (var stream = new MemoryStream(content))
                    if (XElement.Load(stream).Name.LocalName != "Document") throw new InvalidDataException("The backup isn't a vvvv document.");
                prepared.Add((PutAside(file, Path.Combine(folder, Path.GetRelativePath(root, file))), content));
            }
        }
        catch (Exception e)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true); // only copies, of files that weren't touched
            result._problems.Add($"Nothing was replaced. {e.Message}");
            return result;
        }

        foreach (var (item, content) in prepared)
        {
            try
            {
                Write(item.File, content);
                result._items.Add(item);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                result._problems.Add($"{Path.GetFileName(item.File)} wasn't replaced. {e.Message}");
            }
        }
        for (var i = 0; i < result._items.Count; i++)
        {
            var item = result._items[i];
            if (item.Before == null) continue;
            try
            {
                result._items[i] = item with { After = Reload(item.File) };
            }
            catch (Exception e)
            {
                result._problems.Add($"{Path.GetFileName(item.File)} was replaced, but vvvv can't load it: {e.Message}");
            }
        }
        result._done = Stopwatch.GetTimestamp();
        return result;
    }

    static Item PutAside(string file, string copy)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        var document = Find(file);
        string? kept = null;
        if (File.Exists(file))
        {
            var isUnsaved = document is { IsSaved: false };
            kept = isUnsaved ? Path.ChangeExtension(copy, null) + Backups.LastSaved + Path.GetExtension(copy) : copy;
            File.Copy(file, kept);
        }
        if (document is { IsSaved: false })
        {
            using var memory = new MemoryStream();
            document.SerializeTo(new SavePoint.DocumentChanges.WriteOnly(memory), file); // with the paths it has at its own place
            File.WriteAllBytes(copy, memory.ToArray());
        }
        return new Item(file, kept, document);
    }

    /// <summary>There is no moment in which the file is only half written.</summary>
    static void Write(string file, byte[] content)
    {
        var next = file + ".respawn";
        try
        {
            File.WriteAllBytes(next, content);
            File.Move(next, file, true);
        }
        catch
        {
            if (File.Exists(next)) File.Delete(next);
            throw;
        }
    }

    /// <summary>Call each frame. False as soon as one of the documents was edited: undoing would lose that.</summary>
    public bool CanUndo()
    {
        var isSettling = Stopwatch.GetElapsedTime(_done) < s_settling;
        for (var i = 0; i < Count; i++)
        {
            if (_items[i].After is not { } after) continue;
            if (Find(_items[i].File) is not { } now) return false;
            if (now == after) continue;
            if (!isSettling && now.ChangedSince(after)) return false;
            _items[i] = _items[i] with { After = now };
        }
        return Count > 0;
    }

    /// <summary>Everything is as before, unsaved changes too.</summary>
    public void Undo()
    {
        foreach (var item in _items)
        {
            if (item.Kept != null)
            {
                Write(item.File, File.ReadAllBytes(item.Kept));
                File.SetLastWriteTime(item.File, File.GetLastWriteTime(item.Kept));
            }
            else File.Delete(item.File); // there was none
            if (item.Before is { IsSaved: false } before)
                VLSession.Instance!.CurrentSolution.UpdateChildren((Document d) => d.Identity == before.Identity ? before : d).RestoreAndMakeCurrent();
            else if (item.Before != null) Reload(item.File);
        }
        _items.Clear();
    }

    /// <summary>The same way as vvvv's own Reload.</summary>
    static Document? Reload(string file)
    {
        if (Find(file) is not { } document) return null;
        VLSession.Instance!.TaskFactory.Run(() => document.ReloadAsync()).Solution.RestoreAndMakeCurrent();
        return Find(file);
    }

    static Document? Find(string file) => VLSession.Instance?.CurrentSolution?.Documents.FirstOrDefault(d => string.Equals(d.FilePath, file, StringComparison.OrdinalIgnoreCase));
}
