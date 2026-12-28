using System.Diagnostics;
using VL.Model;

namespace VL.PowerUps.Core;

/// <summary>Small choices of the user, stored in one file next to vvvv's own settings.</summary>
public static class Settings
{
    static readonly Lazy<Dictionary<string, string>> s_values = new(Load);
    static string FilePath => Path.Combine(VLSession.UserDocumentFolder, "VL.PowerUps.settings.json");

    public static string? Get(string name) => s_values.Value.GetValueOrDefault(name);

    public static void Set(string name, string value)
    {
        if (Get(name) == value) return;
        s_values.Value[name] = value;
        try
        {
            // Only this one. Another vvvv may have stored something else meanwhile.
            JsonFile.Change<Dictionary<string, string>>(FilePath, all => all[name] = value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"VL.PowerUps: \"{name}\" is only valid until vvvv closes. {e.Message}");
        }
    }

    static Dictionary<string, string> Load()
    {
        try
        {
            return JsonFile.Read<Dictionary<string, string>>(FilePath) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(); // the defaults
        }
    }
}
