using SkiaSharp;
using VL.PowerUps.Cooldown;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;
using VL.Skia;

namespace VL.PowerUps.HighScore;

/// <summary>
/// Pops up in the corner of the patch for a few seconds when an achievement was unlocked, and never in the middle of something.
/// A little window of its own, so the patch isn't drawn again for it.
/// </summary>
sealed class Badge(Action click) : IDisposable
{
    const double ShowSeconds = 5, SlideSeconds = 0.25;
    const float Width = 236, Height = 54, Distance = 14, Pixel = 4;

    Overlay? _part;
    Control? _patch;
    Achievement? _shown;
    long _started;

    /// <summary>Call each frame.</summary>
    /// <param name="unlocked">What to show, one after the other. Null if the power-up is switched off.</param>
    public void Tick(Queue<Achievement>? unlocked)
    {
        if (_shown == null && unlocked is not { Count: > 0 }) return;
        if (unlocked == null || !Options.Badges.IsOn)
        {
            unlocked?.Clear();
            Close();
            return;
        }
        var isBusy = Control.MouseButtons != MouseButtons.None || PendingLink.Current != null;
        if (_shown == null)
        {
            if (isBusy || Form.ActiveForm == null || ActivePatch.Current?.Control is not SkiaControl patch) return;
            _shown = unlocked.Dequeue();
            _started = Environment.TickCount64;
            Open(patch);
        }
        if (_part is not { IsDisposed: false } || Seconds > ShowSeconds || PendingLink.Current != null || ActivePatch.Current?.Control != _patch)
        {
            Close();
            return;
        }
        _part.Top = TopNow();
        _part.Invalidate();
    }

    double Seconds => (Environment.TickCount64 - _started) / 1000.0;

    /// <summary>It comes from below and leaves there again.</summary>
    int TopNow()
    {
        var dpi = _patch!.DeviceDpi / 96f;
        var part = (float)Math.Clamp(Math.Min(Seconds, ShowSeconds - Seconds) / SlideSeconds, 0, 1);
        part = part * (2 - part);
        return (int)(_patch.ClientSize.Height - (Height + Distance) * dpi * part);
    }

    void Open(SkiaControl patch)
    {
        _patch = patch;
        var dpi = patch.DeviceDpi / 96f;
        if (patch.ClientSize.Width < (Width + 2 * Distance) * dpi || patch.ClientSize.Height < 3 * Height * dpi) return; // no space, so the window has to tell
        _part = new Overlay(patch) { Bounds = new Rectangle((int)(patch.ClientSize.Width - (Width + Distance) * dpi), TopNow(), (int)(Width * dpi), (int)(Height * dpi)), Cursor = Cursors.Hand };
        _part.OnRender += Render;
        _part.MouseUp += (_, e) =>
        {
            Close();
            if (e.Button == MouseButtons.Left && PowerUpInfo.HighScore.IsOpen?.Invoke() == false) click();
        };
        patch.Controls.Add(_part);
        _part.BringToFront();
    }

    void Render(CallerInfo caller)
    {
        if (_shown is not { } achievement || _part is not { } part) return;
        var canvas = caller.Canvas;
        var saved = canvas.Save();
        canvas.ResetMatrix();
        canvas.Scale(part.DeviceDpi / 96f);
        using var painter = new Painter(canvas);
        canvas.Clear(painter.Color);
        painter.Fill(new SKRect(2, 2, Width - 2, Height - 2), painter.Back);
        using var paint = new SKPaint { Color = EditorTheme.Match };
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                if ((achievement.Picture >> (63 - y * 8 - x) & 1) != 0) canvas.DrawRect(12 + x * Pixel, (Height - 8 * Pixel) / 2 + y * Pixel, Pixel, Pixel, paint);
        painter.Text(achievement.Name, 56, 24, Width - 64, 13, true);
        painter.Text(achievement.Condition, 56, 40, Width - 64, 10, alpha: 170);
        canvas.RestoreToCount(saved);
    }

    void Close()
    {
        _shown = null;
        if (_part is { } part)
        {
            part.Parent?.Controls.Remove(part);
            part.Dispose();
        }
        _part = null;
        _patch = null;
    }

    public void Dispose() => Close();
}
