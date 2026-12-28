using System.Reflection;
using VL.Model;
using WeifenLuo.WinFormsUI.Docking;

namespace VL.PowerUps.Core;

/// <summary>
/// The tabs with patches. vvvv's class for them is internal, but it derives from a public one of the docking library, which can
/// activate, move and close them. Only which patch a tab shows needs reflection, here and nowhere else.
/// </summary>
public static class EditorTabs
{
    static readonly Type? s_type = typeof(VL.HDE.Forms.HDEForm).Assembly.GetType("VL.HDE.PatchEditor.CanvasWindow");
    static readonly PropertyInfo? s_canvas = s_type?.GetProperty("Canvas", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>False if this vvvv version has them somewhere else.</summary>
    public static bool IsSupported => s_canvas != null;

    /// <summary>All tabs, in the order one sees them: pane by pane, from left to right.</summary>
    public static List<DockContent> In(DockPanel panel) =>
        panel.Panes.SelectMany(p => p.Contents).OfType<DockContent>().Where(c => s_type!.IsInstanceOfType(c) && !c.IsDisposed && !c.Disposing).ToList();

    /// <summary>The patch a tab shows. Null while it loads.</summary>
    public static Canvas? CanvasOf(DockContent tab) => s_canvas!.GetValue(tab) as Canvas;

    /// <summary>
    /// Whether vvvv would close the document together with this tab, and stop what it runs: it is the last one, and nothing else needs the document.
    /// </summary>
    public static bool ClosesDocument(DockContent tab) =>
        CanvasOf(tab)?.Document.FilePath is { } path && !(tab.DockPanel is { } panel && In(panel).Any(t => t != tab && CanvasOf(t)?.Document.FilePath == path)) && !IsReferenced(path);

    /// <summary>Whether another open document depends on this one.</summary>
    public static bool IsReferenced(string path) => VLSession.Instance?.CurrentSolution?.Documents
        .Any(d => d.FilePath != path && d.ReachableDocuments.Any(r => r.FilePath == path)) == true;

    /// <summary>Whether it is in front of its pane, so that one can see it.</summary>
    public static bool IsInFront(DockContent tab) => tab.Pane?.ActiveContent == tab;

    /// <summary>Puts the tabs of a pane into this order. Other windows in the pane come after them.</summary>
    public static void Arrange(DockPane pane, IReadOnlyList<DockContent> order)
    {
        if (pane.Contents.OfType<DockContent>().Take(order.Count).SequenceEqual(order)) return;
        var front = pane.ActiveContent;
        for (var i = order.Count - 1; i >= 0; i--) pane.SetContentIndex(order[i], 0);
        pane.ActiveContent = front;
    }
}
