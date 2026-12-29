using System.Diagnostics;
using VL.Lang.PublicAPI;
using VL.Model;

namespace VL.PowerUps.Core;

/// <summary>
/// Everything one can choose, with a page for each power-up: whether it is on, its options and its shortcuts. Nothing changes before OK.
/// The pages come from <see cref="PowerUpInfo"/>, <see cref="Options"/> and <see cref="KeyShortcut"/>, so a new option only has to be added there.
/// </summary>
sealed class SettingsDialog : Form
{
    static SettingsDialog? s_open;

    readonly List<KeyBox> _boxes = new();
    readonly Dictionary<PowerUpInfo, CheckBox> _switches = new();
    readonly List<(PowerUpInfo PowerUp, CheckBox Box)> _invitations = new();
    readonly List<System.Action> _apply = new();
    readonly ListBox _list = new() { Dock = DockStyle.Left, Width = 140, IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed };
    readonly Panel _space = new() { Dock = DockStyle.Fill };
    readonly List<(PowerUpInfo? PowerUp, Panel Page)> _pages = new();
    readonly List<int> _listed = new(); // of the pages. One to be tried out only comes with its switch
    readonly ToolTip _tips = new();
    readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.Firebrick };

    /// <param name="powerUp">Whose page to show first. Null for the general one.</param>
    public static void Open(IWin32Window? owner, PowerUpInfo? powerUp = null)
    {
        if (s_open != null)
        {
            s_open.Activate();
            return;
        }
        using var dialog = s_open = new SettingsDialog(powerUp);
        try
        {
            if (dialog.ShowDialog(owner) == DialogResult.OK) dialog.Apply();
        }
        finally
        {
            s_open = null;
        }
    }

    SettingsDialog(PowerUpInfo? first)
    {
        // Otherwise they would be missing until something uses them
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Options).TypeHandle);

        SuspendLayout();
        Text = "Power-up settings";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = SystemFonts.MessageBoxFont!;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = MaximizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(600, 440);
        MinimumSize = new Size(380, 260);

        AddPage(null);
        foreach (var powerUp in PowerUpInfo.All) AddPage(powerUp);
        foreach (var (powerUp, box) in _invitations)
        {
            var isOn = _switches[powerUp];
            box.CheckedChanged += (_, _) => isOn.Checked = box.Checked;
            isOn.CheckedChanged += (_, _) => box.Checked = isOn.Checked;
        }

        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK };
        var bottom = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8, 5, 8, 5) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.AddRange([_status, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;

        _list.BackColor = SystemColors.ControlLight;
        _list.ItemHeight = 26;
        List();
        _list.DrawItem += DrawItem;
        _list.SelectedIndexChanged += (_, _) => { if (_list.SelectedIndex >= 0) ShowPage(_listed[_list.SelectedIndex]); };
        Controls.AddRange([_space, _list, bottom]); // the last one takes its place first
        _list.SelectedIndex = Math.Max(0, _listed.FindIndex(i => _pages[i].PowerUp == first));
        ActiveControl = _list;
        Check();
        ResumeLayout(true);
    }

    /// <summary>One that was listed stays until the window closes, so that nothing jumps when it is switched off.</summary>
    void List()
    {
        for (var i = 0; i < _pages.Count; i++)
        {
            if (_listed.Contains(i) || _pages[i].PowerUp is { Invitation: not null } powerUp && !_switches[powerUp].Checked) continue;
            var at = _listed.Count(l => l < i);
            _listed.Insert(at, i);
            _list.Items.Insert(at, _pages[i].PowerUp?.Name ?? "General");
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _list.ItemHeight = LogicalToDeviceUnits(26);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _list.ItemHeight = LogicalToDeviceUnits(26); // that isn't scaled with the rest
    }

    void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        e.DrawBackground();
        var isOff = _pages[_listed[e.Index]].PowerUp is { } powerUp && !_switches[powerUp].Checked;
        var area = e.Bounds;
        area.X += LogicalToDeviceUnits(10);
        area.Width -= LogicalToDeviceUnits(12);
        var color = (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : isOff ? SystemColors.GrayText : SystemColors.WindowText;
        TextRenderer.DrawText(e.Graphics, _list.Items[e.Index] + (isOff ? " (off)" : ""), _list.Font, area, color, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    void ShowPage(int index)
    {
        for (var i = 0; i < _pages.Count; i++) _pages[i].Page.Visible = i == index;
    }

    void AddPage(PowerUpInfo? powerUp)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Visible = false, Padding = new Padding(14, 10, 14, 10) };
        var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(14, 10) };
        page.Controls.Add(table);
        _space.Controls.Add(page);
        _pages.Add((powerUp, page));

        AddWide(new Label { Text = powerUp?.Name ?? "General", AutoSize = true, Font = new Font(Font.FontFamily, Font.Size * 1.3f, FontStyle.Bold), Margin = new Padding(3, 0, 3, 2) });
        var choosable = new List<Control>(); // only while it is on
        if (powerUp != null)
        {
            AddWide(new Label { Text = powerUp.Description, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 8) });
            var isOn = _switches[powerUp] = new CheckBox { Text = "Switched on", Checked = powerUp.IsOn, AutoSize = true };
            isOn.CheckedChanged += (_, _) =>
            {
                foreach (var control in choosable) control.Enabled = isOn.Checked;
                List();
                _list.Invalidate();
                Check();
            };
            AddWide(isOn);
            _apply.Add(() => powerUp.Switch(isOn.Checked));
            foreach (var option in Option.All.Where(o => o.PowerUp == powerUp.Name)) AddOption(option);
        }
        else AddWide(new Label { Text = "Choose a power-up on the left to change it, or to switch it off.", AutoSize = true, ForeColor = SystemColors.GrayText });

        if (powerUp == PowerUpInfo.Summon)
        {
            var dictionary = new Button { Text = "Dictionary: add patches\u2026", AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
            dictionary.Click += (_, _) => Summon.DictionaryDialog.Open(this);
            AddWide(dictionary);
            choosable.Add(dictionary);
        }

        var shortcuts = KeyShortcut.All.Where(s => s.PowerUp == powerUp).ToList();
        if (shortcuts.Count > 0) AddWide(new Label { Text = "Click a field and press the new keys. Backspace removes them.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 14, 3, 0) });
        foreach (var group in shortcuts.GroupBy(s => s.Group))
        {
            AddWide(new Label { Text = group.Key, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 8, 3, 3) });
            foreach (var shortcut in group)
            {
                var box = new KeyBox(shortcut);
                box.TextChanged += (_, _) => Check();
                _boxes.Add(box);
                AddRow(shortcut.Label, box);
            }
        }

        if (powerUp == null)
        {
            var reset = new Button { Text = "All shortcuts back to the defaults", AutoSize = true, Margin = new Padding(3, 18, 3, 3) };
            reset.Click += (_, _) => _boxes.ForEach(b => b.Keys = b.Shortcut.Default);
            var folder = new Button { Text = "Open the folder with the settings", AutoSize = true };
            folder.Click += (_, _) => Process.Start(new ProcessStartInfo(VLSession.UserDocumentFolder) { UseShellExecute = true });
            AddWide(reset);
            AddWide(folder);

            AddWide(new Label { Text = "To try out", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 18, 3, 3) });
            foreach (var candidate in PowerUpInfo.All.Where(p => p.Invitation != null))
            {
                // The same switch as on its page, which is made later
                var box = new CheckBox { Text = $"{candidate.Name}: {candidate.Invitation}", Checked = candidate.IsOn, AutoSize = true };
                AddWide(box);
                _invitations.Add((candidate, box));
            }
        }
        foreach (var control in choosable) control.Enabled = powerUp?.IsOn ?? true;

        void AddWide(Control control)
        {
            table.Controls.Add(control);
            table.SetColumnSpan(control, 2);
        }

        void AddRow(string label, Control control)
        {
            var name = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 3, 18, 3) };
            table.Controls.Add(name);
            table.Controls.Add(control);
            choosable.Add(name);
            choosable.Add(control);
        }

        void AddOption(Option option)
        {
            if (option.Choices.Count == 0)
            {
                var box = new CheckBox { Text = option.Label, Checked = option.IsOn, AutoSize = true };
                AddWide(box);
                choosable.Add(box);
                _apply.Add(() => option.Set(box.Checked));
                return;
            }
            var list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
            foreach (var choice in option.Choices) list.Items.Add(choice.Text);
            list.SelectedIndex = option.Choices.ToList().FindIndex(c => c.Value == option.Value);
            AddRow(option.Label, list);
            _apply.Add(() => option.Set(option.Choices[list.SelectedIndex].Value));
        }
    }

    void Apply()
    {
        foreach (var apply in _apply) apply();
        KeyShortcut.Store(_boxes.Select(b => (b.Shortcut, b.Keys)));
    }

    /// <summary>Marks what is used twice, by another power-up of the same kind or by vvvv. Those that are off don't use any.</summary>
    void Check()
    {
        var problems = 0;
        foreach (var box in _boxes)
        {
            var other = _boxes.Find(b => b != box && b.Keys == box.Keys && b.Shortcut.Group == box.Shortcut.Group && IsUsed(b));
            var problem = box.Keys == Keys.None || !IsUsed(box) ? null
                : other != null ? $"also used for \"{other.Shortcut.Label}\""
                : box.Keys != box.Shortcut.Keys && IDevSession.Current?.Commands?.TryGetCommand((VL.Lib.IO.Keys)box.Keys, out _) == true ? "vvvv uses these keys already"
                : null;
            box.ForeColor = problem != null ? Color.Firebrick : SystemColors.WindowText;
            _tips.SetToolTip(box, problem);
            if (problem != null && problems++ == 0) _status.Text = $"\"{box.Shortcut.Label}\", {KeyShortcut.TextOf(box.Keys)}: {problem}.";
        }
        if (problems == 0) _status.Text = "";

        bool IsUsed(KeyBox box) => box.Shortcut.PowerUp is not { } powerUp || _switches[powerUp].Checked;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Shows the keys that were pressed in it.</summary>
    sealed class KeyBox : TextBox
    {
        Keys _keys;

        public KeyShortcut Shortcut { get; }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Keys Keys
        {
            get => _keys;
            set
            {
                _keys = value;
                Text = KeyShortcut.TextOf(value);
            }
        }

        public KeyBox(KeyShortcut shortcut)
        {
            Shortcut = shortcut;
            ReadOnly = true;
            BackColor = SystemColors.Window;
            Width = 130;
            TextAlign = HorizontalAlignment.Center;
            Keys = shortcut.Keys;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.ControlKey or Keys.ShiftKey or Keys.Menu when Shortcut.IsModifier: Keys = keyData & Keys.Modifiers; return true;
                case Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin: return true; // the actual key comes next
                case Keys.Tab when (keyData & (Keys.Control | Keys.Alt)) == 0 && keyData != Shortcut.Default: return base.ProcessCmdKey(ref msg, keyData);
                case Keys.Escape or Keys.Return: return base.ProcessCmdKey(ref msg, keyData); // for the dialog
                case Keys.Back when keyData == Keys.Back: Keys = Keys.None; return true;
                default: if (!Shortcut.IsModifier) Keys = keyData; return true;
            }
        }
    }
}
