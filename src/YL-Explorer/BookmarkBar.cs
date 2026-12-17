using System.Globalization;

namespace YLExplorer;

internal sealed class BookmarkBar : ToolStrip
{
    internal const int LogicalHeight = 25;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Preferences Options { get; set; } = Preferences.Default;
    private readonly List<Favorite> favorites;
    private Bitmap folder;
    private ContextMenuStrip? popup;
    private int pressed = -1, dragging = -1, marker = -1;
    private Point pressPoint;
    private const string DragFormat = "YL-Explorer.Bookmark";

    public event Action? Changed;
    public event Action<string, bool>? OpenRequested;
    public event Action<string[]>? OpenGroupRequested;
    public event Action? ManageRequested;
    public event Action<string>? Notice;

    public BookmarkBar(List<Favorite> favorites)
    {
        this.favorites = favorites;
        Dock = DockStyle.Fill;
        AutoSize = false;
        Height = LogicalHeight;
        Margin = Padding.Empty;
        Padding = new Padding(5, 0, 4, 0);
        GripStyle = ToolStripGripStyle.Hidden;
        RenderMode = ToolStripRenderMode.System;
        BackColor = Color.White;
        ForeColor = Color.FromArgb(29, 34, 40);
        AccessibleName = "书签栏";
        AllowDrop = true;
        folder = NavigationButton.FolderImage(ImageScalingSize.Width);
        RefreshItems();
    }

    internal void ApplyDisplayMetrics(Font font, int side)
    {
        Font = font;
        if (ImageScalingSize.Width == side && folder.Width == side) return;
        popup?.Dispose();
        popup = null;
        using var previous = folder;
        ImageScalingSize = new Size(side, side);
        folder = NavigationButton.FolderImage(side);
        RefreshItems();
    }

    // Each top-level position is either a single bookmark or a named group.
    private List<List<Favorite>> Sections() => favorites
        .GroupBy(f => f.Group is null ? "P" + f.Path : "G" + f.Group, StringComparer.OrdinalIgnoreCase)
        .Select(g => g.ToList()).ToList();

    private void Commit(List<List<Favorite>> sections)
    {
        favorites.Clear();
        favorites.AddRange(sections.SelectMany(s => s));
        RefreshItems();
        Changed?.Invoke();
    }

    public void RefreshItems()
    {
        SuspendLayout();
        try
        {
            for (int i = Items.Count - 1; i >= 0; i--) Items[i].Dispose();
            if (favorites.Count == 0)
                Items.Add(new ToolStripLabel($"拖入文件夹或按 {Options.Hint(TabAction.SaveBookmark)} 添加书签")
                {
                    Margin = new Padding(6, 0, 0, 0), ForeColor = Color.FromArgb(71, 91, 116)
                });
            foreach (var section in Sections())
            {
                var first = section[0];
                string label = first.Group ?? first.Name;
                var button = new ToolStripButton(ShortLabel(label) + (first.Group is null ? "" : " ▾"), folder)
                {
                    AccessibleName = first.Group is null ? label : "分组 " + label,
                    ToolTipText = first.Group is null ? Tooltip(first) : $"{label}（{section.Count} 个书签）",
                    Margin = new Padding(1, 2, 1, 2), Padding = new Padding(3, 0, 3, 0)
                };
                button.Click += (_, _) =>
                {
                    if (dragging >= 0) return;
                    if (first.Group is null) Open(first);
                    else
                    {
                        var parent = button.GetCurrentParent()!;
                        Point point = parent.PointToScreen(new Point(button.Bounds.Left, button.Bounds.Bottom));
                        BeginInvoke(() => OpenGroup(section, point));
                    }
                };
                button.MouseUp += (_, e) =>
                {
                    if (e.Button == MouseButtons.Right) ShowActions(first, member: false);
                    if (e.Button == MouseButtons.Middle && first.Group is null) Open(first, true);
                };
                Items.Add(button);
            }
        }
        finally { ResumeLayout(); }
    }

    private static string ShortLabel(string name)
    {
        var text = new StringInfo(name);
        return (text.LengthInTextElements > 18 ? text.SubstringByTextElements(0, 17) + "…" : name).Replace("&", "&&");
    }

