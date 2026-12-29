using System.Globalization;

namespace VL.PowerUps.Core;

/// <summary>Something the user can choose in the settings window. The power-ups read it when they need it, so it is valid at once.</summary>
public sealed class Option
{
    public readonly record struct Choice(string Value, string Text);

    static readonly List<Option> s_all = new();
    readonly string _key;
    string? _value;

    public static IReadOnlyList<Option> All => s_all;
    /// <summary>Changes with each choice, also when a power-up was switched on or off.</summary>
    public static int Version { get; internal set; }

    public string PowerUp { get; }
    public string Label { get; }
    /// <summary>Empty if it can only be on or off.</summary>
    public IReadOnlyList<Choice> Choices { get; }
    readonly string _default;

    /// <param name="key">Identifies it in the file. Don't change it between versions.</param>
    Option(string powerUp, string key, string label, string @default, Choice[] choices)
    {
        (PowerUp, _key, Label, _default, Choices) = (powerUp, key, label, @default, choices);
        s_all.Add(this);
    }

    internal static Option Switch(string powerUp, string key, string label, bool isOn) => new(powerUp, key, label, isOn ? "on" : "off", []);
    internal static Option Choose(string powerUp, string key, string label, string @default, params Choice[] choices) => new(powerUp, key, label, @default, choices);

    public string Value => _value ??= Settings.Get(_key) is { } value && IsValid(value) ? value : _default;
    public bool IsOn => Value == "on";
    public double Number => double.Parse(Value, CultureInfo.InvariantCulture);

    bool IsValid(string value) => Choices.Count == 0 ? value is "on" or "off" : Choices.Any(c => c.Value == value);

    public void Set(string value)
    {
        if (value == Value || !IsValid(value)) return;
        _value = value;
        Settings.Set(_key, value);
        Version++;
    }

    public void Set(bool isOn) => Set(isOn ? "on" : "off");
}

/// <summary>All of them in one place, in the order in which the settings window shows them.</summary>
static class Options
{
    public static readonly Option
        Fog = Option.Switch("Minimap", "Minimap.Fog", "Fog of war: hide what you never looked at", false),
        Grid = Option.Switch("Minimap", "Minimap.Grid", "Dot grid: its dots are as far apart as in the patch", true),
        HeatBlobs = Option.Choose("Minimap", "Minimap.Heat", "Heatmap", "blobs", new("blobs", "Clouds of heat"), new("nodes", "Colored nodes")),
        Previews = Option.Switch("Tab Deck", "TabDeck.Previews", "Show pictures of the patches", true),
        IdleAfter = Option.Choose("Tab Deck", "TabDeck.Idle", "A tab is idle after", "30", Minutes(5, 15, 30, 60, 120)),
        View = Option.Choose("Fast Travel", "FastTravel.View", "View", "Cascade", new("Cascade", "Cascade"), new("Columns", "Columns"), new("Tree", "Tree"), new("Map", "Map")),
        PopUp = Option.Choose("Fast Travel", "FastTravel.PopUp", "It opens", "window", new("window", "where I left the window"), new("patch", "large, over the patch")),
        KeepTabs = Option.Switch("Fast Travel", "FastTravel.KeepTabs", "Keep the tabs I pass open", false),
        Replaces = Option.Switch("Summon", "Summon.Replaces", "Use it instead of vvvv's node browser: also for a double-click, and when you type with a link in the hand", false),
        StartsOver = Option.Choose("Summon", "Summon.Start", "It opens", "left", new("left", "where I left off, with the same labels on"), new("all", "with all nodes, labels are off")),
        Breaks = Option.Choose("Playtime", "Playtime.Break", "A new session starts after a break of", "30", Minutes(10, 15, 20, 30, 45, 60, 90)),
        Counting = Option.Switch("High Score", "HighScore.Counting", "Count", true),
        Badges = Option.Switch("High Score", "HighScore.Badges", "Show a badge on the patch when something is unlocked", true),
        Face = Option.Choose("Cooldown", "Cooldown.Face", "Watch face", "cube", new("cube", "Cube"), new("line", "Line"), new("dots", "Dots"), new("level", "Level"), new("digits", "Digits")),
        BreakEffect = Option.Choose("Cooldown", "Cooldown.Effect", "When the work time is up", "fun", new("subtle", "Subtle: the edge of the patch glows"), new("mild", "Mild: a note on the patch"),
            new("forced", "Forced: the patch is closed for the break"), new("forcedfun", "Forced, but fun: closed, with silly nodes and jokes"), new("fun", "Fun: silly nodes and vvvv jokes")),
        BreakStart = Option.Choose("Cooldown", "Cooldown.BreakStart", "The break starts", "hand", new("hand", "by hand"), new("auto", "by itself"));

    static Option.Choice[] Minutes(params int[] minutes) =>
        minutes.Select(m => new Option.Choice(m.ToString(CultureInfo.InvariantCulture), m == 60 ? "1 hour" : m == 120 ? "2 hours" : $"{m} minutes")).ToArray();
}
