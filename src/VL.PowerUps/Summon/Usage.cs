using System.Diagnostics;
using VL.Model;
using VL.PowerUps.Combo;
using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

/// <summary>Which nodes the user took with this tool, how often and when. Only their names, in a file next to vvvv's settings. Nothing else is recorded.</summary>
sealed class Usage
{
    public sealed class Record
    {
        public int Count { get; set; }
        public DateTime Last { get; set; }
    }

    static string FilePath => Path.Combine(VLSession.UserDocumentFolder, "VL.PowerUps.summon.json");

    readonly Dictionary<string, Record> _all;

    public Usage()
    {
        try
        {
            _all = JsonFile.Read<Dictionary<string, Record>>(FilePath) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _all = new();
        }
    }

    static string KeyOf(NodeName node) => $"{node.Category}|{node.Name}";

    public int Count(NodeName node) => _all.Count == 0 ? 0 : _all.GetValueOrDefault(KeyOf(node))?.Count ?? 0;

    /// <summary>The latest first.</summary>
    public IEnumerable<NodeName> Recent => _all.OrderByDescending(r => r.Value.Last).Select(r => r.Key.Split('|', 2)).Where(k => k.Length == 2).Select(k => new NodeName(k[1], k[0]));

    public void Add(NodeName node)
    {
        var (key, now) = (KeyOf(node), DateTime.UtcNow);
        Count(_all);
        Task.Run(() =>
        {
            try
            {
                JsonFile.Change<Dictionary<string, Record>>(FilePath, Count);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"VL.PowerUps, Summon: {e.Message}");
            }
        });

        void Count(Dictionary<string, Record> all)
        {
            if (!all.TryGetValue(key, out var record)) all[key] = record = new();
            record.Count++;
            record.Last = now;
        }
    }
}