    private static string Tooltip(Favorite entry) => entry.Name + Environment.NewLine + entry.Path;

    private void Open(Favorite f, bool newTab = false) =>
        OpenRequested?.Invoke(f.Path, newTab || (ModifierKeys & Keys.Control) != 0);

    private ContextMenuStrip CreatePopup()
    {
        popup?.Dispose();
        popup = new ContextMenuStrip { Font = Font, ShowItemToolTips = true };
        return popup;
    }

    private void OpenGroup(List<Favorite> section, Point point)
    {
        var menu = CreatePopup();
        AddGroup(menu.Items, section, menu);
        menu.Show(point);
    }

    internal void FillBookmarks(ToolStripMenuItem parent, ContextMenuStrip menu, string? path, Action toggle)
    {
        var items = parent.DropDownItems;
        var saved = favorites.Any(f => Same(path, f.Path));
        items.Add(new ToolStripMenuItem(saved ? "移除当前书签" : "添加当前文件夹", null, (_, _) => toggle())
        {
            Enabled = Workspace.ValidLocation(path), ShortcutKeyDisplayString = Options.Hint(TabAction.SaveBookmark)
        });
        items.Add(new ToolStripMenuItem("管理书签…", null, (_, _) => ManageRequested?.Invoke())
        {
            ShortcutKeyDisplayString = Options.Hint(TabAction.ManageBookmarks)
        });
        if (favorites.Count > 0) items.Add(new ToolStripSeparator());
        foreach (var section in Sections())
        {
            var first = section[0];
            if (first.Group == null) items.Add(BookmarkItem(first, menu, false));
            else
            {
                var group = new ToolStripMenuItem(ShortLabel(first.Group), folder)
                {
                    AccessibleName = "分组 " + first.Group, ToolTipText = $"{first.Group}（{section.Count} 个书签）"
                };
                AddGroup(group.DropDownItems, section, menu);
                items.Add(group);
            }
        }
    }

    private void AddGroup(ToolStripItemCollection items, List<Favorite> section, ContextMenuStrip menu)
    {
        foreach (var entry in section) items.Add(BookmarkItem(entry, menu, true));
        items.Add(new ToolStripSeparator());
        items.Add("在标签页中全部打开", null, (_, _) => OpenGroupRequested?.Invoke(section.Select(f => f.Path).ToArray()));
    }

