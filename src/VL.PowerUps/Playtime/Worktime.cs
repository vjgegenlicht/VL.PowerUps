using System.Globalization;
using System.Text.RegularExpressions;
using VL.Model;

namespace VL.PowerUps.Playtime;

/// <summary>One go of vvvv's auto-backup: the documents that were changed since the one before.</summary>
sealed record Round(DateTime Time, string[] Names);

/// <summary>A piece of work without a change of documents. The names are only those that count.</summary>
sealed record Stretch(DateTime From, DateTime To, string[] Names)
{
    /// <summary>Several documents share the time equally, so all together they are never more than the time that passed.</summary>
    public double HoursOf(string? name) => name == null ? (To - From).TotalHours : Names.Contains(name) ? (To - From).TotalHours / Names.Length : 0;
}

/// <summary>Work without a longer break, within one day.</summary>
sealed record Session(List<Stretch> Stretches)
{
    public DateTime From => Stretches[0].From;
    public DateTime To => Stretches[^1].To;
    public double HoursOf(string? name) => Stretches.Sum(s => s.HoursOf(name));
}

/// <summary>
/// Turns the backups of vvvv into sessions. vvvv looks every five minutes which documents changed and saves those together. So each
/// round says: within the last minutes someone worked on these. The number in the file names only counts within a round.
/// </summary>
static partial class Worktime
{
    /// <summary>vvvv's default. This much counts before the first backup of a session: the work it contains was done before it.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>The backups of the stable and of the preview versions: they are next to each other.</summary>
    public static IEnumerable<string> Folders
    {
        get
        {
            var own = VLSession.AutoBackupFolder;
            var all = Path.GetDirectoryName(Path.GetDirectoryName(own))!;
            return new[] { own, Path.Combine(all, "gamma", "Autobackup"), Path.Combine(all, "gamma-preview", "Autobackup") }.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
        }
    }

    /// <summary>All rounds, the earliest first. Only reads names.</summary>
    public static List<Round> Read(IEnumerable<string> folders)
    {
        var rounds = new SortedDictionary<DateTime, HashSet<string>>();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // each one only once in memory
        foreach (var day in folders.SelectMany(Directory.EnumerateDirectories))
        {
            if (!DateTime.TryParseExact(Path.GetFileName(day), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            foreach (var file in Directory.EnumerateFiles(day, "*.vl"))
            {
                if (FileName().Match(Path.GetFileName(file)) is not { Success: true } match
                    || !TimeSpan.TryParseExact(match.Groups[1].Value, @"hh\-mm\-ss", CultureInfo.InvariantCulture, out var time)) continue;
                var name = match.Groups[2].Value;
                if (!names.TryGetValue(name, out var known)) names[name] = known = name;
                if (!rounds.TryGetValue(date + time, out var round)) rounds[date + time] = round = new();
                round.Add(known);
            }
        }
        return rounds.Select(r => new Round(r.Key, r.Value.ToArray())).ToList();
    }

    /// <param name="pause">A longer time without a backup is a break.</param>
    public static List<Session> Sessions(IReadOnlyList<Round> rounds, Func<string, bool> counts, TimeSpan pause)
    {
        var sessions = new List<Session>();
        DateTime last = default, other = default; // the latest rounds with work and with only something else
        foreach (var round in rounds)
        {
            var names = Array.FindAll(round.Names, n => counts(n));
            if (names.Length == 0)
            {
                other = round.Time;
                continue;
            }
            var from = round.Time - last <= pause ? last : Later(last, round.Time - Interval);
            // In between it was something that doesn't count: only what came after that does
            if (other > from) from = Later(other, round.Time - Interval);
            var isNew = sessions.Count == 0 || from != last || from.TimeOfDay == TimeSpan.Zero;
            for (var midnight = from.Date.AddDays(1); from < round.Time; midnight = midnight.AddDays(1))
            {
                var to = midnight < round.Time ? midnight : round.Time;
                if (isNew) sessions.Add(new Session(new()));
                sessions[^1].Stretches.Add(new Stretch(from, to, names));
                from = to;
                isNew = true; // each day has its own
            }
            last = round.Time;
        }
        return sessions;

        static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
    }

    [GeneratedRegex(@"^(\d\d-\d\d-\d\d)_\d+_(.+)\.vl$", RegexOptions.IgnoreCase)] private static partial Regex FileName();
}
