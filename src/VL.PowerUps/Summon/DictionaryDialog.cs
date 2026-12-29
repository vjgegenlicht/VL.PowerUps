using System.Diagnostics;
using VL.PowerUps.Core;

namespace VL.PowerUps.Summon;

/// <summary>
/// Adds patches to the dictionary of the user: choose them, look at what was found, keep it. Nothing is stored before that.
/// Only nodes of public libraries are ticked at first, so nothing of a private project gets in by accident.
/// </summary>
sealed class DictionaryDialog : Form
{
    readonly CancellationTokenSource _closing = new();
    readonly Label _status = new() { AutoSize = true, Margin = new Padding(3, 0, 3, 6) };
    readonly CheckedListBox _sources = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, VirtualMode = true, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly Button _add = new() { Text = "Add to my dictionary", AutoSize = true, Enabled = false };
    readonly List<Button> _choosers = new();
    Habits _habits = Habits.Load();
    Harvest? _harvest;
    Habits.Contents _taken = new();
    List<KeyValuePair<(NodeName Node, Move Move), int>> _rows = [];

    sealed record Source(string Name, int Count, bool IsPublic)
    {
        public override string ToString() => $"{Name}  ({Count}){(IsPublic ? "" : "  \u2013 maybe private")}";
    }

    public static void Open(IWin32Window owner)
    {
        using var dialog = new DictionaryDialog();
        dialog.ShowDialog(owner);
    }

    DictionaryDialog()
    {
        SuspendLayout();
        Text = "Dictionary of Summon";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = SystemFonts.MessageBoxFont!;
        MinimizeBox = MaximizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(720, 460);
        MinimumSize = new Size(440, 300);
        AllowDrop = true;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 8, 8, 0) };
        top.Controls.Add(_status);
        top.SetFlowBreak(_status, true);
        AddChooser("Files\u2026", ChooseFiles);
        AddChooser("Folder\u2026", ChooseFolder);
        AddChooser("The patch I'm in", () =>
        {
            if (ActivePatch.Current?.Canvas.Document.FilePath is { } file && File.Exists(file)) Look([file]);
            else _status.Text = "There is no saved patch open.";
        });

        foreach (var (text, width) in new[] { ("Node", 122), ("Output", 68), ("Next node", 122), ("Input", 68), ("Patches", 52) }) _list.Columns.Add(text, width);
        _list.RetrieveVirtualItem += (_, e) =>
        {
            var ((node, move), count) = _rows[e.ItemIndex];
            e.Item = new ListViewItem([$"{node.Name} [{node.Category}]", move.Output, $"{move.Node.Name} [{move.Node.Category}]", move.Input, count.ToString()]);
        };
        _sources.ItemCheck += (_, _) => BeginInvoke(Take); // it is changed only after the event
        var split = new SplitContainer { Dock = DockStyle.Fill };
        split.Panel1.Controls.AddRange([_sources, new Label { Text = "Nodes from", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 4, 0, 3) }]);
        split.Panel2.Controls.AddRange([_list, new Label { Text = "What gets added", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 4, 0, 3) }]);
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 2, 10, 2) };
        middle.Controls.Add(split);

        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        var show = new Button { Text = "Show my file", AutoSize = true };
        show.Click += (_, _) =>
        {
            if (File.Exists(Habits.OwnFile)) Process.Start("explorer.exe", $"/select,\"{Habits.OwnFile}\"");
            else _status.Text = "You haven't added anything yet.";
        };
        _add.Click += (_, _) => Add();
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8, 4, 8, 8) };
        bottom.Controls.AddRange([close, _add, show]);
        CancelButton = close;
        Controls.AddRange([middle, top, bottom]);

        DragEnter += (_, e) => e.Effect = _choosers[0].Enabled && e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) Look(paths.Where(p => Directory.Exists(p) || p.EndsWith(".vl", StringComparison.OrdinalIgnoreCase)).ToArray());
        };
        ShowTotal("");
        ResumeLayout(true);
        split.SplitterDistance = split.Width * 2 / 5;

        void AddChooser(string text, System.Action run)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) => run();
            _choosers.Add(button);
            top.Controls.Add(button);
        }
    }

    void ShowTotal(string before) => _status.Text = $"{before}Summon knows {_habits.Count:N0} habits, {_habits.OwnCount:N0} of them are in your own file. Choose patches to add, or drop them here.";

    void ChooseFiles()
    {
        using var dialog = new OpenFileDialog { Filter = "Patches (*.vl)|*.vl", Multiselect = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) Look(dialog.FileNames);
    }

    void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "All patches in this folder and below", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) Look([dialog.SelectedPath]);
    }

    async void Look(string[] paths)
    {
        if (paths.Length == 0) return;
        Enable(false);
        _status.Text = "Reading\u2026";
        try
        {
            var cancel = _closing.Token;
            _harvest = await Task.Run(() => Harvest.From(paths, Habits.Contents.Read(Habits.OwnFile)?.Patches ?? new SortedSet<string>(), cancel), cancel);
        }
        catch (OperationCanceledException)
        {
            return; // closed meanwhile
        }
        if (IsDisposed) return;
        Enable(true);
        var counts = _harvest.Habits.Keys.SelectMany(h => new[] { h.Source, h.NextSource }.Distinct()).GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Source(g.Key, g.Count(), _habits.PublicSources.Contains(g.Key) && !_harvest.IsOwn(g.Key)))
            .OrderByDescending(s => s.IsPublic).ThenByDescending(s => s.Count);
        _sources.BeginUpdate();
        _sources.Items.Clear();
        foreach (var source in counts) _sources.Items.Add(source, source.IsPublic);
        _sources.EndUpdate();
        Take();

        void Enable(bool isOn)
        {
            foreach (var button in _choosers) button.Enabled = isOn;
            _sources.Enabled = isOn;
            _add.Enabled = false;
        }
    }

    void Take()
    {
        if (_harvest == null || IsDisposed) return;
        _taken = _harvest.Take(_sources.CheckedItems.Cast<Source>().Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        _rows = _taken.Moves.OrderByDescending(m => m.Value).ThenBy(m => m.Key.Node.Name).ToList();
        _list.VirtualListSize = _rows.Count;
        _list.Invalidate();
        _add.Enabled = _rows.Count > 0;
        _status.Text = $"{Text(_harvest.Patches.Count, "patch", "patches")} read, {Text(_rows.Count, "habit", "habits")} to add."
            + (_harvest.Skipped > 0 ? $" {_harvest.Skipped} skipped, they are copies or already in." : "")
            + (_harvest.Unreadable > 0 ? $" {_harvest.Unreadable} couldn't be read." : "");

        static string Text(int count, string one, string many) => $"{count:N0} {(count == 1 ? one : many)}";
    }

    void Add()
    {
        try
        {
            Habits.AddToOwn(_taken);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _status.Text = "It couldn't be saved. " + e.Message;
            return;
        }
        _harvest = null;
        _rows = [];
        _list.VirtualListSize = 0;
        _sources.Items.Clear();
        _add.Enabled = false;
        _habits = Habits.Load();
        ShowTotal("Added. ");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _closing.Cancel();
        base.Dispose(disposing);
    }
}