    private ToolStripMenuItem BookmarkItem(Favorite entry, ContextMenuStrip menu, bool member)
    {
        var item = new ToolStripMenuItem(ShortLabel(entry.Name), folder)
        {
            AccessibleName = entry.Name, ToolTipText = Tooltip(entry)
        };
        bool left = true;
        item.MouseDown += (_, e) => left = e.Button == MouseButtons.Left;
        item.Click += (_, _) => { if (left) Open(entry); };
        item.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) ShowActions(entry, member);
            if (e.Button == MouseButtons.Middle) { menu.Close(); Open(entry, true); }
        };
        return item;
    }

    private void ShowActions(Favorite entry, bool member)
    {
        Point point = Cursor.Position;
        popup?.Close();
        BeginInvoke(() =>
        {
            var sections = Sections();
            int index = sections.FindIndex(s => s.Contains(entry));
            if (index < 0) return;
            var menu = CreatePopup();
            void Add(string caption, Action run, bool enabled = true)
            {
                var action = new ToolStripMenuItem(caption) { Enabled = enabled };
                action.Click += (_, _) => run();
                menu.Items.Add(action);
            }

            bool group = !member && entry.Group is not null;
            if (!group)
            {
                Add("在新标签页打开", () => Open(entry, true));
                Add("编辑书签…", () => Edit(entry, false));
            }
            else
            {
                Add("在标签页中全部打开", () => OpenGroupRequested?.Invoke(sections[index].Select(f => f.Path).ToArray()));
                Add("重命名分组…", () => Edit(entry, true));
            }
            menu.Items.Add(new ToolStripSeparator());
            var section = sections[index];
            int from = member ? section.IndexOf(entry) : index;
            int count = member ? section.Count : sections.Count;
            void Move(int to)
            {
                if (member) (section[from], section[to]) = (section[to], section[from]);
                else MoveSection(sections, from, to);
                Commit(sections);
            }
            Add(member ? "上移" : "向左移动", () => Move(from - 1), from > 0);
            Add(member ? "下移" : "向右移动", () => Move(from + 1), from + 1 < count);
            menu.Items.Add(new ToolStripSeparator());
            if (group) Add("取消分组，保留书签", () => RenameGroup(entry.Group!, null));
            else Add("移除书签", () => Remove(entry));
            Add("管理书签…", () => ManageRequested?.Invoke());
            menu.Show(point);
        });
    }

    internal void Edit(Favorite entry, bool group, IWin32Window? owner = null)
    {
        var names = favorites.Select(f => f.Group).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
        using var dialog = new BookmarkEditor(entry, group, names, favorites.Where(f => f != entry).Select(f => f.Path));
        if (dialog.ShowDialog(owner ?? FindForm()) != DialogResult.OK) return;
        if (group) RenameGroup(entry.Group!, dialog.LabelText);
        else UpdateBookmark(entry, dialog.LabelText, dialog.GroupName, dialog.Folder);
    }

    private void UpdateBookmark(Favorite entry, string name, string? group, string? folderPath = null)
    {
        var sections = Sections();
        int source = sections.FindIndex(s => s.Contains(entry));
        if (source < 0) return;
        var current = sections[source];
        var target = group is null ? null : sections.Find(s => Same(group, s[0].Group));
        var updated = entry with { Name = name, Group = target?[0].Group ?? group, Path = folderPath ?? entry.Path };
        if (target == current || (entry.Group is null && group is null)) current[current.IndexOf(entry)] = updated;
        else
        {
            current.Remove(entry);
            if (current.Count == 0) sections.RemoveAt(source);
            if (target is null) sections.Insert(current.Count == 0 ? source : source + 1, [updated]);
            else target.Add(updated);
        }
        Commit(sections);
    }

    private void RenameGroup(string group, string? name)
    {
        for (int i = 0; i < favorites.Count; i++)
            if (Same(favorites[i].Group, group)) favorites[i] = favorites[i] with { Group = name };
        RefreshItems();
        Changed?.Invoke();
    }

    internal void Remove(Favorite entry)
    {
        if (!favorites.Remove(entry)) return;
        RefreshItems();
        Changed?.Invoke();
        Notice?.Invoke("已移除书签");
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void MoveSection(List<List<Favorite>> sections, int from, int to)
    {
        var source = sections[from];
        sections.RemoveAt(from);
        sections.Insert(to, source);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        pressPoint = e.Location;
        var item = GetItemAt(pressPoint);
        pressed = e.Button == MouseButtons.Left && item is ToolStripButton ? Items.IndexOf(item) : -1;
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        pressed = -1;
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right && GetItemAt(e.Location) is null or ToolStripLabel)
        {
            var actions = CreatePopup();
            actions.Items.Add("管理书签…", null, (_, _) => ManageRequested?.Invoke());
            actions.Show(this, e.Location);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left || pressed < 0 || dragging >= 0) return;
        var size = SystemInformation.DragSize;
        if (Math.Abs(e.X - pressPoint.X) < size.Width && Math.Abs(e.Y - pressPoint.Y) < size.Height) return;
        dragging = pressed;
        pressed = -1;
        try { DoDragDrop(new DataObject(DragFormat, "move"), DragDropEffects.Move); }
        finally { dragging = -1; Mark(-1); }
    }

    private int Insertion(int screenX, out int pos)
    {
        int x = PointToClient(new Point(screenX, 0)).X;
        pos = Padding.Left;
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            if (item is not ToolStripButton || item.Placement != ToolStripItemPlacement.Main) break;
            if (x < item.Bounds.Left + item.Width / 2) return i;
            pos = item.Bounds.Right;
        }
        return favorites.Count == 0 ? 0 : Items.Count;
    }

    private void Mark(int x)
    {
        if (marker == x) return;
        marker = x;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (marker >= 0) e.Graphics.FillRectangle(SystemBrushes.Highlight, marker, 3, 2, Math.Max(1, Height - 6));
    }

    protected override void OnDragEnter(DragEventArgs drgevent) => OnDragOver(drgevent);
    protected override void OnDragLeave(EventArgs e) => Mark(-1);

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effect = DragDropEffects.None;
        if (dragging >= 0) e.Effect = e.AllowedEffect & DragDropEffects.Move;
        else if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            e.Effect = e.AllowedEffect.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffect & DragDropEffects.Copy;
        Insertion(e.X, out int x);
        Mark(e.Effect == DragDropEffects.None ? -1 : x);
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        Mark(-1);
        if (e.Effect == DragDropEffects.None) return;
        int index = Insertion(e.X, out _);
        if (dragging >= 0)
        {
            if (index > dragging) index--;
            if (dragging == index) return;
            var sections = Sections();
            if (dragging >= sections.Count || index >= sections.Count) return;
            MoveSection(sections, dragging, index);
            Commit(sections);
        }
        else if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) AddFolders(paths, index);
    }

    private void AddFolders(string[] paths, int index)
    {
        var sections = Sections();
        var seen = favorites.Select(f => Path.TrimEndingDirectorySeparator(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int added = 0;
        string? message = null;
        foreach (string path in paths)
        {
            if (favorites.Count + added >= Workspace.MaxFavorites) { message = "书签已满，请先移除一个。"; break; }
            if (!Path.IsPathFullyQualified(path) || !Workspace.ValidLocation(path) || !Directory.Exists(path))
            { message = "只能添加可访问的文件夹。"; continue; }
            string folderPath = Path.TrimEndingDirectorySeparator(path);
            if (!seen.Add(folderPath)) { message = "这个文件夹已在书签中。"; continue; }
            string name = Path.GetFileName(folderPath);
            if (name.Length == 0) name = folderPath;
            sections.Insert(index + added++, [new Favorite(folderPath, Favorite.Shorten(name))]);
        }
        if (added > 0) Commit(sections);
        Notice?.Invoke((added > 0 ? $"已添加 {added} 个书签。" : "") + message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { popup?.Dispose(); folder.Dispose(); }
        base.Dispose(disposing);
    }

    internal void SmokeTest(string scratch)
    {
        if (favorites.Count != 0) throw new InvalidOperationException("Run bookmark tests with an empty list.");
        string stateFile = Path.Combine(scratch, $"bookmarks-{Guid.NewGuid():N}.json");
        try
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            AddFolders([scratch, windows, Environment.SystemDirectory, scratch + Path.DirectorySeparatorChar, stateFile], 0);
            if (favorites.Count != 3 || favorites[0].Path != scratch)
                throw new InvalidOperationException("Bookmark drop accepted duplicates or invalid paths.");
            UpdateBookmark(favorites[0], "项目 & 资料", "开发");
            UpdateBookmark(favorites[2], "系统", "开发");
            var sections = Sections();
            if (sections.Count != 2 || sections[0].Count != 2)
                throw new InvalidOperationException("Bookmarks did not join the requested group.");
            MoveSection(sections, 0, 1);
            Commit(sections);
            RenameGroup("开发", "工作");
            if (favorites[0].Path != windows || favorites[1] != new Favorite(scratch, "项目 & 资料", "工作"))
                throw new InvalidOperationException("Reordering or renaming a group changed its members.");
            string? opened = null;
            string[] group = [];
            OpenRequested += (path, _) => opened = path;
            OpenGroupRequested += paths => group = paths;
            bool toggled = false;
            using var menu = new ContextMenuStrip();
            var book = new ToolStripMenuItem();
            menu.Items.Add(book);
            FillBookmarks(book, menu, scratch, () => toggled = true);
            book.DropDownItems[0].PerformClick();
            var section = book.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.HasDropDownItems);
            section.DropDownItems[0].PerformClick();
            section.DropDownItems[section.DropDownItems.Count - 1].PerformClick();
            if (!toggled || opened != scratch || !group.SequenceEqual([scratch, Environment.SystemDirectory]))
                throw new InvalidOperationException("The bookmarks menu did not use the current groups");
            var state = new Workspace([], 0, favorites.ToArray(), ShowBookmarks: false, ShowPreview: false,
                PreviewWidth: 430, NavigationWidth: 230);
            state.Save(stateFile);
            var (loaded, recovered) = Workspace.Read(stateFile);
            if (recovered || !favorites.SequenceEqual(loaded.Favorites) || loaded.ShowBookmarks || loaded.ShowPreview ||
                loaded.PreviewWidth != 430 || loaded.NavigationWidth != 230)
                throw new InvalidOperationException("Bookmark groups or pane settings were not saved.");
            UpdateBookmark(favorites[1], "临时", null);
            RenameGroup("工作", null);
            Remove(favorites[0]);
            if (favorites.Count != 2 || favorites.Any(f => f.Group != null) || favorites.All(f => f.Name != "临时"))
                throw new InvalidOperationException("Removing a group changed a bookmark.");
        }
        finally { File.Delete(stateFile); }
    }

    private sealed class BookmarkEditor : Form
    {
        private readonly TextBox folderPath = new() { Dock = DockStyle.Fill, AccessibleName = "文件夹路径" };
        public string Folder => Path.TrimEndingDirectorySeparator(folderPath.Text.Trim().Trim('"'));
        private readonly TextBox label = new() { Dock = DockStyle.Fill };
        private readonly ComboBox groupName = new()
        {
            Dock = DockStyle.Fill, MaxLength = Favorite.MaxGroupLength, AccessibleName = "分组"
        };
        public string LabelText => label.Text.Trim();
        public string? GroupName => string.IsNullOrWhiteSpace(groupName.Text) ? null : groupName.Text.Trim();

        public BookmarkEditor(Favorite entry, bool group, IEnumerable<string> names, IEnumerable<string> existing)
        {
            Text = group ? "重命名分组" : "编辑书签";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(group ? 400 : 520, group ? 110 : 218);
            var fields = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = group ? 2 : 5
            };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            label.AccessibleName = group ? "分组名" : "书签名称";
            label.MaxLength = group ? Favorite.MaxGroupLength : Favorite.MaxNameLength;
            label.Text = group ? entry.Group : entry.Name;
            fields.Controls.Add(new Label { Text = "名称", AutoSize = true, Margin = new Padding(3, 6, 0, 0) }, 0, 0);
            fields.Controls.Add(label, 1, 0);
            var groups = names.ToArray();
            if (!group)
            {
                fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
                fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
                fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
                fields.Controls.Add(new Label { Text = "位置", AutoSize = true, Margin = new Padding(3, 6, 0, 0) }, 0, 1);
                folderPath.Text = entry.Path;
                fields.Controls.Add(folderPath, 1, 1);
                fields.Controls.Add(new Label { Text = "分组", AutoSize = true, Margin = new Padding(3, 6, 0, 0) }, 0, 2);
                groupName.Items.AddRange(groups);
                groupName.Text = entry.Group ?? "";
                fields.Controls.Add(groupName, 1, 2);
                var help = new Label { AutoSize = true, Text = "输入名称可新建分组，留空可移回书签栏。", ForeColor = SystemColors.GrayText };
                fields.Controls.Add(help, 1, 3);
            }

            var save = new Button { Text = "保存", AutoSize = true };
            var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.AddRange([cancel, save]);
            fields.Controls.Add(buttons, 0, group ? 1 : 4);
            fields.SetColumnSpan(buttons, 2);
            Controls.Add(fields);
            AcceptButton = save;
            CancelButton = cancel;
            label.TextChanged += (_, _) => save.Enabled = LabelText.Length > 0;
            save.Click += (_, _) =>
            {
                if (!group && (!Workspace.ValidLocation(Folder) || existing.Any(f => Same(Path.TrimEndingDirectorySeparator(f), Folder))))
                {
                    MessageBox.Show(this, "请填写完整的文件夹路径，并检查是否已有相同位置的书签。", Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    folderPath.Focus();
                    return;
                }
                if (group && !Same(LabelText, entry.Group) && groups.Contains(LabelText, StringComparer.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, "已有同名分组，请换一个名称。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    label.Focus();
                    return;
                }
                DialogResult = DialogResult.OK;
            };
            ResumeLayout(true);
        }
    }
}
