using VL.Model;

namespace VL.PowerUps.Core;

/// <summary>
/// A keyboard shortcut the user can change. All of them are stored in one file next to vvvv's own settings, so they survive updates of the package.
/// </summary>
public sealed class KeyShortcut
{
    static readonly List<KeyShortcut> s_all = new();
    static readonly Lazy<Dictionary<string, Keys>> s_changed = new(Load);

    public static IReadOnlyList<KeyShortcut> All => s_all;
    static string FilePath => Path.Combine(VLSession.UserDocumentFolder, "VL.PowerUps.shortcuts.json");

    /// <summary>Identifies it in the file. Don't change it between versions.</summary>
    public string Id { get; }
    public string Group { get; }
    public string Label { get; }
    /// <summary>The power-up it belongs to. Null for the settings themselves.</summary>
    public PowerUpInfo? PowerUp { get; }
    /// <summary>What it is when the user didn't change it.</summary>
    public Keys Default { get; private set; }
    /// <summary>The key and its modifiers, or None.</summary>
    public Keys Keys => s_changed.Value.TryGetValue(Id, out var keys) ? keys : Default;

    KeyShortcut(string id, string group, string label, Keys @default) 
    {
        (Id, Group, Label, Default) = (id, group, label, @default);
        var (owner, name) = (id.Split('.')[0], label);
        PowerUp = owner == "Open" ? PowerUpInfo.Of(name) : PowerUpInfo.All.FirstOrDefault(p => p.Name.Replace(" ", "") == owner);
    }

    /// <summary>Defines a shortcut, or updates the default of the one with that id.</summary>
    public static KeyShortcut Define(string id, string group, string label, Keys @default)
    {
        var shortcut = s_all.Find(s => s.Id == id);
        if (shortcut == null) s_all.Add(shortcut = new KeyShortcut(id, group, label, @default));
        shortcut.Default = @default;
        return shortcut;
    }

    /// <summary>One or more of Ctrl, Shift and Alt, to be held during something else.</summary>
    public bool IsModifier => (Default & Keys.KeyCode) == Keys.None && Default != Keys.None;

    /// <summary>Whether these modifiers are held right now, and no other.</summary>
    public bool IsHeld => Keys != Keys.None && Control.ModifierKeys == Keys;

    public static KeyShortcut? Get(string id) => s_all.Find(s => s.Id == id);

    public bool Is(Keys pressed) => pressed != Keys.None && pressed == Keys;

    public override string ToString() => TextOf(Keys);

    /// <summary>A short text for a key, for example "Alt+↓".</summary>
    public static string TextOf(Keys keys)
    {
        if (keys == Keys.None) return "none";
        var text = "";
        if (keys.HasFlag(Keys.Control)) text += "Ctrl+";
        if (keys.HasFlag(Keys.Shift)) text += "Shift+";
        if (keys.HasFlag(Keys.Alt)) text += "Alt+";
        if ((keys & Keys.KeyCode) == Keys.None) return text.TrimEnd('+');
        return text + ((keys & Keys.KeyCode) switch
        {
            Keys.Left => "\u2190", Keys.Up => "\u2191", Keys.Right => "\u2192", Keys.Down => "\u2193",
            Keys.PageUp => "Page Up", Keys.PageDown => "Page Down",
            Keys.Return => "Enter",
            Keys.Back => "Backspace",
            >= Keys.D0 and <= Keys.D9 and var digit => ((char)digit).ToString(),
            Keys.Oemplus => "+", Keys.OemMinus => "-", Keys.Oemcomma => ",", Keys.OemPeriod => ".",
            var key => key.ToString(),
        });
    }

    /// <summary>Changes several at once and stores them. Those that are at their default aren't written.</summary>
    public static void Store(IEnumerable<(KeyShortcut Shortcut, Keys Keys)> shortcuts)
    {
        var changes = shortcuts.Where(s => s.Keys != s.Shortcut.Keys).ToList();
        if (changes.Count == 0) return;
        foreach (var (shortcut, keys) in changes)
        {
            if (keys == shortcut.Default) s_changed.Value.Remove(shortcut.Id);
            else s_changed.Value[shortcut.Id] = keys;
        }
        try
        {
            JsonFile.Change<Dictionary<string, string>>(FilePath, all =>
            {
                foreach (var (shortcut, keys) in changes)
                {
                    if (keys == shortcut.Default) all.Remove(shortcut.Id);
                    else all[shortcut.Id] = keys.ToString();
                }
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning($"VL.PowerUps: the shortcuts are only valid until vvvv closes. {e.Message}");
        }
    }

    static Dictionary<string, Keys> Load()
    {
        var result = new Dictionary<string, Keys>();
        try
        {
            foreach (var (id, text) in JsonFile.Read<Dictionary<string, string>>(FilePath) ?? new())
                if (Enum.TryParse<Keys>(text, out var keys)) result[id] = keys;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Unreadable: the defaults still work
        }
        return result;
    }
}
