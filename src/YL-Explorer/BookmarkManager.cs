namespace YLExplorer;

internal sealed class BookmarkManager : Form
{
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        AppTheme.StyleDialog(this);
    }

    private readonly BookmarkBar bar;
    private BookmarkTree Tree => bar.Tree;
    private readonly TreeView groups = new()
    {
        Dock = DockStyle.Fill, HideSelection = false, ShowLines = false, FullRowSelect = true,
        AllowDrop = true, AccessibleName = "书签分组", ShowNodeToolTips = true
    };
    private readonly TextBox search = new()
    {
        Dock = DockStyle.Fill, PlaceholderText = "搜索所有书签和分组", AccessibleName = "搜索书签"
    };
    private readonly ListView list = new()
    {
        Dock = DockStyle.Fill, FullRowSelect = true, MultiSelect = false, View = View.Details,
        HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "分组内容",
        AllowDrop = true, ShowItemToolTips = true
    };
    private readonly Label count = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button open, newTab, edit, remove, move;
    private readonly ImageList icons = new() { ColorDepth = ColorDepth.Depth32Bit };
    private readonly ContextMenuStrip actions = new();
    private Favorite? dragging;
    private TreeNode? hover;
    private ListViewItem? hoverRow;
    private bool refreshing;
    private Favorite Current => groups.SelectedNode?.Tag as Favorite ?? Tree.Root;
    private Favorite? Selected => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as Favorite : null;
    internal Favorite? Picked { get; private set; }
    internal bool NewTab { get; private set; }

    internal BookmarkManager(BookmarkBar bar)
    {
        this.bar = bar;
        Text = "管理书签";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = ShowInTaskbar = false;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(858, 508);
        MinimumSize = new Size(740, 370);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(12) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 40, 0, 34, 40 })
            grid.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));

        list.Columns.Add("名称", 184);
        list.Columns.Add("位置", 364);
        AppTheme.StyleDetails(list);
        void SizeLocation() => list.Columns[1].Width = Math.Max(LogicalToDeviceUnits(150),
            list.ClientSize.Width - list.Columns[0].Width);
        list.SizeChanged += (_, _) => SizeLocation();
        list.ColumnWidthChanged += (_, e) => { if (e.ColumnIndex == 0) SizeLocation(); };
        var create = new AppTheme.DialogButton { Text = "新建分组…", Dock = DockStyle.Fill };
        create.Click += (_, _) => CreateGroup(Current);
        grid.Controls.Add(create, 0, 0);
        if (AppTheme.Dark)
        {
            groups.HandleCreated += (_, _) => AppTheme.StyleExplorerControl(groups);
            groups.BorderStyle = list.BorderStyle = BorderStyle.None;
            search.BorderStyle = BorderStyle.None;
            var field = new Panel { Dock = DockStyle.Fill, Padding = new Padding(7), BackColor = AppTheme.Surface };
            field.Controls.Add(search);
            field.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, field.ClientRectangle,
                search.Focused ? AppTheme.Accent : AppTheme.Line, ButtonBorderStyle.Solid);
            search.GotFocus += (_, _) => field.Invalidate();
            search.LostFocus += (_, _) => field.Invalidate();
            grid.Controls.Add(field, 1, 0);
        }
        else grid.Controls.Add(search, 1, 0);
        grid.Controls.Add(groups, 0, 1);
        grid.Controls.Add(list, 1, 1);
        grid.Controls.Add(count, 0, 2);
        grid.SetColumnSpan(count, 2);
        var commands = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        Button Action(string caption, Action click)
        {
            var b = new AppTheme.DialogButton { Text = caption, AutoSize = true, Height = 30, Padding = new Padding(5, 0, 5, 0) };
            b.Click += (_, _) => click();
            commands.Controls.Add(b);
            return b;
        }
        var done = Action("关闭", Close);
        done.DialogResult = DialogResult.Cancel;
        newTab = Action("新标签打开", () => Pick(true));
        open = Action("打开", () => Pick(false));
        edit = Action("编辑…", () => Edit(Selected));
        remove = Action("移除书签", () => Remove(Selected));
        move = Action("移动到…", () => ShowMenu(Selected, move!.PointToScreen(new Point(0, move.Height)), true));
        grid.Controls.Add(commands, 0, 3);
        grid.SetColumnSpan(commands, 2);
        Controls.Add(grid);
        CancelButton = done;
        AcceptButton = open;
        groups.AfterSelect += (_, _) =>
        {
            if (refreshing) return;
            search.Clear();
            RefreshList();
        };
        groups.NodeMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            groups.SelectedNode = e.Node;
            ShowMenu(Current, Cursor.Position);
        };
        groups.KeyDown += (_, e) =>
        {
            if (bar.Options.ShortcutsEnabled && e.KeyCode == Keys.F2) { e.SuppressKeyPress = true; Edit(Current); }
        };
        list.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) ShowMenu(list.GetItemAt(e.X, e.Y)?.Tag as Favorite ?? Current, Cursor.Position);
        };
        list.ItemActivate += (_, _) => Pick(ModifierKeys == Keys.Control);
        list.SelectedIndexChanged += (_, _) => { if (!refreshing) UpdateButtons(); };
        list.KeyDown += (_, e) =>
        {
            if (bar.Options.ShortcutsEnabled && e.KeyCode == Keys.F2) { e.SuppressKeyPress = true; Edit(Selected); }
            else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Pick(e.Control && bar.Options.ShortcutsEnabled); }
            else if (bar.Options.ShortcutsEnabled && e.KeyCode == Keys.Back && Tree.Parent(Current) is { } parent)
            { e.SuppressKeyPress = true; Navigate(parent); }
        };
        search.TextChanged += (_, _) => { if (!refreshing) RefreshList(); };
        search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; list.Focus(); }
            else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Pick(e.Control && bar.Options.ShortcutsEnabled); }
        };
        groups.ItemDrag += (_, e) => StartMove(groups, (e.Item as TreeNode)?.Tag as Favorite);
        list.ItemDrag += (_, e) => StartMove(list, (e.Item as ListViewItem)?.Tag as Favorite);
        foreach (Control view in new Control[] { groups, list })
        {
            view.DragEnter += DragOverItem;
            view.DragOver += DragOverItem;
            view.DragDrop += DropItem;
            view.DragLeave += (_, _) => Highlight(null);
        }
        ResumeLayout(true);
        Shown += (_, _) =>
        {
            ApplyMetrics();
            RefreshTree(Tree.Root);
            search.Focus();
        };
        DpiChanged += (_, _) => BeginInvoke(ApplyMetrics);
        bar.Changed += RefreshView;
    }

    private void ApplyMetrics()
    {
        int side = LogicalToDeviceUnits(16);
        icons.Images.Clear();
        icons.ImageSize = new Size(side, side);
        icons.Images.Add(NavigationButton.FolderImage(side));
        using var shortcut = SystemIcons.GetStockIcon(StockIconId.Folder,
            StockIconOptions.SmallIcon | StockIconOptions.LinkOverlay);
        icons.Images.Add(shortcut.ToBitmap());
        groups.ImageList = list.SmallImageList = icons;
        groups.ItemHeight = LogicalToDeviceUnits(26);
    }

    private void Navigate(Favorite group)
    {
        search.Clear();
        RefreshTree(group);
    }

    private void CreateGroup(Favorite parent)
    {
        if (bar.CreateGroup(parent, this) is { } group) Navigate(group);
    }

    private void Pick(bool newTab)
    {
        if (Selected is not { } entry) return;
        if (entry.IsGroup && !newTab) { Navigate(entry); return; }
        if (entry.IsGroup && entry.Locations().Length == 0) return;
        Picked = entry;
        NewTab = newTab;
        DialogResult = DialogResult.OK;
    }

    private void Edit(Favorite? node)
    {
        if (node != null && node != Tree.Root) bar.Edit(node, this);
    }

    private void Remove(Favorite? node)
    {
        if (node == null || node == Tree.Root) return;
        if (node.IsGroup) bar.Dissolve(node, this);
        else bar.Remove(node);
    }

    private void ShowMenu(Favorite? entry, Point point, bool moveOnly = false)
    {
        if (entry == null) return;
        while (actions.Items.Count > 0) actions.Items[0].Dispose();
        if (moveOnly) bar.FillMoveTargets(actions.Items, entry);
        else
        {
            if (entry.IsGroup) actions.Items.Add("新建子分组…", null, (_, _) => CreateGroup(entry));
            if (entry != Tree.Root)
            {
                actions.Items.Add(entry.IsGroup ? "重命名分组…" : "编辑书签…", null, (_, _) => Edit(entry));
                actions.Items.Add(bar.MoveMenu(entry));
                actions.Items.Add(entry.IsGroup ? BookmarkBar.GroupRemoval(entry) : "移除书签", null, (_, _) => Remove(entry));
            }
        }
        actions.Show(point);
    }

    private void UpdateButtons()
    {
        var selected = Selected;
        bool group = selected?.IsGroup == true;
        open.Enabled = move.Enabled = edit.Enabled = remove.Enabled = selected != null;
        newTab.Enabled = selected != null && (!group || selected.Locations().Length != 0);
        newTab.Text = group ? "全部打开" : "新标签打开";
        open.Text = group ? "进入分组" : "打开";
        edit.Text = group ? "重命名…" : "编辑…";
        remove.Text = group ? BookmarkBar.GroupRemoval(selected!) : "移除书签";
    }

    private void RefreshView() => RefreshTree(Current);

    private void RefreshTree(Favorite selected)
    {
        refreshing = true;
        groups.BeginUpdate();
        try
        {
            groups.Nodes.Clear();
            TreeNode? match = null;
            TreeNode Build(Favorite node)
            {
                var item = new TreeNode(node.Name) { Tag = node, ToolTipText = node.Name };
                foreach (var child in node.Children!.Where(n => n.IsGroup)) item.Nodes.Add(Build(child));
                if (node == selected) match = item;
                return item;
            }
            var root = Build(Tree.Root);
            groups.Nodes.Add(root);
            root.ExpandAll();
            groups.SelectedNode = match ?? root;
            groups.SelectedNode.EnsureVisible();
        }
        finally { groups.EndUpdate(); refreshing = false; }
        RefreshList();
    }

    private void RefreshList()
    {
        int index = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : 0;
        string term = search.Text.Trim();
        refreshing = true;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            IEnumerable<Favorite> items = Current.Children!;
            if (term.Length > 0) items = Tree.Root.Walk().Skip(1).Where(n =>
                n.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                n.Path.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                Tree.Parent(n)!.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
            foreach (var f in items)
            {
                string detail = f.IsGroup ? $"{f.Children!.Count} 项" : f.Path;
                if (term.Length > 0) detail = Tree.Parent(f)!.Name + "  ›  " + detail;
                list.Items.Add(new ListViewItem(new[] { f.Name, detail }, f.IsGroup ? 0 : 1)
                    { Tag = f, ToolTipText = detail });
            }
            if (list.Items.Count > 0)
            {
                var first = list.Items[Math.Min(list.Items.Count - 1, index)];
                first.Selected = first.Focused = true;
                first.EnsureVisible();
            }
        }
        finally { list.EndUpdate(); refreshing = false; }
        count.Text = term.Length > 0 ? $"找到 {list.Items.Count} 项" :
            list.Items.Count == 0 ? "这里还没有书签。将其他分组里的书签拖到左侧对应分组即可。" :
            $"{list.Items.Count} 项    ·    拖到左侧分组可移动，拖到「书签栏」可移回顶层。";
        UpdateButtons();
    }

    private void StartMove(Control source, Favorite? node)
    {
        if (node == null || node == Tree.Root) return;
        dragging = node;
        try { source.DoDragDrop(new DataObject("YL-Explorer.Manager", "move"), DragDropEffects.Move); }
        finally { dragging = null; Highlight(null); }
    }

    private void Highlight(TreeNode? node, ListViewItem? row = null)
    {
        if (hoverRow != row)
        {
            if (hoverRow != null) hoverRow.BackColor = Color.Empty;
            hoverRow = row;
            if (row != null) row.BackColor = AppTheme.Selection;
        }
        if (hover == node) return;
        if (hover != null) hover.BackColor = Color.Empty;
        hover = node;
        if (hover != null) hover.BackColor = AppTheme.Selection;
    }

    private (Favorite? Target, int? Slot) Destination(object? sender, DragEventArgs e)
    {
        var point = new Point(e.X, e.Y);
        if (sender == groups)
        {
            var node = groups.GetNodeAt(groups.PointToClient(point));
            Highlight(node);
            return (node?.Tag as Favorite, null);
        }
        var p = list.PointToClient(point);
        var item = list.GetItemAt(p.X, p.Y);
        if (item?.Tag is Favorite { IsGroup: true } group &&
            p.Y >= item.Bounds.Top + 4 && p.Y < item.Bounds.Bottom - 4)
        {
            Highlight(null, item);
            return (group, null);
        }
        Highlight(null);
        if (search.Text.Trim().Length != 0) return (null, null);
        return (Current, item == null ? list.Items.Count : item.Index + (p.Y < item.Bounds.Top + item.Bounds.Height / 2 ? 0 : 1));
    }

    private void DragOverItem(object? sender, DragEventArgs e)
    {
        var (target, _) = Destination(sender, e);
        e.Effect = dragging != null && target != null && Tree.CheckDestination(dragging, target) == null
            ? DragDropEffects.Move : DragDropEffects.None;
    }

    private void DropItem(object? sender, DragEventArgs e)
    {
        var (target, slot) = Destination(sender, e);
        Highlight(null);
        if (dragging != null && target != null && Tree.CheckDestination(dragging, target) == null)
            bar.MoveBookmark(dragging, target, slot);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            bar.Changed -= RefreshView;
            actions.Dispose();
            icons.Dispose();
        }
        base.Dispose(disposing);
    }
}
