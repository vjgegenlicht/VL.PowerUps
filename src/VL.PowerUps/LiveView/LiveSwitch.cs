namespace VL.PowerUps.LiveView;

/// <summary>Whether the live view stays on. The shortcut and the button in the Minimap both turn this one switch.</summary>
static class LiveSwitch
{
    /// <summary>False if the user switched the power-up off, or removed the node from VL.PowerUps.HDE.vl. Then there is nothing to turn on.</summary>
    public static bool IsAvailable => Exists && VL.PowerUps.Core.PowerUpInfo.LiveView.IsOn;
    public static bool Exists { get; set; }
    public static bool IsOn { get; set; }
    /// <summary>Whether the Minimap shows it right now. Only then the whole patch is listened to, not just what is visible.</summary>
    public static bool IsOnMap { get; set; }
    /// <summary>What the Minimap draws.</summary>
    public static LiveMap? Map { get; set; }
}
