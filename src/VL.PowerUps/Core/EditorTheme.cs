using SkiaSharp;
using VL.Core.Viewer;

namespace VL.PowerUps.Core;

/// <summary>Colors of the editor's current theme, so power-ups look native in the dark, light and custom themes.</summary>
public static class EditorTheme
{
    /// <summary>The fill color of a selector in vvvv's stylesheets, for example ".node".</summary>
    public static SKColor Fill(string selector) => Styles.Instance.Catalog(selector)?.Fill?.Color ?? SKColors.Gray;

    /// <summary>The stroke color of a selector in vvvv's stylesheets, for example ".error".</summary>
    public static SKColor Stroke(string selector) => Styles.Instance.Catalog(selector)?.Stroke?.Color ?? SKColors.Gray;

    public static SKColor Background => Fill(".patch");
    public static SKColor Text => Fill(".font");

    /// <summary>What lies around a map or a sheet: a shade darker in the light theme, a shade lighter in the dark one.</summary>
    public static SKColor Surround
    {
        get
        {
            var (back, text) = (Background, Text);
            return new(Mix(back.Red, text.Red), Mix(back.Green, text.Green), Mix(back.Blue, text.Blue));

            static byte Mix(byte a, byte b) => (byte)(a + (b - a) * 0.1f);
        }
    }

    /// <summary>Pads and the pins of a patch.</summary>
    public static SKColor Pad => Fill(".datahub");

    // What vvvv outlines nodes with
    public static SKColor Warning => Stroke(".warning").WithAlpha(255);
    public static SKColor Error => Stroke(".error");
    public static SKColor RuntimeError => Stroke(".runtimeerror");

    // vvvv has no colors for these. They are readable in the light and the dark theme.
    public static SKColor Input => new(0x2E, 0x96, 0xE6);
    public static SKColor Edited => new(0x9B, 0x5D, 0xE5);
    public static SKColor Match => new(0xE8, 0xA3, 0x17);
    public static SKColor Output => new(0x2F, 0xAE, 0x66);
}
