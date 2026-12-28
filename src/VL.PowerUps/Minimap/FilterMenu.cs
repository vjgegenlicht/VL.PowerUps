using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.Minimap;

/// <summary>The menu to choose a filter from. It lists only what the patch has, with the number of places.</summary>
static class FilterMenu
{
    public static ContextMenuStrip Create(Dictionary<Filter, int> counts, IEnumerable<Element> selection, Filter? current, Action<Filter> choose)
    {
        var menu = new ContextMenuStrip();

        // The fastest way: "more of these"
        var selected = selection.SelectMany(e => Filter.For(e is Pin { ParentNode: { } node } ? node : e))
            .Where(f => f.Kind is FilterKind.Node or FilterKind.Library or FilterKind.Type && counts.ContainsKey(f)).Distinct()
            .OrderBy(f => f.Kind switch { FilterKind.Node => 0, FilterKind.Library => 1, _ => 2 }).Take(6).ToList();
        if (selected.Count > 0)
        {
            menu.Items.Add(new ToolStripMenuItem("Like the selection") { Enabled = false });
            foreach (var filter in selected)
                menu.Items.Add(Item(filter, filter.Kind switch { FilterKind.Node => "Node: ", FilterKind.Library => "Library: ", _ => "Type: " } + filter));
            menu.Items.Add(new ToolStripSeparator());
        }

        foreach (var kind in Enum.GetValues<FilterKind>().Where(k => k < FilterKind.Type))
            if (counts.ContainsKey(new Filter(kind))) menu.Items.Add(Item(new Filter(kind)));
        if (menu.Items.Count > 0 && menu.Items[^1] is not ToolStripSeparator) menu.Items.Add(new ToolStripSeparator());
        AddGroup("Type", FilterKind.Type);
        AddGroup("Library", FilterKind.Library);
        AddGroup("Node", FilterKind.Node);
        if (menu.Items.Count == 0) menu.Items.Add(new ToolStripMenuItem("Nothing to filter here") { Enabled = false });
        else if (menu.Items[^1] is ToolStripSeparator last) menu.Items.Remove(last);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings\u2026", null, (_, _) => SettingsDialog.Open(menu.SourceControl?.FindForm(), PowerUpInfo.Minimap));
        menu.Closed += (_, _) => menu.BeginInvoke(menu.Dispose); // after the click was handled
        return menu;

        void AddGroup(string name, FilterKind kind)
        {
            var filters = counts.Keys.Where(f => f.Kind == kind).OrderBy(f => f.Key, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (filters.Length == 0) return;
            var group = new ToolStripMenuItem(name) { Checked = current?.Kind == kind };
            group.DropDownItems.AddRange(filters.Select(f => (ToolStripItem)Item(f)).ToArray());
            menu.Items.Add(group);
        }

        ToolStripMenuItem Item(Filter filter, string? text = null) => new((text ?? filter.ToString()).Replace("&", "&&"), null, (_, _) => choose(filter))
        {
            ShortcutKeyDisplayString = counts[filter].ToString(),
            Checked = filter == current,
        };
    }
}
