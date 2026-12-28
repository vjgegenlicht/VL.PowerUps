using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using VL.PowerUps.Core;
using WeifenLuo.WinFormsUI.Docking;

namespace VL.PowerUps.TabDeck;

/// <summary>
/// Remembers when each tab was in front for the last time. It has to do that with the window closed too, so it looks only once a second.
/// The clock stands still while nobody touches mouse or keyboard: after a lunch break the tabs are as fresh as before.
/// </summary>
public sealed class TabUsage
{
    public sealed class Record
    {
        internal TimeSpan LastSeen { get; set; }
        /// <summary>The user wants it to stay when others get closed.</summary>
        public bool IsKept { get; set; }
    }

    static readonly TimeSpan s_interval = TimeSpan.FromSeconds(1), s_away = TimeSpan.FromMinutes(1);

    readonly ConditionalWeakTable<DockContent, Record> _records = new();
    TimeSpan _now;
    long _last;

    /// <summary>Call each frame.</summary>
    public void Tick()
    {
        var elapsed = Stopwatch.GetElapsedTime(_last);
        if (elapsed < s_interval) return;
        _last = Stopwatch.GetTimestamp();
        if (!EditorTabs.IsSupported || ActivePatch.Current?.Control.FindForm() is not DockContent { DockPanel: { } panel } || SinceInput() > s_away) return;
        _now += elapsed < 5 * s_interval ? elapsed : s_interval; // the computer slept, or vvvv was busy
        foreach (var tab in EditorTabs.In(panel))
            if (EditorTabs.IsInFront(tab)) Of(tab).LastSeen = _now;
    }

    public Record Of(DockContent tab) => _records.GetValue(tab, _ => new Record { LastSeen = _now });

    /// <summary>How long the user worked without looking at it.</summary>
    public TimeSpan IdleTimeOf(DockContent tab) => EditorTabs.IsInFront(tab) ? TimeSpan.Zero : _now - Of(tab).LastSeen;

    static TimeSpan SinceInput()
    {
        var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds((uint)Environment.TickCount - info.Time) : TimeSpan.Zero;
    }

    struct LastInput { public uint Size, Time; }

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
}
