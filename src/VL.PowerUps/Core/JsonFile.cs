using System.Text.Json;

namespace VL.PowerUps.Core;

/// <summary>Files that several vvvv may have open at the same time. None of them may lose what another one stored, or what was in a file nobody can read.</summary>
static class JsonFile
{
    static readonly JsonSerializerOptions s_options = new() { WriteIndented = true };

    /// <summary>Null if there is none. One that is damaged is put aside first, so that it can be repaired by hand.</summary>
    /// <exception cref="IOException">It exists, but can't be read right now.</exception>
    public static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            File.Copy(path, path + ".damaged", true);
            return null;
        }
    }

    /// <summary>Reads what is in the file by now, changes that and writes it back.</summary>
    /// <exception cref="IOException">Nothing was written.</exception>
    public static void Change<T>(string path, Action<T> change, bool isIndented = true) where T : class, new()
    {
        using var gate = new Mutex(false, "VL.PowerUps." + Path.GetFileName(path));
        var isMine = false;
        try
        {
            try { isMine = gate.WaitOne(TimeSpan.FromSeconds(2)); }
            catch (AbandonedMutexException) { isMine = true; }
            if (!isMine) throw new IOException("Another vvvv is writing this file.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var content = Read<T>(path) ?? new T();
            change(content);
            File.WriteAllText(path + ".new", isIndented ? JsonSerializer.Serialize(content, s_options) : JsonSerializer.Serialize(content));
            File.Move(path + ".new", path, true); // there is no moment in which it is only half written
        }
        finally
        {
            if (isMine) gate.ReleaseMutex();
        }
    }
}
