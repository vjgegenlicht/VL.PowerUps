using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

static class MinimapShortcuts
{
    const string Linking = "Minimap, while drawing a link", Stepping = "Minimap, with a filter or the heatmap";

    public static readonly KeyShortcut
        NextPin = KeyShortcut.Define("Minimap.NextPin", Linking, "Next matching pin", Keys.Right),
        PreviousPin = KeyShortcut.Define("Minimap.PreviousPin", Linking, "Previous matching pin", Keys.Left),
        Connect = KeyShortcut.Define("Minimap.Connect", Linking, "Connect", Keys.Down),
        // Whoever holds them wants to go elsewhere than to what is next to the mouse
        Aim = KeyShortcut.Define("Minimap.Aim", Linking, "Snap in the direction of the mouse (hold)", Keys.Control | Keys.Shift),
        // The arrow keys alone move the selected nodes in vvvv, Alt with left and right goes through the history
        Up = KeyShortcut.Define("Minimap.StepUp", Stepping, "Previous, or hotter", Keys.Alt | Keys.Up),
        Down = KeyShortcut.Define("Minimap.StepDown", Stepping, "Next, or cooler", Keys.Alt | Keys.Down),
        First = KeyShortcut.Define("Minimap.StepFirst", Stepping, "First, or hottest", Keys.Alt | Keys.Home),
        Last = KeyShortcut.Define("Minimap.StepLast", Stepping, "Last, or coldest", Keys.Alt | Keys.End);

    public static readonly KeyShortcut NextMode = KeyShortcut.Define("Minimap.NextMode", "Minimap", "Next mode", Keys.Alt | Keys.Q);

    // Alt with a digit sets the font size of IO boxes in vvvv
    /// <summary>One for each filter bank.</summary>
    public static readonly KeyShortcut[] Banks = Enumerable.Range(0, FilterBanks.Count)
        .Select(i => KeyShortcut.Define($"Minimap.Bank{i + 1}", "Minimap", $"Filter bank {i + 1}", Keys.Alt | Keys.Shift | (Keys.D1 + i))).ToArray();

    /// <summary>The key of a message, with its modifiers. Null if it is about something else.</summary>
    public static Keys? KeyOf(in Message m, out bool isDown)
    {
        const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        isDown = m.Msg is WM_KEYDOWN or WM_SYSKEYDOWN;
        if (!isDown && m.Msg is not (WM_KEYUP or WM_SYSKEYUP)) return null;
        var keys = (Keys)(int)m.WParam | Control.ModifierKeys;
        if ((m.LParam & (1 << 29)) != 0) keys |= Keys.Alt;
        return keys;
    }
}
