using System.Text.Json;
using VL.Model;

namespace VL.PowerUps.HighScore;

/// <summary>What is counted per day. Distances are in millimeters.</summary>
enum Stat { Mouse, Scroll, Pan, LinkLength, Links, Nodes, Deleted, Pads, Edits, Undos, BroughtBack, Hesitations }

/// <summary>The most there ever was of something.</summary>
enum Best { Link, Flawless, Moves, Rewind, Night, Dawn }

sealed record Record(double Value, string? Name, string Day);

/// <summary>
/// The sums. No times, no patch names, nothing that was typed: only how much per day, and which nodes were placed and deleted how often.
/// Two of them can be added, so several vvvv can count at once and each only adds its share to the file.
/// </summary>
sealed class Scores
{
    const int MaxNames = 400;

    public Dictionary<string, Dictionary<Stat, double>> Days { get; set; } = new();
    public Dictionary<string, int> Placed { get; set; } = new();
    public Dictionary<string, int> Deleted { get; set; } = new();
    public Dictionary<Best, Record> Bests { get; set; } = new();
    /// <summary>The achievements and the day of each.</summary>
    public Dictionary<string, string> Achieved { get; set; } = new();

    public static string DayOf(DateTime time) => time.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public void Count(string day, Stat stat, double amount = 1)
    {
        if (!Days.TryGetValue(day, out var sums)) Days[day] = sums = new();
        sums[stat] = sums.GetValueOrDefault(stat) + amount;
    }

    public void Try(Best best, double value, string? name, string day)
    {
        if (!Bests.TryGetValue(best, out var old) || value > old.Value) Bests[best] = new Record(value, name, day);
    }

    public double Of(string day, Stat stat) => Days.TryGetValue(day, out var sums) ? sums.GetValueOrDefault(stat) : 0;
    public double Total(Stat stat) => Days.Values.Sum(d => d.GetValueOrDefault(stat));
    public double Of(Best best) => Bests.TryGetValue(best, out var record) ? record.Value : 0;

    /// <summary>10 points for a node, 5 for a link, 1 for any other edit.</summary>
    public double PointsOf(string day)
    {
        var (nodes, links) = (Of(day, Stat.Nodes), Of(day, Stat.Links));
        return nodes * 10 + links * 5 + Math.Max(0, Of(day, Stat.Edits) - nodes - links);
    }

    public void Add(Scores other)
    {
        foreach (var (day, sums) in other.Days)
            foreach (var (stat, amount) in sums) Count(day, stat, amount);
        foreach (var (name, count) in other.Placed) Placed[name] = Placed.GetValueOrDefault(name) + count;
        foreach (var (name, count) in other.Deleted) Deleted[name] = Deleted.GetValueOrDefault(name) + count;
        foreach (var (best, record) in other.Bests) Try(best, record.Value, record.Name, record.Day);
        foreach (var (id, day) in other.Achieved)
            if (!Achieved.TryGetValue(id, out var before) || string.CompareOrdinal(day, before) < 0) Achieved[id] = day;
    }

    static readonly JsonSerializerOptions s_options = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static string FilePath => Path.Combine(VLSession.UserDocumentFolder, "VL.PowerUps.highscore.json");

    public static Scores Load()
    {
        if (!File.Exists(FilePath)) return new();
        try
        {
            return JsonSerializer.Deserialize<Scores>(File.ReadAllText(FilePath), s_options) ?? new();
        }
        catch (JsonException)
        {
            File.Copy(FilePath, FilePath + ".damaged", true); // never throw away what someone collected for months
            return new();
        }
    }

    /// <summary>Adds the share of this vvvv to the file and returns all of it.</summary>
    public static Scores AddToFile(Scores share)
    {
        using var gate = new Mutex(false, "VL.PowerUps.HighScore");
        var isMine = false;
        try
        {
            try { isMine = gate.WaitOne(TimeSpan.FromSeconds(3)); }
            catch (AbandonedMutexException) { isMine = true; }
            if (!isMine) throw new IOException("Another vvvv is writing the scores.");
            var all = Load();
            all.Add(share);
            foreach (var sums in all.Days.Values)
                foreach (var stat in sums.Keys.ToList()) sums[stat] = Math.Round(sums[stat], 1);
            all.Placed = Most(all.Placed);
            all.Deleted = Most(all.Deleted);
            Write(all);
            return all;
        }
        finally
        {
            if (isMine) gate.ReleaseMutex();
        }

        static Dictionary<string, int> Most(Dictionary<string, int> names) =>
            names.Count <= MaxNames ? names : names.OrderByDescending(n => n.Value).Take(MaxNames).ToDictionary(n => n.Key, n => n.Value);
    }

    static void Write(Scores scores)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var next = FilePath + ".new";
        File.WriteAllText(next, JsonSerializer.Serialize(scores, s_options));
        File.Move(next, FilePath, true); // there is no moment in which it is only half written
    }

    public static void Clear() => File.Delete(FilePath);
}
