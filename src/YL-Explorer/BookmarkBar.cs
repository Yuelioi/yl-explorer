using System.Globalization;

namespace YLExplorer;

internal sealed partial class BookmarkBar : ToolStrip
{
    internal const int LogicalHeight = 25;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Preferences Options { get; set; } = Preferences.Default;
    internal BookmarkTree Tree { get; }
    private Favorite Root => Tree.Root;
    private Favorite? pressed, highlighted;
    private static Favorite? dragging;
    private Bitmap folder, groupIcon;
    private ContextMenuStrip? popup;
    private int marker = -1;
    private Point pressPoint;
    private const string DragFormat = "YL-Explorer.Bookmark";

    public event Action? Changed;
    public event Action<string, bool>? OpenRequested;
    public event Action<string[]>? OpenGroupRequested;
    public event Action? ManageRequested;
    public event Action<string>? Notice;
    private event Action? Refreshed;

    public BookmarkBar(List<Favorite> favorites)
    {
        Tree = new BookmarkTree(favorites);
        Dock = DockStyle.Fill;
        AutoSize = false;
        Height = LogicalHeight;
        Margin = Padding.Empty;
        Padding = new Padding(5, 0, 4, 0);
        GripStyle = ToolStripGripStyle.Hidden;
        Renderer = new BookmarkRenderer();
        BackColor = Color.White;
        ForeColor = Color.FromArgb(29, 34, 40);
        AccessibleName = "书签栏";
        AllowDrop = true;
        expandGroup.Tick += (_, _) => ExpandHoveredGroup();
        folder = NavigationButton.FolderImage(ImageScalingSize.Width);
        groupIcon = GroupImage(ImageScalingSize.Width);
        RefreshItems();
    }

    private static Bitmap GroupImage(int side)
    {
        using var icon = SystemIcons.GetStockIcon(StockIconId.Stack, side);
        return icon.ToBitmap();
    }

