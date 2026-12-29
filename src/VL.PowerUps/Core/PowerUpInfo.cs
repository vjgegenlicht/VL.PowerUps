namespace VL.PowerUps.Core;

/// <summary>
/// One of the extensions, and whether the user wants it. One that is off has no menu entry, no shortcut and no window, and does nothing.
/// </summary>
public sealed class PowerUpInfo
{
    static readonly List<PowerUpInfo> s_all = new();
    bool? _isOn;

    // In the order in which the settings window lists them
    internal static readonly PowerUpInfo
        Minimap = new("Minimap", "A map of the active patch"),
        SavePoint = new("Save Point", "The documents with unsaved changes"),
        Respawn = new("Respawn", "Brings back versions from vvvv's backups"),
        TabDeck = new("Tab Deck", "The open tabs as small pictures"),
        FastTravel = new("Fast Travel", "Gets you to any node of the running application"),
        LinkPortal = new("Link Portal", "Go into a node with a link in the hand"),
        LiveView = new("Live View", "Shows on the links what is out of the ordinary"),
        Summon = new("Summon", "Type a few letters and the node is there", "A node browser in the patch. Press Tab and type"),
        Playtime = new("Playtime", "When you worked on what, from vvvv's backups"),
        HighScore = new("High Score", "Counts how far the mouse went, and more"),
        Cooldown = new("Cooldown", "A timer for work and breaks");

    public static IReadOnlyList<PowerUpInfo> All => s_all;

    /// <summary>As in the menu. Don't change it between versions, the settings use it too.</summary>
    public string Name { get; }
    public string Description { get; }

    /// <summary>What the user reads before trying it. Such a one is off at first, and nothing shows that it exists, except for one line in the settings. Null for all others.</summary>
    internal string? Invitation { get; }

    PowerUpInfo(string name, string description, string? invitation = null)
    {
        (Name, Description, Invitation) = (name, description, invitation);
        s_all.Add(this);
    }

    string Key => Name.Replace(" ", "") + ".IsOn";
    public bool IsOn => _isOn ??= Settings.Get(Key) is { } value ? value != "off" : Invitation == null;

    public void Switch(bool isOn)
    {
        if (isOn == IsOn) return;
        _isOn = isOn;
        Settings.Set(Key, isOn ? "on" : "off");
        Option.Version++;
    }

    /// <summary>Opens or closes its window. Null for those without one, and until vvvv started it.</summary>
    internal System.Action? Toggle { get; set; }
    internal Func<bool>? IsOpen { get; set; }
    internal Func<bool>? HasFocus { get; set; }
    /// <summary>True while a key in the inventory calls <see cref="Toggle"/>: then it goes into a window that is open already.</summary>
    internal static bool IsByKeys { get; set; }

    /// <param name="entry">A menu entry. It can have a part after a colon.</param>
    public static PowerUpInfo? Of(string entry) => s_all.Find(p => p.Name == entry.Split(':')[0]);
}
