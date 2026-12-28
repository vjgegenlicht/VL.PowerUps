using System.Diagnostics;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.SavePoint;

/// <summary>
/// The documents vvvv would ask about when it is closed, and those from installed packages, about which it doesn't: there the changes would just be gone. While nothing changes, checking for news only compares a reference.
/// After an edit it waits until the user pauses, but not for long, and then compares the document with its file in the background.
/// </summary>
sealed class UnsavedDocuments
{
    public sealed class Entry(Document document, bool isPackage)
    {
        /// <summary>It belongs to an installed package. vvvv never saves it by itself.</summary>
        public bool IsPackage => isPackage;
        /// <summary>Many of those only count as changed because vvvv updated some pins while it loaded them. Nobody would miss that.</summary>
        public bool IsWorthShowing => !IsPackage || BeforeReset != null || Changes is { } changes
            && (changes.Problem != null || changes.Level >= ChangeLevel.Small || EditedAt != null && changes.Moved > 0);
        public Document Document { get; set; } = document;
        /// <summary>Null until it was compared for the first time.</summary>
        public DocumentChanges? Changes { get; set; }
        /// <summary>The document as it was before the user reset it. Null if it wasn't.</summary>
        public Document? BeforeReset { get; set; }
        public Task<DocumentChanges>? Search { get; set; }
        public Document? Searched { get; set; }
        /// <summary>When to compare it again.</summary>
        public long Due { get; set; }
        /// <summary>The first edit that isn't in <see cref="Changes"/> yet, or 0.</summary>
        public long PendingSince { get; set; }
        /// <summary>The last edit. Null if it was made before the window was opened.</summary>
        public long? EditedAt { get; set; }
        /// <summary>The file as it was when it was compared.</summary>
        public (DateTime Time, long Length) File { get; set; }

        /// <summary>There was an edit that isn't counted yet.</summary>
        public bool IsPending => PendingSince != 0;

