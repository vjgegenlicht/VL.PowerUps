using System.Xml.Linq;
using VL.Model;
using VL.PowerUps.SavePoint;

namespace VL.PowerUps.Respawn;

/// <summary>A backup to choose, and what would be different with it.</summary>
sealed class Candidate(Backup backup)
{
    public Backup Backup => backup;
    /// <summary>What replacing would change. Null until it was compared.</summary>
    public DocumentChanges? Changes { get; set; }
    /// <summary>It is on the screen, so it's worth comparing.</summary>
    public bool IsWanted { get; set; }
    /// <summary>Pins that only vvvv updated don't count.</summary>
    public bool IsSame => Changes is { Problem: null } changes && changes.Count == changes.Repinned;
}

/// <summary>A document and its backups, the latest first.</summary>
sealed class Entry(string file, Document? document, DateTime? saved, List<Candidate> candidates)
{
    public string File => file;
    /// <summary>If vvvv has loaded it.</summary>
    public Document? Document => document;
    /// <summary>When the file was saved, or null if there is none.</summary>
    public DateTime? Saved => saved;
    public bool IsUnsaved => document is { IsSaved: false };
    public List<Candidate> Candidates => candidates;
    /// <summary>What to replace it with, or null to leave it.</summary>
    public Candidate? Chosen { get; set; }
    public bool WasSuggested { get; set; }
    /// <summary>What to offer first: the latest one of this vvvv, if there is any.</summary>
    public Candidate Best => candidates.Find(c => c.Backup.From == null) ?? candidates[0];

    /// <summary>Within these seconds vvvv may have saved and made a backup of the same.</summary>
    static readonly TimeSpan s_tolerance = TimeSpan.FromSeconds(3);

    public bool IsNewer(Backup backup) => saved is not { } s || backup.Time > s + s_tolerance;

    /// <summary>
    /// The latest backup, if it has something the file doesn't: as after a crash. With unsaved changes at hand those are the latest.
    /// Null if there is none, or if that isn't known yet.
    /// </summary>
    public Candidate? Suggestion
    {
        get
        {
            if (IsUnsaved) return null;
            foreach (var candidate in candidates)
            {
                if (candidate.Backup.IsKept || candidate.Backup.From != null) continue; // the user decided against it, or it could be from a newer vvvv
                if (!IsNewer(candidate.Backup) || candidate.Changes == null || candidate.IsSame) return null;
                if (candidate.Changes.Problem == null) return candidate;
            }
            return null;
        }
    }

    /// <summary>What the user chose stays when the list was made anew, and what is known already.</summary>
    public void TakeOver(Entry old)
    {
        WasSuggested = old.WasSuggested;
        var isSame = old.Document == document && old.Saved == saved;
        foreach (var candidate in candidates)
        {
            if (old.Candidates.Find(c => c.Backup == candidate.Backup) is not { } same) continue;
            if (isSame) candidate.Changes = same.Changes;
            if (old.Chosen == same) Chosen = candidate;
        }
    }

    /// <summary>The next backup to compare to know the suggestion.</summary>
    public Candidate? Open => IsUnsaved ? null : candidates.Where(c => !c.Backup.IsKept && c.Backup.From == null && IsNewer(c.Backup)).SkipWhile(c => c.Changes is { Problem: not null }).FirstOrDefault() is { Changes: null } next ? next : null;
}

/// <summary>Finds and compares, in the background and one after the other.</summary>
sealed class Candidates
{
    Task<List<Entry>>? _search;
    Task? _comparison;
    (Entry Entry, DocumentChanges.Parts Parts)? _current; // for comparing with several backups

    public List<Entry> Entries { get; private set; } = new();
    /// <summary>The first result isn't there yet.</summary>
    public bool IsSearching { get; private set; }
    /// <summary>How many documents a project has.</summary>
    public int Total { get; private set; }

    /// <param name="isProject">All documents in the folder at this path. Otherwise only the one.</param>
    /// <param name="open">What vvvv has loaded, by path.</param>
    /// <param name="keep">Shows the last result until the new one is there.</param>
    public void Search(string path, bool isProject, Dictionary<string, Document> open, bool keep)
    {
        if (!keep) Entries = new();
        IsSearching = !keep;
        _current = null;
        _search = Task.Run(() =>
        {
            var auto = Backups.FindAuto();
            var files = isProject ? Backups.DocumentsIn(path).Take(5000).ToList() : [path];
            Total = files.Count;
            return files.Select(file =>
            {
                var document = open.GetValueOrDefault(file);
                var id = File.Exists(file) ? Backups.IdOf(file, false) : document?.SerializedId;
                var found = auto[Path.GetFileName(file)].Where(b => Backups.IdOf(b.Path, true) is { } other && other == id).Concat(Backups.FindKept(file));
                return new Entry(file, document, File.Exists(file) ? File.GetLastWriteTime(file) : null, found.OrderByDescending(b => b.Time).Select(b => new Candidate(b)).ToList());
            }).Where(e => !isProject || e.Candidates.Count > 0).ToList();
        });
    }

    /// <summary>Call each frame. Returns true if there is something new to show.</summary>
    public bool Tick()
    {
        var isNew = false;
        if (_search is { IsCompleted: true } search)
        {
            _search = null;
            IsSearching = false;
            var before = Entries.ToDictionary(e => e.File);
            Entries = search.IsCompletedSuccessfully ? search.Result : new();
            foreach (var entry in Entries)
                if (before.TryGetValue(entry.File, out var old)) entry.TakeOver(old);
            isNew = true;
        }
        if (_comparison is { IsCompleted: false }) return isNew;
        isNew |= _comparison != null;
        _comparison = null;
        foreach (var entry in Entries)
        {
            if ((entry.Open ?? entry.Candidates.Find(c => c.IsWanted && c.Changes == null)) is not { } candidate) continue;
            _comparison = Task.Run(() => Compare(entry, candidate));
            break;
        }
        return isNew;
    }

    void Compare(Entry entry, Candidate candidate)
    {
        try
        {
            if (_current is not { } current || current.Entry != entry)
                _current = current = (entry, entry.Document is { } document ? DocumentChanges.Parts.Of(document)
                    : File.Exists(entry.File) ? DocumentChanges.Parts.Of(XElement.Load(entry.File)) : new DocumentChanges.Parts());
            candidate.Changes = DocumentChanges.Compare(current.Parts, DocumentChanges.Parts.Of(XElement.Load(candidate.Backup.Path)));
        }
        catch (Exception e)
        {
            candidate.Changes = new DocumentChanges(0, 0, 0, 0, 0, 0, []) { Problem = "Can't be read: " + e.Message };
        }
    }

    /// <summary>Lets go of everything until the next search.</summary>
    public void Clear()
    {
        _search = null;
        _current = null;
        Entries = new();
    }
}
