namespace YueliExplorer;

internal sealed class TabStrip : Panel
{
    private static readonly Color Bar = Color.FromArgb(226, 234, 245);
    private static readonly Color Ink = Color.FromArgb(24, 46, 76);
    private readonly ToolTip tooltips = new() { AutoPopDelay = 4000, InitialDelay = 450 };
    private readonly List<Control> surfaces = [];
    private readonly List<TabChip> entries = [];
    private int active;
    private int layoutSlots;
    private ContextMenuStrip? popup;

    public event Action<int>? SelectTab, CloseTab, TabMenu;
    public event Action<int, int>? MoveTab;
    public event Action? NewTab;
    private sealed record TabChip(string Name, string Path, bool Pinned);

    public TabStrip()
    {
        Height = 35;
        Dock = DockStyle.Fill;
        BackColor = Bar;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        AccessibleName = "标签页";
    }

    public void RefreshTabs(IEnumerable<(string Name, string Path, bool Pinned)> items, int selected)
    {
        entries.Clear();
        entries.AddRange(items.Select(x => new TabChip(x.Name, x.Path, x.Pinned)));
        active = selected;
        Render();
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        if (surfaces is not null && VisibleSlots() != layoutSlots) Render();
    }

    private int VisibleSlots() => Math.Max(1, (Width - 90 * DeviceDpi / 96) / Math.Max(110, (146 * DeviceDpi / 96) + 3));

    private void Render()
    {
        SuspendLayout();
        try
        {
            foreach (var control in surfaces) { tooltips.SetToolTip(control, null); control.Dispose(); }
            surfaces.Clear();
            layoutSlots = VisibleSlots();
            int start = Math.Clamp(active - layoutSlots + 1, 0, Math.Max(0, entries.Count - layoutSlots));
            float scale = DeviceDpi / 96f;
            int chipW = (int)(120 * scale), closeW = (int)(26 * scale);
            int x = (int)(5 * scale);
            int h = Math.Max(18, Height - 7);
            var more = entries.Count > layoutSlots;
            for (int i = start; i < Math.Min(entries.Count, start + layoutSlots); i++)
            {
                int index = i;
                var entry = entries[i];
                var background = active == i ? Color.White : Bar;
                string name = (entry.Pinned ? "●  " : "") + entry.Name;
                var tab = Add(name, entry.Path, x, h, chipW, background, () => SelectTab?.Invoke(index));
                tab.TextAlign = ContentAlignment.MiddleLeft;
                tab.AccessibleName = "标签 " + entry.Name;
                tab.AllowDrop = true;
                Point point = Point.Empty;
                tab.MouseDown += (_, e) =>
                {
                    point = e.Location;
                    if (e.Button == MouseButtons.Middle) CloseTab?.Invoke(index);
                    if (e.Button == MouseButtons.Right) TabMenu?.Invoke(index);
                };
                tab.MouseMove += (_, e) =>
                {
                    if (e.Button == MouseButtons.Left && Math.Abs(e.X - point.X) >= SystemInformation.DragSize.Width)
                        tab.DoDragDrop(new TabDrag(index), DragDropEffects.Move);
                };
                tab.DragOver += (_, e) => e.Effect = e.Data?.GetDataPresent(typeof(TabDrag)) == true ? DragDropEffects.Move : DragDropEffects.None;
                tab.DragDrop += (_, e) =>
                {
                    if (e.Data?.GetData(typeof(TabDrag)) is TabDrag data)
                        BeginInvoke(() => MoveTab?.Invoke(data.Index, index));
                };
                if (!entry.Pinned)
                    Add("×", "关闭 " + entry.Name, x + chipW, h, closeW, background, () => CloseTab?.Invoke(index));
                x += chipW + closeW + 3;
            }
            Add("+", "新建标签（Ctrl+T）", x, h, closeW + 5, Bar, () => NewTab?.Invoke());
            if (more) Add("⋯", "全部标签", x + closeW + 8, h, closeW + 5, Bar, ShowOverflow);
        }
        finally { ResumeLayout(); }
    }

    private Button Add(string text, string help, int x, int height, int width, Color background, Action click)
    {
        var button = new Button {
            FlatStyle = FlatStyle.Flat, ForeColor = Ink, BackColor = background, AutoEllipsis = true,
            Text = text, UseMnemonic = false, Bounds = new Rectangle(x, 5, width, height),
            AccessibleName = help, AccessibleRole = AccessibleRole.PushButton
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(239, 246, 255);
        // Rendering replaces this button, so dispatch after WinForms finishes its click.
        button.Click += (_, _) => BeginInvoke(click);
        Controls.Add(button);
        surfaces.Add(button);
        tooltips.SetToolTip(button, help);
        return button;
    }

    private void ShowOverflow()
    {
        popup?.Dispose();
        popup = new ContextMenuStrip();
        for (int i = 0; i < entries.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem(entries[i].Name.Replace("&", "&&")) { Checked = i == active };
            item.Click += (_, _) => SelectTab?.Invoke(index);
            popup.Items.Add(item);
        }
        popup.Show(this, new Point(Width - 80, Height));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { tooltips.Dispose(); popup?.Dispose(); }
        base.Dispose(disposing);
    }

    private sealed record TabDrag(int Index);
}
