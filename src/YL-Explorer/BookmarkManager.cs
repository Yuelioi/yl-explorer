namespace YLExplorer;

internal sealed class BookmarkManager : Form
{
    private readonly List<Favorite> bookmarks;
    private readonly BookmarkBar bar;
    private readonly TextBox search = new() { Dock = DockStyle.Fill, PlaceholderText = "搜索名称、文件夹或分组", AccessibleName = "搜索书签" };
    private readonly ListView list = new()
    {
        Dock = DockStyle.Fill, FullRowSelect = true, MultiSelect = false, View = View.Details,
        HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "所有书签"
    };
    private readonly Label count = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button open, newTab, edit, remove;
    internal Favorite? Picked { get; private set; }
    internal bool NewTab { get; private set; }
    private Favorite? Selected => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as Favorite : null;

    internal BookmarkManager(List<Favorite> entries, BookmarkBar bar)
    {
        bookmarks = entries;
        this.bar = bar;
        Text = "管理书签";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(770, 460);
        MinimumSize = new Size(610, 340);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        list.Columns.Add("名称", 175);
        list.Columns.Add("分组", 135);
        list.Columns.Add("位置", 370);
        list.SizeChanged += (_, _) => list.Columns[2].Width = Math.Max(180,
            list.ClientSize.Width - list.Columns[0].Width - list.Columns[1].Width - SystemInformation.VerticalScrollBarWidth - 2);
        var commands = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        Button Action(string caption, Action click)
        {
            var b = new Button { Text = caption, AutoSize = true, Height = 30, Padding = new Padding(4, 0, 4, 0) };
            b.Click += (_, _) => click();
            commands.Controls.Add(b);
            return b;
        }
        var done = Action("关闭", Close);
        done.DialogResult = DialogResult.Cancel;
        newTab = Action("新标签打开", () => Pick(true));
        open = Action("打开", () => Pick(false));
        edit = Action("编辑…", Edit);
        remove = Action("移除书签", () => { if (Selected is { } entry) { bar.Remove(entry); RefreshList(); } });
        CancelButton = done;
        AcceptButton = open;
        list.ItemActivate += (_, _) => Pick(ModifierKeys == Keys.Control);
        list.SelectedIndexChanged += (_, _) => UpdateButtons();
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F2) { e.SuppressKeyPress = true; Edit(); }
            else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Pick(e.Control); }
        };
        search.TextChanged += (_, _) => RefreshList();
        search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; list.Focus(); }
            else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Pick(e.Control); }
        };
        var filter = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
        filter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        filter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filter.Controls.Add(new Label { Text = "搜索书签", AutoSize = true, Margin = new Padding(3, 6, 0, 0) }, 0, 0);
        filter.Controls.Add(search, 1, 0);
        grid.Controls.Add(filter, 0, 0);
        grid.Controls.Add(list, 0, 1);
        grid.Controls.Add(count, 0, 2);
        grid.Controls.Add(commands, 0, 3);
        Controls.Add(grid);
        ResumeLayout(true);
        Shown += (_, _) => { RefreshList(); search.Focus(); };
    }

    private void Pick(bool newTab)
    {
        if (Selected is not { } entry) return;
        Picked = entry;
        NewTab = newTab;
        DialogResult = DialogResult.OK;
    }

    private void Edit()
    {
        if (Selected is not { } entry) return;
        bar.Edit(entry, false, this);
        RefreshList();
    }

    private void UpdateButtons() => open.Enabled = newTab.Enabled = edit.Enabled = remove.Enabled = Selected != null;

    private void RefreshList()
    {
        int index = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : 0;
        string term = search.Text.Trim();
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var f in bookmarks)
            {
                if (!f.Name.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !f.Path.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    f.Group?.Contains(term, StringComparison.OrdinalIgnoreCase) != true) continue;
                list.Items.Add(new ListViewItem(new[] { f.Name, f.Group ?? "", f.Path }) { Tag = f });
            }
        }
        finally { list.EndUpdate(); }
        if (list.Items.Count > 0)
        {
            var first = list.Items[Math.Min(list.Items.Count - 1, index)];
            first.Selected = first.Focused = true;
            first.EnsureVisible();
        }
        count.Text = bookmarks.Count == 0 ? "打开文件夹后，点地址栏右侧的星标添加书签。" :
            list.Items.Count == 0 ? "没有匹配的书签。请换个关键词。" : $"已显示 {list.Items.Count} 个书签，共 {bookmarks.Count} 个";
        UpdateButtons();
    }
}
