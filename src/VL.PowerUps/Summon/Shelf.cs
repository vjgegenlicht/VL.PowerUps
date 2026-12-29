using System.Diagnostics;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

/// <summary>
/// What stays from one time to the next: the banks with their filters, the nodes with a star, whether advanced ones are listed, and which libraries aren't new any more.
/// In a file next to vvvv's settings. Several vvvv can change it, so each change is made in the file as it is by then.
/// </summary>
sealed class Shelf
{
    public const int Banks = 4;
    const int MaxLabels = 6;

    /// <summary>One filter of a bank. It can be switched off without losing it.</summary>
    public sealed class Label
    {
        public string Library { get; set; } = "";
        public string Category { get; set; } = "";
        public string Sort { get; set; } = nameof(FilterSort.Place);
        public string? Type { get; set; }
        public bool IsOn { get; set; }

        internal Filter Filter
        {
            get => new(Library, Category) { Sort = Enum.TryParse<FilterSort>(Sort, out var sort) && (Type != null || sort is FilterSort.Place or FilterSort.Star) ? sort : FilterSort.Place, Type = Type };
            init => (Library, Category, Sort, Type) = (value.Library, value.Category, value.Sort.ToString(), value.Type);
        }

        // How many nodes it has here. In a document without the library that's none, then it isn't there.
        NodeIndex? _countedIn;
        Filter _counted;
        int _count;

        internal int CountIn(NodeIndex index)
        {
            if (_countedIn == index && _counted == Filter) return _count;
            (_countedIn, _counted) = (index, Filter);
            return _count = index.Entries.Count(_counted.Has);
        }
    }

    public sealed class Contents
    {
        public List<List<Label>> Banks { get; set; } = [];
        /// <summary>The bank that is on. 0 for none, that's all nodes.</summary>
        public int Bank { get; set; }
        public List<Label>? Labels { get; set; } // from before there were banks
        public List<string> Stars { get; set; } = [];
        public List<string> Shown { get; set; } = [];
        public List<string> Libraries { get; set; } = [];

        internal Contents Complete()
        {
            if (Banks.Count == 0 && Labels is { Count: > 0 } old)
            {
                if (old.Exists(l => l.IsOn)) Bank = 1;
                else old[0].IsOn = true;
                Banks.Add(old);
            }
            Labels = null;
            while (Banks.Count < Shelf.Banks) Banks.Add([]);
            Bank = Math.Clamp(Bank, 0, Shelf.Banks);
            return this;
        }
    }

    static string FilePath => Path.Combine(VLSession.UserDocumentFolder, "VL.PowerUps.summon.view.json");
    static Task s_writing = Task.CompletedTask;

    readonly Contents _contents;
    readonly HashSet<NodeName> _stars;
    readonly HashSet<string> _libraries;
    static DateTime _written;
    readonly List<Label> _loose = []; // when all banks are taken. Only until the next bank, or until it is closed.
    (int Bank, List<Label> Labels)? _before;

    /// <summary>False if another vvvv changed the file.</summary>
    public bool IsCurrent => !s_writing.IsCompleted || File.GetLastWriteTimeUtc(FilePath) == _written;

    public Shelf()
    {
        try
        {
            _written = File.GetLastWriteTimeUtc(FilePath);
            _contents = JsonFile.Read<Contents>(FilePath) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _written = default;
            _contents = new();
        }
        _contents.Complete();
        _stars = _contents.Stars.Select(s => s.Split('|', 2)).Where(s => s.Length == 2).Select(s => new NodeName(s[1], s[0])).ToHashSet();
        _libraries = _contents.Libraries.ToHashSet();
        foreach (var name in _contents.Shown)
            if (Enum.TryParse<Aspect>(name, out var aspect)) Shown[(int)aspect] = true;
    }

    // ---- Banks. Every change is written at once, there is nothing to save.

    /// <summary>The one that is on. 0 for none.</summary>
    public int Bank
    {
        get => _contents.Bank;
        set
        {
            _loose.Clear();
            if (_contents.Bank == value) return;
            _contents.Bank = value;
            Write(all => all.Bank = value);
        }
    }

    /// <summary>Starts with all nodes. That's only for this time, so it isn't written.</summary>
    public void Rest() => _contents.Bank = 0;

    public void Close() => _loose.Clear();

