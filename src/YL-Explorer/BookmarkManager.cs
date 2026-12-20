namespace YLExplorer;

internal sealed class BookmarkManager : Form
{
    private readonly Font glyph = FluentIcons.Create(14);
    private readonly Font chevron = FluentIcons.Create(9);
    private readonly Font sectionFont = new("Microsoft YaHei UI", 11f, FontStyle.Bold);
    private readonly Font titleFont = new("Microsoft YaHei UI", 17f, FontStyle.Bold);
    private readonly Label heading = new() { Dock = DockStyle.Fill, AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, Margin = Padding.Empty };

    private static TableLayoutPanel Grid(int[] columns, int[] rows)
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
            ColumnCount = columns.Length, RowCount = rows.Length };
        foreach (int size in columns)
            grid.ColumnStyles.Add(size == 0 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.Absolute, size));
        foreach (int size in rows)
            grid.RowStyles.Add(size == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, size));
        return grid;
    }

    private static Button Command(string text, Action action, bool primary = false)
    {
        var button = new AppTheme.CommandButton(primary) { Text = text, Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(4, 0, 4, 0), Height = 34 };
        button.Click += (_, _) => action();
        return button;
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

    internal BookmarkManager(BookmarkBar bar, Action save)
    {
        this.bar = bar;
        Text = "管理书签 · YL-Explorer";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = ShowInTaskbar = false;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        ClientSize = new Size(910, 552);
        MinimumSize = new Size(780, 438);
        BackColor = AppTheme.Canvas;
        ForeColor = AppTheme.Ink;
        HandleCreated += (_, _) => AppTheme.StyleCaption(this);

        var grid = Grid([214, 0], [0, 64]);
        Controls.Add(grid);
        var rail = Grid([0], [64, 0, 64]);
        rail.BackColor = AppTheme.Paper;
        rail.Padding = new Padding(12, 0, 13, 0);
        rail.Paint += (_, e) =>
        {
            using var edge = new Pen(AppTheme.Edge);
            e.Graphics.DrawLine(edge, rail.Width - 1, 0, rail.Width - 1, rail.Height);
        };
        grid.Controls.Add(rail, 0, 0);
        var brand = Grid([34, 0], [0]);
        brand.Controls.Add(new Label { Text = FluentIcons.Star16Filled, Font = glyph,
            ForeColor = AppTheme.Primary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter }, 0, 0);
        brand.Controls.Add(new Label { Text = "书签分组", Font = sectionFont,
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 1, 0);
        rail.Controls.Add(brand, 0, 0);
        groups.BackColor = list.BackColor = search.BackColor = AppTheme.Paper;
        groups.ForeColor = list.ForeColor = search.ForeColor = AppTheme.Ink;
        groups.BorderStyle = list.BorderStyle = search.BorderStyle = BorderStyle.None;
        groups.HandleCreated += (_, _) => AppTheme.StyleExplorerControl(groups);
        if (!SystemInformation.HighContrast)
        {
            groups.DrawMode = TreeViewDrawMode.OwnerDrawAll;
            groups.DrawNode += DrawGroup;
        }
        rail.Controls.Add(groups, 0, 1);
        rail.Controls.Add(Command("新建分组…", () => CreateGroup(Current)), 0, 2);

        var body = Grid([0], [68, 38, 0, 44]);
        body.Padding = new Padding(24, 0, 24, 0);
        grid.Controls.Add(body, 1, 0);
        var header = Grid([0, 100, 100], [0]);
        heading.Font = titleFont;
        header.Controls.Add(heading, 0, 0);
        header.Controls.Add(Command("导入书签…", () => TransferBookmarks(true, save)), 1, 0);
        header.Controls.Add(Command("导出书签…", () => TransferBookmarks(false, save)), 2, 0);
        body.Controls.Add(header, 0, 0);
        var field = new AppTheme.DialogCard { Dock = DockStyle.Fill, Padding = new Padding(38, 9, 12, 7), Margin = Padding.Empty };
        field.Controls.Add(search);
        field.Paint += (_, e) =>
        {
            int side = field.Height;
            TextRenderer.DrawText(e.Graphics, FluentIcons.Search16, glyph, new Rectangle(0, 0, side, side),
                search.Focused ? AppTheme.Primary : AppTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (!search.Focused) return;
            using var pen = new Pen(AppTheme.Primary, LogicalToDeviceUnits(2));
            e.Graphics.DrawLine(pen, side / 4, side - 2, field.Width - side / 4, side - 2);
        };
        field.Click += (_, _) => search.Focus();
        search.GotFocus += (_, _) => field.Invalidate();
        search.LostFocus += (_, _) => field.Invalidate();
        body.Controls.Add(field, 0, 1);

        list.Columns.Add("名称", 204);
        list.Columns.Add("位置", 364);
        AppTheme.StyleDetails(list, card: true);
        void SizeLocation() => list.Columns[1].Width = Math.Max(LogicalToDeviceUnits(120),
            list.ClientSize.Width - list.Columns[0].Width);
        list.SizeChanged += (_, _) =>
        {
            // Native column widths settle after the resize message.
            if (list.IsHandleCreated) list.BeginInvoke(SizeLocation);
        };
        list.ColumnWidthChanged += (_, e) => { if (e.ColumnIndex == 0) SizeLocation(); };
        var card = new AppTheme.DialogCard { Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 0), Padding = new Padding(10) };
        card.Controls.Add(list);
        body.Controls.Add(card, 0, 2);
        count.ForeColor = AppTheme.Muted;
        count.AutoEllipsis = true;
        body.Controls.Add(count, 0, 3);

        var commands = Grid([84, 92, 152, 0, 80, 108, 94], [0]);
        commands.Padding = new Padding(16, 0, 16, 0);
        commands.BackColor = AppTheme.Paper;
        commands.Paint += (_, e) =>
        {
            using var edge = new Pen(AppTheme.Edge);
            e.Graphics.DrawLine(edge, 0, 0, commands.Width, 0);
        };
        grid.Controls.Add(commands, 0, 1);
        grid.SetColumnSpan(commands, 2);
        edit = Command("编辑…", () => Edit(Selected));
        move = Command("移动到…", () => ShowMenu(Selected, move!.PointToScreen(new Point(0, move.Height)), true));
        remove = Command("移除书签", () => Remove(Selected));
        var done = Command("关闭", Close);
        done.DialogResult = DialogResult.Cancel;
        newTab = Command("新标签打开", () => Pick(true));
        open = Command("打开", () => Pick(false), primary: true);
        commands.Controls.Add(edit, 0, 0);
        commands.Controls.Add(move, 1, 0);
        commands.Controls.Add(remove, 2, 0);
        commands.Controls.Add(done, 4, 0);
        commands.Controls.Add(newTab, 5, 0);
        commands.Controls.Add(open, 6, 0);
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
            list.Focus();
        };
        DpiChanged += (_, _) => BeginInvoke(ApplyMetrics);
        bar.Changed += RefreshView;
    }

    private void TransferBookmarks(bool importing, Action save)
    {
        using FileDialog dialog = importing ? new OpenFileDialog { Title = "导入书签" } :
            new SaveFileDialog { Title = "导出全部书签", FileName = $"YL-Explorer-书签-{DateTime.Today:yyyyMMdd}" };
        const string formats = "YL-Explorer 书签 (*.json)|*.json|HTML 书签 (*.html, *.htm)|*.html;*.htm|XBEL 书签 (*.xml, *.xbel)|*.xml;*.xbel";
        dialog.Filter = importing ? "所有支持的书签文件|*.json;*.html;*.htm;*.xml;*.xbel|" + formats : formats;
        dialog.RestoreDirectory = true;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            if (!importing)
            {
                BookmarkBackup.Export(Tree, dialog.FileName);
                count.Text = $"已导出全部书签和分组到 {Path.GetFileName(dialog.FileName)}";
                return;
            }
            var plan = BookmarkBackup.Preview(Tree, dialog.FileName);
            string skipped = $"跳过 {plan.Skipped} 个重复路径" +
                (plan.Unsupported == 0 ? "。" : $"和 {plan.Unsupported} 个网页或不支持的链接。");
            if (plan.Additions.Count == 0)
            {
                MessageBox.Show(this, $"没有可新增的书签或分组。已{skipped}",
                    dialog.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string summary = $"新增 {plan.Bookmarks} 个书签、{plan.Groups} 个分组，{skipped}";
            if (MessageBox.Show(this, $"将{summary}\n同一级的同名分组会合并，已有书签保留原名称和位置。\n\n确定导入到书签栏吗？",
                dialog.Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            plan.Apply(save);
            bar.Commit();
            Navigate(Tree.Root);
            count.Text = "已" + summary;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or
            System.Text.Json.JsonException or System.Xml.XmlException or System.Text.DecoderFallbackException)
        {
            string reason = e switch
            {
                InvalidDataException => e.Message,
                System.Text.Json.JsonException or System.Xml.XmlException or System.Text.DecoderFallbackException =>
                    "文件格式或编码不正确。请选择 JSON、HTML 或 XBEL XML 书签文件。",
                _ => "请检查文件权限、磁盘空间和文件占用后重试。"
            };
            MessageBox.Show(this, reason, importing ? "导入失败，原书签未更改" : "导出失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyMetrics()
    {
        int side = LogicalToDeviceUnits(18);
        icons.Images.Clear();
        icons.ImageSize = new Size(side, LogicalToDeviceUnits(30));
        void AddImage(Image image)
        {
            var bitmap = new Bitmap(side, icons.ImageSize.Height);
            using (var g = Graphics.FromImage(bitmap))
                g.DrawImage(image, 0, (bitmap.Height - side) / 2, side, side);
            icons.Images.Add(bitmap);
        }
        using var folder = NavigationButton.FolderImage(side);
        AddImage(folder);
        using var shortcut = SystemIcons.GetStockIcon(StockIconId.Folder,
            StockIconOptions.SmallIcon | StockIconOptions.LinkOverlay);
        using var link = shortcut.ToBitmap();
        AddImage(link);
        groups.ImageList = list.SmallImageList = icons;
        groups.ItemHeight = LogicalToDeviceUnits(34);
        groups.Indent = LogicalToDeviceUnits(22);
    }

    private void DrawGroup(object? sender, DrawTreeNodeEventArgs e)
    {
        if (e.Node is not { } node) return;
        var row = new Rectangle(0, e.Bounds.Top, groups.ClientSize.Width, groups.ItemHeight);
        bool selected = node == groups.SelectedNode;
        var color = selected ? AppTheme.Primary : AppTheme.Ink;
        int P(int n) => LogicalToDeviceUnits(n);
        using var paper = new SolidBrush(AppTheme.Paper);
        e.Graphics.FillRectangle(paper, row);
        if (selected || node == hover)
        {
            using var fill = new SolidBrush(AppTheme.Selection);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillRoundedRectangle(fill, Rectangle.Inflate(row, -1, -P(1)), new Size(P(12), P(12)));
            using var accent = new SolidBrush(AppTheme.Primary);
            e.Graphics.FillRoundedRectangle(accent, new Rectangle(P(2), row.Top + (row.Height - P(18)) / 2,
                P(3), P(18)), new Size(P(1), P(1)));
        }
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        int x = node.Bounds.Left;
        int icon = x - icons.ImageSize.Width - P(2);
        if (node.Nodes.Count > 0)
            TextRenderer.DrawText(e.Graphics, node.IsExpanded ? FluentIcons.ChevronDown12 : FluentIcons.ChevronRight12,
                chevron, new Rectangle(icon - groups.Indent + P(2), row.Top, groups.Indent, row.Height),
                color, flags | TextFormatFlags.HorizontalCenter);
        if (icons.Images.Count > 0)
            icons.Draw(e.Graphics, icon, row.Top + (row.Height - icons.ImageSize.Height) / 2, 0);
        TextRenderer.DrawText(e.Graphics, node.Text, groups.Font,
            new Rectangle(x + P(3), row.Top, Math.Max(0, row.Width - x - P(6)), row.Height),
            color, flags | TextFormatFlags.EndEllipsis);
        if (selected && groups.Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(row, -2, -2));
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
        heading.Text = term.Length > 0 ? "搜索结果" : Current.Name;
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
            glyph.Dispose();
            chevron.Dispose();
            titleFont.Dispose();
            sectionFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
