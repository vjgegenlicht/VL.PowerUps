using System.Diagnostics;
using VL.Model;
using VL.PowerUps.Combo;
using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

/// <summary>
/// What stays from one time to the next: the places the user worked in, the nodes with a star, whether advanced ones are listed, and which libraries aren't new any more.
/// In a file next to vvvv's settings. Several vvvv can change it, so each change is made in the file as it is by then.
/// </summary>
sealed class Shelf
{
    const int MaxLabels = 6;

    /// <summary>A library or folder to stay in. It can be switched off without losing it.</summary>
    public sealed class Label
    {
        public string Library { get; set; } = "";
        public string Category { get; set; } = "";
        public bool IsOn { get; set; }
        public DateTime Last { get; set; }

        internal Filter Filter
        {
            get => new(Library, Category);
            set => (Library, Category) = (value.Library, value.Category);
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
        public List<Label> Labels { get; set; } = [];
        public List<string> Stars { get; set; } = [];
        public List<string> Shown { get; set; } = [];
        public List<string> Libraries { get; set; } = [];
    }

    static string FilePath => Path.Combine(VLSession.UserDocumentFolder, "VL.PowerUps.summon.view.json");
    static Task s_writing = Task.CompletedTask;

    readonly Contents _contents;
    readonly HashSet<NodeName> _stars;
    readonly HashSet<string> _libraries;
    bool _isChanged;

    public Shelf()
    {
        try
        {
            _contents = JsonFile.Read<Contents>(FilePath) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _contents = new();
        }
        _stars = _contents.Stars.Select(s => s.Split('|', 2)).Where(s => s.Length == 2).Select(s => new NodeName(s[1], s[0])).ToHashSet();
        _libraries = _contents.Libraries.ToHashSet();
        foreach (var name in _contents.Shown)
            if (Enum.TryParse<Aspect>(name, out var aspect)) Shown[(int)aspect] = true;
    }

    // ---- Labels. They change with every step into a folder, so they are only written in the end.

    public IReadOnlyList<Label> Labels => _contents.Labels;

    /// <summary>Only this one is on then. A step into a folder of a label that is on takes the label along.</summary>
    public void Enter(Filter filter)
    {
        var from = _contents.Labels.Find(l => l.IsOn && l.Filter.Contains(filter));
        var label = _contents.Labels.Find(l => l.Filter == filter) ?? from;
        if (label == null)
        {
            _contents.Labels.Add(label = new());
            if (_contents.Labels.Count > MaxLabels) _contents.Labels.Remove(_contents.Labels.Where(l => l != label).MinBy(l => l.Last)!);
        }
        foreach (var other in _contents.Labels) other.IsOn = other == label;
        label.Filter = filter;
        label.Last = DateTime.UtcNow;
        _isChanged = true;
    }

    /// <summary>One step up. If there is one like that already, they become one.</summary>
    public void MoveTo(Label label, Filter filter)
    {
        _contents.Labels.RemoveAll(l => l != label && l.Filter == filter);
        label.Filter = filter;
        _isChanged = true;
    }

    public void Switch(Label label, bool isOn)
    {
        label.IsOn = isOn;
        if (isOn) label.Last = DateTime.UtcNow;
        _isChanged = true;
    }

    public void Remove(Label label)
    {
        _contents.Labels.Remove(label);
        _isChanged = true;
    }

    public void Save()
    {
        if (!_isChanged) return;
        _isChanged = false;
        var labels = _contents.Labels.Select(l => new Label { Filter = l.Filter, IsOn = l.IsOn, Last = l.Last }).ToList();
        Write(all => all.Labels = labels);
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
            JsonFile.Change(FilePath, change);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"VL.PowerUps, Summon: {e.Message}");
        }
    }, TaskScheduler.Default);
}