    List<Label> Current => Bank == 0 ? _loose : _contents.Banks[Bank - 1];
    public IReadOnlyList<Label> Labels => Current;
    public IReadOnlyList<Label> LabelsOf(int bank) => _contents.Banks[bank - 1];
    public bool IsUsed => _loose.Count > 0 || _contents.Banks.Exists(b => b.Count > 0);
    public bool HasEmpty => _contents.Banks.Exists(b => b.Count == 0);
    /// <summary>0 if all are empty.</summary>
    public int FirstUsed => _contents.Banks.FindIndex(b => b.Count > 0) + 1;

    /// <summary>With no bank on it goes to the first empty one, so none is changed by accident.</summary>
    /// <returns>What the user should know about it.</returns>
    public string? Add(Filter filter)
    {
        var message = (string?)null;
        if (Bank == 0 && _loose.Count == 0)
        {
            var free = _contents.Banks.FindIndex(b => b.Count == 0) + 1;
            if (free > 0) Bank = free;
            message = free > 0 ? $"now in bank {free}" : "only for now, all banks are in use";
        }
        var labels = Current;
        var label = labels.Find(l => l.Filter == filter);
        if (label == null && labels.Count >= MaxLabels) return $"no more than {MaxLabels} in a bank";
        Remember();
        if (label == null) labels.Add(label = new() { Filter = filter });
        // Skia and a folder of it: together that would be all of Skia again
        foreach (var other in labels)
            if (other != label && (other.Filter.Contains(filter) || filter.Contains(other.Filter))) other.IsOn = false;
        label.IsOn = true;
        Store();
        return message;
    }

    public void Switch(Label label)
    {
        Remember();
        label.IsOn = !label.IsOn;
        Store();
    }

    public void Remove(Label label)
    {
        Remember();
        Current.Remove(label);
        Store();
    }

    /// <summary>The bank as it was before the last change. A second time: as it was after it.</summary>
    public bool Undo()
    {
        if (_before is not { } before) return false;
        if (before.Bank != Bank) Bank = before.Bank;
        Remember();
        Current.Clear();
        Current.AddRange(before.Labels);
        Store();
        return true;
    }

    void Remember() => _before = (Bank, Copy(Current));

    static List<Label> Copy(List<Label> labels) => labels.ConvertAll(l => new Label { Filter = l.Filter, IsOn = l.IsOn });

    void Store()
    {
        if (Bank == 0) return;
        var (bank, labels) = (Bank, Copy(Current));
        Write(all => all.Banks[bank - 1] = labels);
    }

    // ---- The rest

    public IEnumerable<NodeName> Stars => _stars;
    public bool HasStar(NodeName node) => _stars.Contains(node);

    public void SwitchStar(NodeName node)
    {
        var key = $"{node.Category}|{node.Name}";
        if (_stars.Remove(node)) Write(all => all.Stars.Remove(key));
        else
        {
            _stars.Add(node);
            Write(all =>
            {
                if (!all.Stars.Contains(key)) all.Stars.Add(key);
            });
        }
    }

    /// <summary>For each <see cref="Aspect"/>: whether it is listed like all others.</summary>
    public bool[] Shown { get; } = [true, false, false, false];

    public void SwitchShown(Aspect aspect)
    {
        var isShown = Shown[(int)aspect] = !Shown[(int)aspect];
        Write(all =>
        {
            all.Shown.Remove(aspect.ToString());
            if (isShown) all.Shown.Add(aspect.ToString());
        });
    }

    /// <summary>One that wasn't there the last time. At the very first time none is.</summary>
    public bool IsNew(string library) => _libraries.Count > 0 && !_libraries.Contains(library);

    /// <summary>They aren't new any more.</summary>
    public void Know(IEnumerable<string> libraries)
    {
        var added = libraries.Where(_libraries.Add).ToList();
        if (added.Count > 0) Write(all => all.Libraries = all.Libraries.Union(added).ToList());
    }

    public bool KnowsLibraries => _libraries.Count > 0;

    /// <summary>One after the other, in the background.</summary>
    static void Write(Action<Contents> change) => s_writing = s_writing.ContinueWith(_ =>
    {
        try
        {
            JsonFile.Change<Contents>(FilePath, all => change(all.Complete()));
            _written = File.GetLastWriteTimeUtc(FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"VL.PowerUps, Summon: {e.Message}");
        }
    }, TaskScheduler.Default);
}
