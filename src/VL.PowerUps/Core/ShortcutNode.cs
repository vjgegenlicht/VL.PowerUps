using VL.Core.Import;

namespace VL.PowerUps.Core;

/// <summary>
/// The shortcut of a power-up and whether it is switched on, for the Command node in VL.PowerUps.HDE.vl. The default comes from the patch,
/// what the user chose in the settings window goes first.
/// </summary>
[ProcessNode(Name = "Shortcut")]
public sealed class ShortcutNode
{
    KeyShortcut? _shortcut;
    PowerUpInfo? _powerUp;

    /// <param name="name">What the settings window calls it. Up to a colon it is the name of the power-up.</param>
    /// <param name="default">Used as long as the user didn't choose another one.</param>
    /// <param name="isEnabled">False if the user switched the power-up off. Then there are no keys either.</param>
    public void Update(string? name, VL.Lib.IO.Keys @default, out VL.Lib.IO.Keys keys, out bool isEnabled)
    {
        (keys, isEnabled) = (@default, true);
        if (string.IsNullOrEmpty(name)) return;
        if (_shortcut == null || _shortcut.Label != name || _shortcut.Default != (Keys)@default)
        {
            _shortcut = KeyShortcut.Define("Open." + name, "Everywhere in vvvv", name, (Keys)@default);
            _powerUp = PowerUpInfo.Of(name);
        }
        isEnabled = _powerUp?.IsOn ?? true;
        keys = isEnabled ? (VL.Lib.IO.Keys)_shortcut.Keys : default;
    }
}
