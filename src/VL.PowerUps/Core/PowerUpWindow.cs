using Stride.Core.Mathematics;
using VL.Core;
using VL.HDE;
using VL.HDE.Forms;
using VL.Lang.PublicAPI;
using VL.Skia;
using VL.UI.Forms;
using WeifenLuo.WinFormsUI.Docking;

namespace VL.PowerUps.Core;

/// <summary>
/// Base for the windows of power-ups: a dockable editor window with a Skia surface.
/// Unlike the SkiaWindow node of VL.HDE, which repaints every frame, it paints only after <see cref="Repaint"/>.
/// A power-up stays open all day next to the patch, so while nothing changes it should cost nothing.
/// </summary>
public abstract partial class PowerUpWindow : HDEForm
{
    protected SkiaControl Surface { get; }

    /// <summary>The mouse is over the window, or the keyboard is in it. What one can click shows up then, the rest of the time it would only be in the way.</summary>
    protected bool IsPointed { get; private set; }

    /// <summary>A tool leaves when it is done or with Escape, unless it is docked.</summary>
    protected virtual bool IsTool => true;

    protected PowerUpWindow(WindowContext context, string title, Int2 size)
        : base(context, new PlacementHint(DockState.Float, WindowPlacement.RightOfMainWindow, size))
    {
        Text = title;
        HideOnClose = true; // so it comes back where it was
        Surface = new SkiaControl { Dock = DockStyle.Fill, RenderContextProvider = AppHost.Global.GetRenderContextProvider() };
        Surface.OnRender += RenderSafely;
        Surface.MouseEnter += (_, _) => Point(true);
        Surface.MouseMove += (_, e) =>
        {
            Point(true);
            OnMouse(e.Location);
        };
        Surface.MouseDown += (_, _) => EndKeys();
        Surface.LostFocus += (_, _) => OnLostFocus();
        Surface.MouseLeave += (_, _) => Point(false);
        Controls.Add(Surface);
    }

    /// <summary>Runs on each frame of the editor (30 per second) while the window is visible. Only check for changes here.</summary>
    public abstract void Tick();

    /// <summary>The user chose something in the settings window, maybe for this one.</summary>
    public virtual void OnOptionsChanged() => Repaint();

    /// <summary>After an exception in here Windows Forms would never draw the window again.</summary>
    void RenderSafely(CallerInfo caller)
    {
        var saved = caller.Canvas.Save();
        try
        {
            Scrolled.Clear();
            Render(caller);
            caller.Canvas.RestoreToCount(saved);
            DrawPlace(caller.Canvas);
        }
        catch (Exception e)
        {
            caller.Canvas.RestoreToCount(saved);
            caller.Canvas.Clear(EditorTheme.Background);
            using var paint = new SkiaSharp.SKPaint { IsAntialias = true, Color = EditorTheme.Text, TextSize = 11 * DeviceDpi / 96f };
            caller.Canvas.DrawText($"{Text} can't draw this: {e.Message}", 10, 24, paint);
            System.Diagnostics.Trace.TraceError($"VL.PowerUps, {Text}: {e}");
        }
        finally
        {
            caller.Canvas.RestoreToCount(saved);
        }
    }

    /// <summary>Draws the window, in pixels.</summary>
    protected abstract void Render(CallerInfo caller);

    protected void Repaint() => Surface.Invalidate();

    void Point(bool isPointed)
    {
        _hasMouse = isPointed;
        Look();
    }
    bool _hasMouse;

    void Look()
    {
        var isPointed = _hasMouse || IsByKeys;
        if (isPointed == IsPointed) return;
        IsPointed = isPointed;
        Repaint();
    }

    /// <summary>Back to patching. A docked window stays open.</summary>
    protected void BackToPatch()
    {
        if (IsTool && DockState == DockState.Float) Hide();
        ActivePatch.Current?.Control.Focus();
    }

    /// <summary>Editor shortcuts keep working while this window has the focus.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && IsByKeys)
        {
            BackToPatch();
            return true;
        }
        if (PressAnyKey(keyData, (msg.LParam & (1 << 30)) != 0)) return true;
        if (!(IsTool && keyData == Keys.Escape) && IDevSession.Current?.Commands is { } commands
            && commands.TryGetCommand((VL.Lib.IO.Keys)keyData, out var command) && command.IsEnabled)
        {
            command.Execute();
            return true;
        }
        if (IsTool && keyData == Keys.Escape)
        {
            BackToPatch();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) DisposeKeys();
        base.Dispose(disposing);
    }
}
