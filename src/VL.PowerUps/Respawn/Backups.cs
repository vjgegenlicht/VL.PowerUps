using System.Globalization;
using System.Text.RegularExpressions;
using VL.Model;

namespace VL.PowerUps.Respawn;

/// <summary>A former state of a document, in a file of its own.</summary>
/// <param name="IsKept">Respawn put it aside before it replaced the document. Otherwise vvvv made it.</param>
/// <param name="From">Another vvvv made it, a preview for example. This is the name of its folder. Null for the one that runs.</param>
sealed record Backup(string Path, DateTime Time, bool IsKept, string? From = null);

/// <summary>
/// Finds backups. vvvv saves each edited document every few minutes as Autobackup\2026-12-27\13-41-21_000_Name.vl. That says nothing about
/// the folder it came from, but each document has an id, and that is in there.
/// </summary>
static partial class Backups
{
    /// <summary>In the folder of the document or the project: what was replaced, one folder for each time.</summary>
    public const string FolderName = "Backups";
    public const string StampFormat = "yyyy-MM-dd HH-mm-ss";
    /// <summary>Follows the name of a file when there also were unsaved changes.</summary>
    public const string LastSaved = " (last saved)";

    static readonly Dictionary<string, string?> s_ids = new(StringComparer.OrdinalIgnoreCase); // backups never change

    public static string AutoFolder => VLSession.AutoBackupFolder;
    /// <summary>That of this vvvv first. Releases and previews have different ones.</summary>
    public static IEnumerable<string> AutoFolders => Playtime.Worktime.Folders;

    /// <summary>All that vvvv made, by the name of the document, the latest first. Only looks at names, so thousands are no problem.</summary>
    public static ILookup<string, Backup> FindAuto()
    {
        var found = new List<(string Name, Backup Backup)>();
        foreach (var folder in AutoFolders)
        {
            var from = string.Equals(folder, AutoFolder, StringComparison.OrdinalIgnoreCase) ? null : Path.GetFileName(Path.GetDirectoryName(folder));
            foreach (var day in Directory.EnumerateDirectories(folder))
            {
                var date = Path.GetFileName(day);
                foreach (var file in Directory.EnumerateFiles(day, "*.vl"))
                    if (AutoName().Match(Path.GetFileName(file)) is { Success: true } match
                        && DateTime.TryParseExact($"{date} {match.Groups[1].Value}", StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                        found.Add((match.Groups[2].Value, new Backup(file, time, false, from)));
            }
        }
        return found.OrderByDescending(f => f.Backup.Time).ToLookup(f => f.Name, f => f.Backup, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>What Respawn put aside when it replaced this file, alone or as part of a project further up.</summary>
    public static IEnumerable<Backup> FindKept(string file)
    {
        var folder = Path.GetDirectoryName(file);
        for (var level = 0; level < 6 && folder != null; level++, folder = Path.GetDirectoryName(folder))
        {
            var kept = Path.Combine(folder, FolderName);
            if (!Directory.Exists(kept)) continue;
            foreach (var time in Directory.EnumerateDirectories(kept))
            {
                if (!Stamp().IsMatch(Path.GetFileName(time))) continue; // something of the user
                var copy = Path.Combine(time, Path.GetRelativePath(folder, file));
                foreach (var path in new[] { copy, Path.ChangeExtension(copy, null) + LastSaved + Path.GetExtension(copy) })
                    if (File.Exists(path)) yield return new Backup(path, File.GetLastWriteTime(path), true);
            }
        }
    }

    /// <summary>The id of the document in a file, or null if that isn't one.</summary>
    public static string? IdOf(string path, bool isBackup)
    {
        lock (s_ids)
            if (isBackup && s_ids.TryGetValue(path, out var known)) return known;
        string? id = null;
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var start = new char[2048];
            if (DocumentId().Match(new string(start, 0, reader.ReadBlock(start))) is { Success: true } match) id = match.Groups[1].Value;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (isBackup) lock (s_ids) s_ids[path] = id;
        return id;
    }

    /// <summary>The documents of a project: all in the folder and below, without what was built, downloaded or put aside.</summary>
    public static IEnumerable<string> DocumentsIn(string folder)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        foreach (var file in Directory.EnumerateFiles(folder, "*.vl", options)) yield return file;
        foreach (var child in Directory.EnumerateDirectories(folder, "*", options))
            if (Path.GetFileName(child) is not (FolderName or "bin" or "obj" or "lib" or "node_modules" or ['.', ..]))
                foreach (var file in DocumentsIn(child)) yield return file;
    }

    [GeneratedRegex(@"^(\d\d-\d\d-\d\d)_\d+_(.+)$")] private static partial Regex AutoName();
    [GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d-\d\d-\d\d")] private static partial Regex Stamp();
    [GeneratedRegex(@"<Document\s[^>]*?\bId=""([^""]+)""")] private static partial Regex DocumentId();
}