        /// <summary>When it was edited last, or empty.</summary>
        public string Age => EditedAt is not { } at ? "" : Stopwatch.GetElapsedTime(at) switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalHours: < 1 } age => $"{(int)age.TotalMinutes} min ago",
            var age => $"{(int)age.TotalHours} h ago",
        };
        internal string ShownAge { get; set; } = "";
    }

    static readonly long s_pause = Stopwatch.Frequency / 2, s_longest = Stopwatch.Frequency * 3 / 2;

    readonly DocumentChanges.SavedState _saved = new();
    readonly List<Entry> _entries = new();
    Solution? _solution;
    long _nextLook, _nextCheck;
    Task<(Entry Entry, (DateTime, long) File)[]>? _check;

    /// <summary>What to show, those from packages last.</summary>
    public IReadOnlyList<Entry> Entries { get; private set; } = [];
    /// <summary>How many vvvv can save.</summary>
    public int Count => _entries.Count(e => e.BeforeReset == null && !e.IsPackage);

    /// <summary>Call each frame. Returns true if there is something new to show.</summary>
    public bool Tick()
    {
        if (!Look()) return false;
        Entries = _entries.Where(e => e.IsWorthShowing).OrderBy(e => e.IsPackage).ToArray();
        return true;
    }

    bool Look()
    {
        var changed = false;
        if (VLSession.Instance is not { CurrentSolution: { } solution } session) return false;
        // While something is dragged there is a new one with each move of the mouse
        if (solution != _solution && Stopwatch.GetTimestamp() is var now && now >= _nextLook)
        {
            _nextLook = now + Stopwatch.Frequency / 5;
            var isFirst = _solution == null;
            _solution = solution;
            changed = Update(session, solution, isFirst);
        }
        changed |= CheckFiles();
        foreach (var entry in _entries)
        {
            if (entry.Age is var age && age != entry.ShownAge)
            {
                entry.ShownAge = age;
                changed = true;
            }
            if (entry.Search is { IsCompleted: true } search)
            {
                entry.Changes = search.Result;
                entry.Search = null;
                if (entry.Searched == entry.Document) entry.PendingSince = 0;
                changed = true;
            }
            if (entry.Search != null || entry.Searched == entry.Document || entry.BeforeReset != null || Stopwatch.GetTimestamp() < entry.Due) continue;
            var document = entry.Searched = entry.Document;
            entry.Search = Task.Run(() =>
            {
                entry.File = StateOf(document.FilePath);
                return DocumentChanges.FindAsync(document, _saved);
            });
        }
        return changed;
    }

    /// <summary>Something else may write the files too, version control for example. A look at their dates every two seconds is enough.</summary>
    bool CheckFiles()
    {
        if (_check is { IsCompleted: true } check)
        {
            _check = null;
            foreach (var (entry, file) in check.Result)
                if (entry.Search == null && entry.Searched == entry.Document && file != entry.File) entry.Searched = null; // compare again
        }
        var now = Stopwatch.GetTimestamp();
        if (_check != null || _entries.Count == 0 || now < _nextCheck) return false;
        _nextCheck = now + Stopwatch.Frequency * 2;
        var entries = _entries.Where(e => e.Changes != null).ToArray();
        _check = Task.Run(() => entries.Select(e => (e, StateOf(e.Document.FilePath))).ToArray()); // it can lie on a slow drive
        return false;
    }

    static (DateTime, long) StateOf(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true } file ? (file.LastWriteTimeUtc, file.Length) : default;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return default;
        }
    }

    bool Update(VLSession session, Solution solution, bool isFirst)
    {
        var changed = false;
        var now = Stopwatch.GetTimestamp();
        var unsaved = new Dictionary<DocumentId, Document>();
        foreach (var document in solution.Documents)
            if (!document.IsSaved && !document.IsReadOnly) unsaved[document.Identity] = document;

        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (unsaved.Remove(entry.Document.Identity, out var document))
            {
                if (document.ChangedSince(entry.Document))
                {
                    entry.BeforeReset = null; // edited again, from here on the old version would undo that too
                    changed = true;
                    entry.EditedAt = now;
                    if (!entry.IsPending) entry.PendingSince = now;
                    entry.Due = Math.Min(now + s_pause, entry.PendingSince + s_longest); // someone who drags a value for a long time wants to see it too
                    entry.Document = document;
                }
            }
            else if (entry.BeforeReset == null || solution.GetDocument(entry.Document.Identity) == null)
            {
                _entries.RemoveAt(i);
                changed = true;
            }
        }
        foreach (var document in unsaved.Values.OrderBy(d => d.Name)) _entries.Add(new Entry(document, session.IsPackageFile(document)) { EditedAt = isFirst ? null : now });
        return changed | unsaved.Count > 0;
    }

    public void Save(Entry entry)
    {
        if (Latest(entry) is { } document) VLSession.Instance!.SaveDocument(document);
    }

    /// <summary>Asks where to. The file in the package stays as it is.</summary>
    public void SaveCopy(Entry entry)
    {
        if (Latest(entry) is { } document && VLSession.Instance!.SaveDocumentAs(document) is { } copy) ActivePatch.Open(copy.Canvas);
    }

    public void SaveAll() => VLSession.Instance!.SaveAllDocuments();

    /// <summary>Goes back to what the file says, the same way as vvvv's own Reload. <see cref="TakeBack"/> undoes it.</summary>
    public void Reset(Entry entry)
    {
        if (Latest(entry) is not { } document) return;
        entry.BeforeReset = document;
        VLSession.Instance!.TaskFactory.Run(() => document.ReloadAsync()).Solution.RestoreAndMakeCurrent();
    }

    /// <summary>Brings back what the user had before the reset.</summary>
    public void TakeBack(Entry entry)
    {
        if (entry.BeforeReset is not { } before || Latest(entry) == null) return;
        entry.BeforeReset = null;
        entry.Searched = null;
        VLSession.Instance!.CurrentSolution.UpdateChildren((Document d) => d.Identity == before.Identity ? before : d).RestoreAndMakeCurrent();
    }

    static Document? Latest(Entry entry) => VLSession.Instance?.CurrentSolution?.GetDocument(entry.Document.Identity);

    /// <summary>Lets go of all documents until the next Tick.</summary>
    public void Pause()
    {
        _entries.Clear();
        Entries = [];
        _saved.Clear();
        _solution = null;
    }
}