    private sealed class BookmarkRenderer : ToolStripSystemRenderer
    {
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is not BookmarkBar) { base.OnRenderToolStripBorder(e); return; }
            using var pen = new Pen(AppTheme.Line);
            e.Graphics.DrawLine(pen, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (SystemInformation.HighContrast || e.ToolStrip is not BookmarkBar bar ||
                e.Item is not ToolStripButton button || button.Tag is not Favorite)
            {
                base.OnRenderButtonBackground(e);
                return;
            }
            bool active = button.Pressed || button.Checked;
            if (!active && !button.Selected) return;
            using var brush = new SolidBrush(active ? AppTheme.Selection : NavigationButton.Hover);
            int radius = bar.LogicalToDeviceUnits(4);
            var state = e.Graphics.Save();
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillRoundedRectangle(brush, new Rectangle(Point.Empty, button.Size), new Size(radius, radius));
            e.Graphics.Restore(state);
        }
    }

    internal void ApplyDisplayMetrics(Font font, int side)
    {
        Font = font;
        if (ImageScalingSize.Width == side && folder.Width == side) return;
        popup?.Dispose();
        popup = null;
        using var previous = folder;
        using var previousGroup = groupIcon;
        ImageScalingSize = new Size(side, side);
        folder = NavigationButton.FolderImage(side);
        groupIcon = GroupImage(side);
        RefreshItems();
    }

    internal void Commit()
    {
        RefreshItems();
        Changed?.Invoke();
    }

    public void RefreshItems()
    {
        SuspendLayout();
        try
        {
            for (int i = Items.Count - 1; i >= 0; i--) Items[i].Dispose();
            if (Root.Children!.Count == 0)
                Items.Add(new ToolStripLabel(Options.Enabled(TabAction.SaveBookmark)
                    ? $"拖入标签页或文件夹，按 {Options.Hint(TabAction.SaveBookmark)} 添加书签，右键新建分组"
                    : "拖入标签页或文件夹添加书签，右键新建分组")
                {
                    Margin = new Padding(6, 0, 0, 0), ForeColor = AppTheme.Muted
                });
            foreach (var entry in Root.Children)
            {
                var button = new ToolStripButton(ShortLabel(entry.Name))
                {
                    AccessibleRole = entry.IsGroup ? AccessibleRole.ButtonDropDown : AccessibleRole.PushButton,
                    Tag = entry, AccessibleName = entry.IsGroup ? "分组 " + entry.Name : entry.Name,
                    ToolTipText = Tooltip(entry), Margin = new Padding(1, 2, 1, 2), Padding = new Padding(3, 0, 3, 0)
                };
                BindIcon(button, entry);
                button.Click += (_, _) =>
                {
                    if (dragging != null) return;
                    if (!entry.IsGroup) Open(entry);
                    else
                    {
                        // The overflow menu may be closed by the time the click is dispatched.
                        var point = button.GetCurrentParent()!.PointToScreen(new Point(button.Bounds.Left, button.Bounds.Bottom));
                        BeginInvoke(() => ShowGroup(button, entry, point));
                    }
                };
                button.MouseUp += (_, e) =>
                {
                    if (e.Button == MouseButtons.Right) ShowActions(entry);
                    if (e.Button == MouseButtons.Middle) Open(entry, true);
                };
                Items.Add(button);
            }
        }
        finally { ResumeLayout(); }
        Refreshed?.Invoke();
        TrimIcons();
    }

    private static string ShortLabel(string name)
    {
        var text = new StringInfo(name);
        return (text.LengthInTextElements > 18 ? text.SubstringByTextElements(0, 17) + "…" : name).Replace("&", "&&");
    }

    private static string Tooltip(Favorite entry) => entry.IsGroup ?
        $"{entry.Name}（{entry.Locations().Length} 个书签）\n单击展开，或拖入标签页、书签或文件夹" : entry.Name + Environment.NewLine + entry.Path;

    private void Open(Favorite entry, bool newTab = false)
    {
        if (entry.IsGroup) OpenGroupRequested?.Invoke(entry.Locations());
        else OpenRequested?.Invoke(entry.Path, newTab || Options.OpenBookmarksInNewTab || (ModifierKeys & Keys.Control) != 0);
    }

    private ContextMenuStrip CreatePopup(Favorite? group = null)
    {
        popup?.Dispose();
        popup = new ContextMenuStrip { Font = Font, ShowItemToolTips = true, Tag = group };
        return popup;
    }

    internal void FillBookmarks(ToolStripMenuItem parent, ContextMenuStrip menu, string? path, Action toggle)
    {
        var items = parent.DropDownItems;
        items.Add(new ToolStripMenuItem(Tree.Find(path) != null ? "移除当前书签" : "添加当前文件夹", null, (_, _) => toggle())
        {
            Enabled = Workspace.ValidLocation(path), ShortcutKeyDisplayString = Options.Hint(TabAction.SaveBookmark)
        });
        AddBarCommands(items);
        if (Root.Children!.Count > 0) items.Add(new ToolStripSeparator());
        foreach (var node in Root.Children) items.Add(BookmarkItem(node, menu));
    }

    private void AddBarCommands(ToolStripItemCollection items)
    {
        items.Add("新建分组…", null, (_, _) => CreateGroup(Root));
        items.Add(new ToolStripMenuItem("管理书签…", null, (_, _) => ManageRequested?.Invoke())
        {
            ShortcutKeyDisplayString = Options.Hint(TabAction.ManageBookmarks)
        });
    }

    private void ShowGroup(ToolStripButton button, Favorite group, Point point)
    {
        if (button.IsDisposed || Tree.Parent(group) != Root) return;
        if (popup is { Visible: true } && popup.Tag == group) return;
        popup?.Close();
        var menu = CreatePopup(group);
        AddGroup(menu, group, menu);
        button.Checked = true;
        // A delayed bar tooltip can cover the second menu row and take the
        // next mouse press, dismissing the popup instead of starting a drag.
        ShowItemToolTips = false;
        menu.Closed += (_, _) =>
        {
            if (!button.IsDisposed) button.Checked = false;
            if (!IsDisposed && dragging == null) ShowItemToolTips = true;
        };
        menu.Show(this, PointToClient(point));
    }

    private void AddGroup(ToolStripDropDown list, Favorite group, ContextMenuStrip menu)
    {
        if (menu.Tag is Favorite) EnableGroupDrag(list, group);
        var items = list.Items;
        foreach (var entry in group.Children!) items.Add(BookmarkItem(entry, menu));
        if (group.Children.Count == 0) items.Add(new ToolStripMenuItem("空分组，可拖入书签") { Enabled = false });
        items.Add(new ToolStripSeparator());
        items.Add("新建子分组…", null, (_, _) => CreateGroup(group));
        items.Add("在标签页中全部打开", null, (_, _) => Open(group)).Enabled = group.Locations().Length != 0;
    }

    private ToolStripMenuItem BookmarkItem(Favorite entry, ContextMenuStrip menu)
    {
        var item = new ToolStripMenuItem(ShortLabel(entry.Name))
        {
            AccessibleName = entry.Name, ToolTipText = Tooltip(entry), Tag = entry
        };
        BindIcon(item, entry);
        if (entry.IsGroup) AddGroup(item.DropDown, entry, menu);
        bool left = true;
        item.MouseDown += (_, e) =>
        {
            left = e.Button == MouseButtons.Left;
            if (left && menu.Tag is Favorite) ArmMenuDrag(entry, menu);
        };
        item.Click += (_, _) => { if (left && dragging == null && !entry.IsGroup) Open(entry); };
        item.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) { menu.Close(); ShowActions(entry); }
            if (e.Button == MouseButtons.Middle) { menu.Close(); Open(entry, true); }
        };
        return item;
    }

    internal ToolStripMenuItem MoveMenu(Favorite entry)
    {
        var menu = new ToolStripMenuItem("移动到");
        FillMoveTargets(menu.DropDownItems, entry);
        return menu;
    }

    internal void FillMoveTargets(ToolStripItemCollection items, Favorite entry)
    {
        var parent = Tree.Parent(entry);
        foreach (var (target, label) in Tree.Destinations())
        {
            if (entry.IsGroup && entry.Walk().Contains(target)) continue;
            var reason = Tree.CheckDestination(entry, target);
            items.Add(new ToolStripMenuItem(label.Replace("&", "&&"), null, (_, _) => MoveBookmark(entry, target))
            { Enabled = reason == null && parent != target, Checked = parent == target, ToolTipText = reason ?? "" });
        }
    }

    internal ToolStripMenuItem SaveTabMenu(Favorite tab)
    {
        var existing = Tree.Find(tab.Path);
        var menu = new ToolStripMenuItem(existing == null ? "添加书签到" : "移动书签到");
        if (existing != null) FillMoveTargets(menu.DropDownItems, existing);
        else
            foreach (var (target, label) in Tree.Destinations())
                menu.DropDownItems.Add(label.Replace("&", "&&"), null, (_, _) => AddTab(tab, target));
        return menu;
    }

    private void ShowActions(Favorite entry, Point? sidebarPoint = null)
    {
        Point point = sidebarPoint ?? Cursor.Position;
        popup?.Close();
        BeginInvoke(() =>
        {
            if (Tree.Parent(entry) is not { } parent) return;
            var menu = CreatePopup();
            void Add(string caption, Action run, bool enabled = true) =>
                menu.Items.Add(caption, null, (_, _) => run()).Enabled = enabled;

            if (entry.IsGroup)
            {
                Add("在标签页中全部打开", () => Open(entry), entry.Locations().Length != 0);
                Add("新建子分组…", () => CreateGroup(entry));
                Add("编辑分组和图标…", () => Edit(entry));
            }
            else
            {
                Add("在新标签页打开", () => Open(entry, true));
                Add("编辑书签…", () => Edit(entry));
            }
            menu.Items.Add(MoveMenu(entry));
            menu.Items.Add(new ToolStripSeparator());
            int index = parent.Children!.IndexOf(entry);
            bool horizontal = parent == Root && sidebarPoint == null;
            Add(horizontal ? "向左移动" : "上移", () => MoveBookmark(entry, parent, index - 1), index > 0);
            Add(horizontal ? "向右移动" : "下移", () => MoveBookmark(entry, parent, index + 2), index + 1 < parent.Children.Count);
            menu.Items.Add(new ToolStripSeparator());
            if (entry.IsGroup) Add(GroupRemoval(entry), () => Dissolve(entry, FindForm()));
            else Add("移除书签", () => Remove(entry));
            AddBarCommands(menu.Items);
            menu.Show(point);
        });
    }

    internal static string GroupRemoval(Favorite entry) =>
        entry.Children!.Count == 0 ? "删除空分组" : "取消分组，保留内容";

    internal void Dissolve(Favorite group, IWin32Window? owner)
    {
        if (Tree.Dissolve(group)) Commit();
        else MessageBox.Show(owner, "上一级已有同名分组，请先重命名子分组。", "取消分组",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    internal void MoveBookmark(Favorite entry, Favorite parent, int? slot = null)
    {
        if (Tree.Move(entry, parent, slot)) Commit();
    }

    internal Favorite? CreateGroup(Favorite parent, IWin32Window? owner = null)
    {
        using var dialog = new BookmarkEditor(Tree, parent, null);
        if (dialog.ShowDialog(owner ?? FindForm()) != DialogResult.OK) return null;
        var group = new Favorite("", dialog.LabelText, []) { Picture = dialog.Picture };
        parent.Children!.Add(group);
        Commit();
        return group;
    }

    internal void Edit(Favorite entry, IWin32Window? owner = null)
    {
        if (Tree.Parent(entry) is not { } parent) return;
        using var dialog = new BookmarkEditor(Tree, parent, entry);
        if (dialog.ShowDialog(owner ?? FindForm()) != DialogResult.OK) return;
        if (!entry.IsGroup)
        {
            entry.Path = dialog.Folder;
            Tree.Move(entry, dialog.Destination);
        }
        else entry.Picture = dialog.Picture;
        entry.Name = dialog.LabelText;
        Commit();
    }

    internal void Remove(Favorite entry)
    {
        if (entry.IsGroup || Tree.Parent(entry)?.Children?.Remove(entry) != true) return;
        Commit();
        Notice?.Invoke("已移除书签");
    }

    internal void AddTab(Favorite tab, Favorite parent, int? slot = null)
    {
        var existing = Tree.Find(tab.Path);
        if (existing != null)
        {
            if (Tree.Move(existing, parent, slot))
            {
                Commit();
                Notice?.Invoke($"书签已移至「{parent.Name}」");
            }
            else Notice?.Invoke("这个文件夹已在此处。");
            return;
        }
        if (Tree.Count >= Workspace.MaxFavorites) { Notice?.Invoke("书签已满，请先移除一个。"); return; }
        parent.Children!.Insert(slot ?? parent.Children.Count, tab);
        Commit();
        Notice?.Invoke($"已在「{parent.Name}」添加书签");
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        pressPoint = e.Location;
        pressed = e.Button == MouseButtons.Left ? GetItemAt(e.Location)?.Tag as Favorite : null;
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        pressed = null;
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right && GetItemAt(e.Location) is null or ToolStripLabel)
        {
            ShowBarCommands(this, e.Location);
        }
    }

    private void ShowBarCommands(Control owner, Point point)
    {
        var actions = CreatePopup();
        AddBarCommands(actions.Items);
        actions.Show(owner, point);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left || pressed == null || dragging != null) return;
        var size = SystemInformation.DragSize;
        if (Math.Abs(e.X - pressPoint.X) < size.Width && Math.Abs(e.Y - pressPoint.Y) < size.Height) return;
        var entry = pressed;
        pressed = null;
        DragFromBar(entry);
    }

    private static void DragBookmark(Control source, Favorite entry)
    {
        dragging = entry;
        try { source.DoDragDrop(new DataObject(DragFormat, "move"), DragDropEffects.Move); }
        finally { dragging = null; }
    }

    // The middle of a folder accepts children. Its two edges remain insertion slots.
    private (Favorite Parent, int? Slot, int Marker) Hit(int x)
    {
        int pos = Padding.Left, index = 0;
        foreach (ToolStripItem item in Items)
        {
            if (item.Tag is not Favorite node || item.Placement != ToolStripItemPlacement.Main) break;
            var bounds = item.Bounds;
            int edge = Math.Min(bounds.Width / 4, LogicalToDeviceUnits(13));
            if (node.IsGroup && node != dragging && x >= bounds.Left + edge && x < bounds.Right - edge)
                return (node, null, -1);
            if (x < bounds.Left + bounds.Width / 2) break;
            pos = bounds.Right;
            index++;
        }
        return (Root, index, pos);
    }

    private void Mark(Favorite? group, int x = -1)
    {
        if (marker == x && highlighted == group) return;
        highlighted = group;
        marker = x;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (marker >= 0) e.Graphics.FillRectangle(SystemBrushes.Highlight, marker, 3, 2, Math.Max(1, Height - 6));
        if (highlighted != null)
            foreach (ToolStripItem item in Items)
                if (item.Tag == highlighted)
                {
                    using var brush = new SolidBrush(Color.FromArgb(44, SystemColors.Highlight));
                    e.Graphics.FillRectangle(brush, item.Bounds);
                    e.Graphics.DrawRectangle(SystemPens.Highlight, Rectangle.Inflate(item.Bounds, -1, -1));
                }
    }

    protected override void OnDragEnter(DragEventArgs drgevent) => OnDragOver(drgevent);
    protected override void OnDragLeave(EventArgs e)
    {
        Mark(null);
        HoverGroup(null);
    }

    private DragDropEffects Effect(DragEventArgs e, Favorite target)
    {
        if (dragging != null && e.Data?.GetDataPresent(DragFormat) == true)
            return Tree.Parent(dragging) != null && Tree.CheckDestination(dragging, target) == null ?
                e.AllowedEffect & DragDropEffects.Move : DragDropEffects.None;
        if (TabStrip.DraggedBookmark(e.Data) != null) return e.AllowedEffect & DragDropEffects.Link;
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            return e.AllowedEffect.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffect & DragDropEffects.Copy;
        return DragDropEffects.None;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        var point = PointToClient(new Point(e.X, e.Y));
        var hit = Hit(point.X);
        e.Effect = Effect(e, hit.Parent);
        HoverGroup(e.Effect == DragDropEffects.Move && hit.Parent != Root ? GetItemAt(point) : null);
        if (e.Effect == DragDropEffects.None) Mark(null);
        else Mark(hit.Parent == Root ? null : hit.Parent, hit.Marker);
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        HoverGroup(null);
        Mark(null);
        var (target, slot, _) = Hit(PointToClient(new Point(e.X, e.Y)).X);
        DropBookmark(e, target, slot);
    }

    private void DropBookmark(DragEventArgs e, Favorite target, int? slot)
    {
        e.Effect = Effect(e, target);
        if (e.Effect == DragDropEffects.None) return;
        if (dragging != null) MoveBookmark(dragging, target, slot);
        else if (TabStrip.DraggedBookmark(e.Data) is { } tab) AddTab(tab, target, slot);
        else if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) AddFolders(paths, target, slot);
    }

    private void AddFolders(string[] paths, Favorite parent, int? slot = null)
    {
        int index = slot ?? parent.Children!.Count;
        int added = 0, count = Tree.Count;
        string? message = null;
        foreach (string path in paths)
        {
            if (count + added >= Workspace.MaxFavorites) { message = "书签已满，请先移除一个。"; break; }
            if (!Path.IsPathFullyQualified(path) || !Workspace.ValidLocation(path) || !Directory.Exists(path))
            { message = "只能添加可访问的文件夹。"; continue; }
            string folderPath = Path.TrimEndingDirectorySeparator(path);
            if (Tree.Find(folderPath) != null) { message = "这个文件夹已在书签中。"; continue; }
            string name = Path.GetFileName(folderPath);
            if (name.Length == 0) name = folderPath;
            parent.Children!.Insert(index + added++, new Favorite(folderPath, Favorite.Shorten(name)));
        }
        if (added > 0) Commit();
        Notice?.Invoke((added > 0 ? $"已添加 {added} 个书签。" : "") + message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            expandGroup.Dispose();
            popup?.Dispose();
            folders.Dispose();
            foreach (var image in pictures.Values) image.Dispose();
            pictures.Clear();
            folder.Dispose();
            groupIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class BookmarkEditor : Form
    {
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            AppTheme.StyleDialog(this);
        }

        private readonly TextBox folderPath = new() { Dock = DockStyle.Fill, AccessibleName = "文件夹路径" };
        public string Folder => Path.TrimEndingDirectorySeparator(folderPath.Text.Trim().Trim('"'));
        private readonly TextBox label = new() { Dock = DockStyle.Fill };
        private readonly ComboBox groupName = new()
        {
            Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "分组"
        };
        public string LabelText => label.Text.Trim();
        internal byte[]? Picture { get; private set; }
        public Favorite Destination => ((DestinationItem)groupName.SelectedItem!).Node;
        private sealed record DestinationItem(Favorite Node, string Label)
        {
            public override string ToString() => Label;
        }

        public BookmarkEditor(BookmarkTree tree, Favorite parent, Favorite? entry)
        {
            bool group = entry == null || entry.IsGroup;
            Text = entry == null ? "新建分组" : group ? "编辑分组" : "编辑书签";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(group ? 432 : 520, group ? 202 : 218);
            var fields = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = group ? 4 : 5
            };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            label.AccessibleName = group ? "分组名" : "书签名称";
            label.MaxLength = group ? Favorite.MaxGroupLength : Favorite.MaxNameLength;
            label.Text = entry?.Name ?? "";
            fields.Controls.Add(new Label { Text = "名称", AutoSize = true, Margin = new Padding(3, 6, 0, 0) }, 0, 0);
            fields.Controls.Add(label, 1, 0);

            if (group) AddPicturePicker(fields, entry?.Picture);
            else
            {
                fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
                fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
                fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
                fields.Controls.Add(new Label { Text = "位置", AutoSize = true, Margin = new Padding(3, 6, 0, 0) }, 0, 1);
                folderPath.Text = entry!.Path;
                fields.Controls.Add(folderPath, 1, 1);
                fields.Controls.Add(new Label { Text = "分组", AutoSize = true, Margin = new Padding(3, 6, 0, 0) }, 0, 2);
                foreach (var (node, caption) in tree.Destinations())
                {
                    int index = groupName.Items.Add(new DestinationItem(node, caption));
                    if (node == parent) groupName.SelectedIndex = index;
                }
                fields.Controls.Add(groupName, 1, 2);
                var help = new Label { AutoSize = true, Text = "选择「书签栏」可将书签移回顶层。", ForeColor = AppTheme.Muted };
                fields.Controls.Add(help, 1, 3);
            }

            var save = new Button { Text = entry == null ? "创建" : "保存", AutoSize = true, Enabled = LabelText.Length > 0 };
            var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange([cancel, save]);
            fields.Controls.Add(buttons, 0, group ? 3 : 4);
            fields.SetColumnSpan(buttons, 2);
            Controls.Add(fields);
            AcceptButton = save;
            CancelButton = cancel;
            label.TextChanged += (_, _) => save.Enabled = LabelText.Length > 0;
            save.Click += (_, _) =>
            {
                if (!group && (!Workspace.ValidLocation(Folder) || (tree.Find(Folder) is { } other && other != entry)))
                {
                    MessageBox.Show(this, "请填写完整的文件夹路径，并检查是否已有相同位置的书签。", Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    folderPath.Focus();
                    return;
                }
                if (group && tree.CheckDestination(entry, parent, LabelText) is { } reason)
                {
                    MessageBox.Show(this, reason, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    label.Focus();
                    return;
                }
                DialogResult = DialogResult.OK;
            };
            Shown += (_, _) => { label.Focus(); label.SelectAll(); };
            ResumeLayout(true);
        }

        private void AddPicturePicker(TableLayoutPanel fields, byte[]? initial)
        {
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            fields.Controls.Add(new Label { Text = "图标", AutoSize = true, Margin = new Padding(3, 11, 0, 0) }, 0, 1);
            var presets = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            fields.Controls.Add(presets, 1, 1);
            var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            fields.Controls.Add(tools, 1, 2);
            var preview = new PictureBox { Size = new(32, 32), SizeMode = PictureBoxSizeMode.Zoom, Margin = new(4, 3, 10, 0) };
            var choose = new Button { Text = "选择图片…", Size = new(104, 32) };
            var reset = new Button { Text = "恢复默认", Size = new(94, 32) };
            tools.Controls.AddRange([preview, choose, reset]);
            var hints = new ToolTip();
            hints.SetToolTip(choose, "选择 ICO 或 PNG 文件，最多 4 MB");
            void SelectPicture(byte[]? pixels)
            {
                using var old = preview.Image;
                preview.Image = pixels == null ? GroupImage(GroupPicture.Side) : GroupPicture.Decode(pixels);
                Picture = pixels;
                reset.Enabled = pixels != null;
            }
            SelectPicture(initial);
            reset.Click += (_, _) => SelectPicture(null);
            choose.Click += (_, _) =>
            {
                using var dialog = new OpenFileDialog { Title = "选择分组图标", Filter = "图标或图片 (*.ico, *.png)|*.ico;*.png", RestoreDirectory = true };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { SelectPicture(GroupPicture.FromFile(dialog.FileName)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or
                    ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
                {
                    MessageBox.Show(this, e is InvalidDataException ? e.Message : "无法读取图标，请选择有效的 ICO 或 PNG 文件。",
                        "未更改分组图标", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            (StockIconId Id, string Name)[] choices =
            [
                (StockIconId.Folder, "文件夹"), (StockIconId.ImageFiles, "图片"), (StockIconId.VideoFiles, "视频"),
                (StockIconId.AudioFiles, "音乐"), (StockIconId.DesktopPC, "电脑"), (StockIconId.World, "网络"),
                (StockIconId.Lock, "私密"), (StockIconId.ZipFile, "归档")
            ];
            foreach (var (id, name) in choices)
            {
                using var icon = SystemIcons.GetStockIcon(id, GroupPicture.Side);
                var original = icon.ToBitmap();
                var button = new Button { Size = new(38, 38), Margin = new(2, 3, 2, 3), AccessibleName = name,
                    Image = new Bitmap(original, 22, 22) };
                button.Click += (_, _) => SelectPicture(GroupPicture.Encode(original));
                button.Disposed += (_, _) => { original.Dispose(); button.Image?.Dispose(); };
                hints.SetToolTip(button, name);
                presets.Controls.Add(button);
            }
            Disposed += (_, _) => { hints.Dispose(); preview.Image?.Dispose(); };
        }
    }
}
