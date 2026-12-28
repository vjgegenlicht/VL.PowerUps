namespace VL.PowerUps.HighScore;

/// <param name="Picture">8 x 8 pixels, one byte per row.</param>
/// <param name="Progress">1 or more: done.</param>
sealed record Achievement(string Id, string Name, string Condition, ulong Picture, Func<Scores, double> Progress)
{
    public static readonly Achievement[] All =
    [
        new("marathon", "Marathon", "Move the mouse 42.195 km", 0x18185A3C18246642, s => s.Total(Stat.Mouse) / 42_195_000),
        new("eiffel", "Eiffel Tower", "Scroll 330 m", 0x181818183C24667E, s => s.Total(Stat.Scroll) / 330_000),
        new("everest", "Everest", "Scroll 8,849 m", 0x0018183C5A7EFFFF, s => s.Total(Stat.Scroll) / 8_849_000),
        new("flyer", "Frequent Flyer", "Pan 10 km across your patches", 0x18181899FF7E183C, s => s.Total(Stat.Pan) / 10_000_000),
        new("spaghetti", "Spaghetti", "Draw a link longer than 3 screens", 0x7E819D8579413E00, s => s.Of(Best.Link) / (3 * 1920 * 25.4 / 96)),
        new("cable", "Cable Guy", "Draw 100 m of links", 0x3C66DBA5A5DB663C, s => s.Total(Stat.LinkLength) / 100_000),
        new("kilonode", "Kilonode", "Place 1,000 nodes", 0xFF8181FF24FF81FF, s => s.Total(Stat.Nodes) / 1000),
        new("regular", "Old Flame", "Place the same node 100 times", 0x66FFFFFF7E3C1800, s => s.Placed.Values.DefaultIfEmpty().Max() / 100.0),
        new("declutter", "Declutter", "Delete at least 20 nodes in a day, and more than you placed", 0x3CFF425A5A5A427E,
            s => s.Days.Keys.Where(d => s.Of(d, Stat.Deleted) > s.Of(d, Stat.Nodes)).Select(d => s.Of(d, Stat.Deleted)).DefaultIfEmpty().Max() / 20),
        new("boomerang", "Boomerang", "Bring back 50 deleted nodes with undo", 0x07070E1C3870E0C0, s => s.Total(Stat.BroughtBack) / 50),
        new("rewind", "Rewind", "Undo 25 times in a row", 0x112377FF77231100, s => s.Of(Best.Rewind) / 25),
        new("window", "Just Looking", "Open the node browser 100 times and choose nothing", 0x3C42818181423E03, s => s.Total(Stat.Hesitations) / 100),
        new("perfect", "Perfectionist", "Move the same node 10 times", 0x183C1899991818FF, s => s.Of(Best.Moves) / 10),
        new("flawless", "Flawless", "100 edits in a row without a new error", 0x0103068CD8702000, s => s.Of(Best.Flawless) / 100),
        new("night", "Night Shift", "Patch between 3 and 5 at night", 0x3C70E0E0E0E0703C, s => s.Of(Best.Night)),
        new("dawn", "Early Bird", "Patch between 5 and 7 in the morning", 0x10925438387C00FF, s => s.Of(Best.Dawn)),
        new("streak", "On Fire", "Patch on 7 days in a row", 0x10305078FCFE7C38, s => LongestStreak(s) / 7.0),
        new("best", "High Score", "Get 1,000 points in a day", 0xFF7E7E3C1818187E, s => s.Days.Keys.Select(s.PointsOf).DefaultIfEmpty().Max() / 1000),
    ];

    static int LongestStreak(Scores scores)
    {
        var (longest, streak, last) = (0, 0, DateTime.MinValue);
        foreach (var day in scores.Days.Where(d => d.Value.GetValueOrDefault(Stat.Edits) > 0).Select(d => d.Key).Order())
        {
            if (!DateTime.TryParse(day, System.Globalization.CultureInfo.InvariantCulture, out var date)) continue;
            streak = date == last.AddDays(1) ? streak + 1 : 1;
            last = date;
            longest = Math.Max(longest, streak);
        }
        return longest;
    }
}
