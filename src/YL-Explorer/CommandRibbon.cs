namespace YLExplorer;

internal enum FileCommand
{
    Copy, Paste, Cut, CopyPaths, PasteLink, MoveTo, CopyTo, Delete, Rename, NewFolder, NewText,
    Open, Locate, Properties, SelectAll, ClearSelection, Invert, OpenTab, Share, ShareFolder, Zip,
    Extract, Shortcut, OpenWith, ShowTree, ShowPreview, ShowDetails, ExtraLarge, Large, Medium, Small,
    List, Details, Tiles, Content, Sort, Group, Checks, Bookmarks, Options
}

internal sealed class CommandRibbon : Panel
{
    private record Item(FileCommand Command, string Label, string Icon, string Group, string? Hint = null, int Rows = 1, string? AppKey = null);
    private readonly record struct Heading(string Text, int Left, int Right);
    private static readonly Color Blue = Color.FromArgb(0, 104, 183);
    private static Color Ink => AppTheme.Ink;
    private static Color Line => AppTheme.Line;
    private static Color Surface => AppTheme.Surface;
    private static Color Hover => AppTheme.Dark ? AppTheme.Hover : AppTheme.Selection;
    private readonly Button[] tabs;
    private readonly Button collapse, more;
    private readonly List<Heading> headings = [];
    private readonly List<ActionButton> buttons = [];
    private readonly ToolTip tips = new();
    private readonly Font iconFont = FluentIcons.Create(15);
    private readonly Font compactIcon = FluentIcons.Create(12);
    private readonly Font collapseIcon = FluentIcons.Create(9);
    private readonly Font smallFont = new("Microsoft YaHei UI", 8.25f);
    private ContextMenuStrip? overflow;
    private int activePage, firstHidden;
    private bool arranging;

    internal bool Collapsed { get; private set; }
    private const int HeaderHeight = 24, RowHeight = 20;
    internal int PreferredLogicalHeight => Collapsed ? HeaderHeight : HeaderHeight + 3 * RowHeight + 23;
    internal event Action<FileCommand, Control>? Invoked;
    internal event Action<Control>? FileMenu;
    internal event Action? Changed;

    private static readonly Item[][] pages = [
        [
            new(FileCommand.Copy, "复制", FluentIcons.Copy20, "剪贴板", "复制（Ctrl+C）"),
            new(FileCommand.Paste, "粘贴", FluentIcons.ClipboardPaste20, "剪贴板", "粘贴到当前文件夹（Ctrl+V）"),
            new(FileCommand.Cut, "剪切", FluentIcons.Cut16, "剪贴板", "剪切（Ctrl+X）", Rows: 3),
            new(FileCommand.CopyPaths, "复制路径", FluentIcons.Link16, "剪贴板", "复制所选项目的完整路径", AppKey: "Ctrl+Shift+C"),
            new(FileCommand.PasteLink, "粘贴快捷方式", FluentIcons.ArrowForward16, "剪贴板"),
            new(FileCommand.MoveTo, "移动到", FluentIcons.FolderArrowRight20, "整理", "选择目标文件夹并移动所选项目"),
            new(FileCommand.CopyTo, "复制到", FluentIcons.FolderMultiple20, "整理", "选择目标文件夹并复制所选项目"),
            new(FileCommand.Delete, "删除", FluentIcons.Delete20, "整理", "删除所选项目（Delete）"),
            new(FileCommand.Rename, "重命名", FluentIcons.Rename20, "整理", "重命名（F2）"),
            new(FileCommand.NewFolder, "新建文件夹", FluentIcons.FolderAdd20, "新建", "新建文件夹", AppKey: "Ctrl+Shift+N"),
            new(FileCommand.NewText, "文本文档", FluentIcons.DocumentAdd20, "新建", "新建文本文档"),
            new(FileCommand.Open, "打开", FluentIcons.Open16, "打开", "打开所选项目（Enter）", Rows: 3),
            new(FileCommand.OpenTab, "新标签打开", FluentIcons.TabAdd20, "打开", "在新标签打开选中的文件夹", AppKey: "Ctrl+Enter"),
            new(FileCommand.Locate, "所在位置", FluentIcons.FolderSearch16, "打开", "打开所在文件夹并选中该项目"),
            new(FileCommand.Properties, "属性", FluentIcons.Info20, "打开", "查看属性（Alt+Enter）"),
            new(FileCommand.SelectAll, "全选", FluentIcons.SelectAllOn16, "选择", "全选（Ctrl+A）", Rows: 3),
            new(FileCommand.ClearSelection, "全部取消", FluentIcons.SelectAllOff16, "选择"),
            new(FileCommand.Invert, "反选", FluentIcons.CheckboxIndeterminate16, "选择")
        ],
        [
            new(FileCommand.Share, "共享文件", FluentIcons.Share20, "共享", "选择一个或多个文件，打开 Windows 共享面板"),
            new(FileCommand.ShareFolder, "文件夹共享", FluentIcons.FolderPeople20, "共享", "打开 Windows 的文件夹共享设置"),
            new(FileCommand.CopyPaths, "复制路径", FluentIcons.Link16, "发送", "复制所选项目的完整路径"),
            new(FileCommand.Shortcut, "创建快捷方式", FluentIcons.ArrowForward16, "发送"),
            new(FileCommand.Zip, "压缩为 ZIP", FluentIcons.FolderZip20, "压缩文件", "选择保存位置并创建压缩文件"),
            new(FileCommand.Extract, "全部解压", FluentIcons.ArchiveArrowBack20, "压缩文件", "将 ZIP 文件解压到新文件夹"),
            new(FileCommand.OpenWith, "打开方式", FluentIcons.AppGeneric20, "打开", "选择打开文件的应用"),
            new(FileCommand.Properties, "属性", FluentIcons.Info20, "打开")
        ],
        [
            new(FileCommand.ShowTree, "导航窗格", FluentIcons.PanelLeft16, "窗格", "显示或隐藏导航窗格", AppKey: "Alt+N", Rows: 3),
            new(FileCommand.ShowPreview, "预览窗格", FluentIcons.PanelRight16, "窗格", "切换预览窗格", AppKey: "Alt+P"),
            new(FileCommand.ShowDetails, "详细信息窗格", FluentIcons.Info16, "窗格", "切换详细信息窗格", AppKey: "Alt+Shift+P"),
            new(FileCommand.ExtraLarge, "超大图标", FluentIcons.Square16, "布局", Rows: 3),
            new(FileCommand.Large, "大图标", FluentIcons.Grid16, "布局"),
            new(FileCommand.Medium, "中等图标", FluentIcons.Apps16, "布局"),
            new(FileCommand.Small, "小图标", FluentIcons.Table16, "布局", Rows: 3),
            new(FileCommand.List, "列表", FluentIcons.TextBulletListLtr16, "布局"),
            new(FileCommand.Details, "详细信息", FluentIcons.TableSimple16, "布局"),
            new(FileCommand.Tiles, "平铺", FluentIcons.AppsList20, "布局", Rows: 2),
            new(FileCommand.Content, "内容", FluentIcons.TextAlignLeft16, "布局"),
            new(FileCommand.Sort, "排序方式", FluentIcons.ArrowSort20, "当前视图"),
            new(FileCommand.Group, "分组依据", FluentIcons.Stack20, "当前视图"),
            new(FileCommand.Checks, "项目复选框", FluentIcons.CheckboxChecked16, "显示", Rows: 2),
            new(FileCommand.Bookmarks, "书签栏", FluentIcons.Star16, "显示", "切换书签栏"),
            new(FileCommand.Options, "选项", FluentIcons.Settings20, "显示", "打开 Windows 文件夹选项，可设置扩展名和隐藏项目")
        ]
    ];

    internal void ApplyTheme()
    {
        BackColor = Surface;
        foreach (var b in tabs.Skip(1).Append(collapse).Append(more))
        {
            b.BackColor = AppTheme.Paper;
            b.ForeColor = Ink;
            b.FlatAppearance.MouseOverBackColor = Hover;
            b.FlatAppearance.MouseDownBackColor = AppTheme.Dark ? AppTheme.Selection : Color.Empty;
        }
        PerformLayout();
        Invalidate(true);
    }

    internal CommandRibbon()
    {
        BackColor = Surface;
        Dock = DockStyle.Fill;
        AccessibleName = "功能区";
        DoubleBuffered = true;
        var file = Header("文件", "文件菜单（Alt+F）");
        file.BackColor = Blue;
        file.ForeColor = Color.White;
        file.FlatAppearance.MouseOverBackColor = Color.FromArgb(38, 121, 205);
        file.Click += (_, _) => FileMenu?.Invoke(file);
        tabs = [file, Header("主页", "主页（Alt+H）"), Header("共享", "共享（Alt+S）"), Header("查看", "查看（Alt+V）")];
        for (int i = 1; i < tabs.Length; i++)
        {
            int page = i - 1;
            long lastClick = 0;
            tabs[i].Click += (_, _) =>
            {
                var now = Environment.TickCount64;
                if (now - lastClick <= SystemInformation.DoubleClickTime && activePage == page)
                    SetCollapsed(true);
                else ShowPage(page);
                lastClick = now;
            };
        }
        collapse = Header(FluentIcons.ChevronUp12, "折叠功能区（Ctrl+F1）");
        collapse.Font = collapseIcon;
        collapse.ForeColor = NavigationButton.Ink;
        collapse.Click += (_, _) => SetCollapsed(!Collapsed);
        more = Header(FluentIcons.MoreHorizontal20, "更多命令");
        more.Font = iconFont;
        more.Click += (_, _) => ShowOverflow();
        Build();
    }

    internal void OpenFileMenu() => FileMenu?.Invoke(tabs[0]);

    private Button Header(string text, string help)
    {
        var button = new Button { FlatStyle = FlatStyle.Flat, ForeColor = Ink, BackColor = Color.White,
            Text = text, AccessibleName = help, Tag = help, Margin = Padding.Empty };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Hover;
        tips.SetToolTip(button, help);
        Controls.Add(button);
        return button;
    }

    private bool shortcutsEnabled = true;
    private string bookmarkKey = Preferences.Default.Hint(TabAction.ToggleBookmarks);

    internal void ApplyShortcuts(Preferences options)
    {
        bool enabled = options.ShortcutsEnabled;
        string key = options.Hint(TabAction.ToggleBookmarks);
        if (shortcutsEnabled == enabled && bookmarkKey == key) return;
        bookmarkKey = key;
        shortcutsEnabled = enabled;
        foreach (var tab in tabs)
            tips.SetToolTip(tab, tab.AccessibleName = enabled ? (string)tab.Tag! : tab.Text);
        UpdateCollapseHint();
        foreach (var button in buttons) UpdateHint(button);
    }

    private void UpdateHint(ActionButton button)
    {
        var item = button.Item;
        string? key = item.Command == FileCommand.Bookmarks ? bookmarkKey : item.AppKey;
        var suffix = shortcutsEnabled && !string.IsNullOrEmpty(key) ? $"（{key}）" : "";
        tips.SetToolTip(button, (item.Hint ?? item.Label) + suffix);
    }

    private void UpdateCollapseHint()
    {
        collapse.AccessibleName = (Collapsed ? "展开" : "折叠") + "功能区" + (shortcutsEnabled ? "（Ctrl+F1）" : "");
        tips.SetToolTip(collapse, collapse.AccessibleName);
    }

    internal void SetCollapsed(bool value)
    {
        Collapsed = value;
        collapse.Text = value ? FluentIcons.ChevronDown12 : FluentIcons.ChevronUp12;
        UpdateCollapseHint();
        PerformLayout();
        Changed?.Invoke();
    }

    internal void ShowPage(int page)
    {
        if (activePage != page)
        {
            activePage = page;
            Build();
        }
        SetCollapsed(false);
    }

    private void Build()
    {
        SuspendLayout();
        try
        {
            foreach (var b in buttons) { tips.SetToolTip(b, null); b.Dispose(); }
            buttons.Clear();
            int stackedUntil = 0;
            foreach (var item in pages[activePage])
            {
                if (item.Rows > 1) stackedUntil = buttons.Count + item.Rows;
                var button = new ActionButton(item, iconFont, compactIcon, buttons.Count < stackedUntil);
                button.Click += (_, _) => Invoked?.Invoke(item.Command, button);
                UpdateHint(button);
                buttons.Add(button);
                Controls.Add(button);
            }
        }
        finally { ResumeLayout(true); }
    }

    private int Px(int value) => (int)Math.Round(value * DeviceDpi / 96d);
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (arranging || more == null) return;
        arranging = true;
        try
        {
            int top = Px(HeaderHeight), w = Px(56), body = Px(RowHeight * 3);
            for (int i = 0; i < tabs.Length; i++)
            {
                tabs[i].Bounds = new Rectangle(i * w, 0, w, top - 1);
                if (i == 0) continue;
                bool selected = i == activePage + 1 && !Collapsed;
                tabs[i].BackColor = selected ? Surface : AppTheme.Paper;
                tabs[i].ForeColor = Ink;
            }
            collapse.Bounds = new Rectangle(Width - Px(32), 0, Px(32), top - 1);
            int left = Px(5), groupStart = left;
            string? group = null;
            headings.Clear();
            firstHidden = 0;
            // Each column is one full-size command or a stack of related commands.
            // Collapse whole columns into the menu so a partial stack never clips.
            for (int i = 0; !Collapsed && i < buttons.Count;)
            {
                var button = buttons[i];
                var item = button.Item;
                int count = item.Rows, width = Px(46);
                for (int row = 0; row < count; ++row)
                {
                    var text = buttons[i + row].Item.Label;
                    int label = TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                    width = Math.Max(width, label + Px(count > 1 ? 32 : 12));
                }
                int gap = group != null && item.Group != group ? Px(10) : 0;
                if (left + gap + width > Width - (i + count == buttons.Count ? Px(4) : Px(42))) break;
                if (gap > 0)
                {
                    headings.Add(new Heading(group!, groupStart, left));
                    left += gap;
                    groupStart = left;
                }
                group = item.Group;
                for (int row = 0; row < count; ++row)
                {
                    var current = buttons[i + row];
                    int y = top + Px(3 + row * RowHeight);
                    current.Bounds = new Rectangle(left, y, width, count > 1 ? Px(RowHeight) : body);
                    current.Show();
                }
                i += count;
                firstHidden = i;
                left += width;
            }
            for (int i = firstHidden; i < buttons.Count; ++i) buttons[i].Hide();
            if (group != null) headings.Add(new Heading(group, groupStart, left));
            more.Visible = !Collapsed && firstHidden < buttons.Count;
            more.Bounds = new Rectangle(Width - Px(40), top + Px(3), Px(36), body);
            Invalidate();
        }
        finally { arranging = false; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int top = Px(HeaderHeight);
        using var paper = new SolidBrush(AppTheme.Paper);
        g.FillRectangle(paper, 0, 0, Width, top);
        using var line = new Pen(Line);
        g.DrawLine(line, 0, top - 1, Width, top - 1);
        if (Collapsed) return;
        var tab = tabs[activePage + 1];
        using var active = new Pen(Surface);
        g.DrawLine(active, tab.Left, top - 1, tab.Right - 1, top - 1);
        g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        foreach (var h in headings)
        {
            if (h.Left > Px(5)) g.DrawLine(line, h.Left - Px(5), top + Px(6), h.Left - Px(5), Height - Px(5));
            TextRenderer.DrawText(g, h.Text, smallFont, new Rectangle(h.Left, Height - Px(21), h.Right - h.Left, Px(20)),
                AppTheme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }
    }

    internal void UpdateButtons(Func<FileCommand, bool> available, Func<FileCommand, bool> selected)
    {
        foreach (var button in buttons)
        {
            button.Enabled = available(button.Item.Command);
            button.SetChecked(selected(button.Item.Command));
        }
    }

    private void ShowOverflow()
    {
        overflow?.Dispose();
        overflow = new ContextMenuStrip();
        string? group = null;
        foreach (var button in buttons.Skip(firstHidden))
        {
            var item = button.Item;
            if (group != null && group != item.Group) overflow.Items.Add(new ToolStripSeparator());
            group = item.Group;
            var command = new ToolStripMenuItem(item.Label) { Enabled = button.Enabled, Checked = button.Checked };
            command.Click += (_, _) => Invoked?.Invoke(item.Command, more);
            overflow.Items.Add(command);
        }
        overflow.Show(more, new Point(more.Width, more.Height), ToolStripDropDownDirection.BelowLeft);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { tips.Dispose(); overflow?.Dispose(); iconFont.Dispose(); compactIcon.Dispose(); collapseIcon.Dispose(); smallFont.Dispose(); }
        base.Dispose(disposing);
    }

    private sealed class ActionButton : Button
    {
        internal Item Item { get; }
        internal bool Checked { get; private set; }
        private readonly Font icon;
        private readonly bool compact;
        private bool hovered;
        internal ActionButton(Item item, Font iconFont, Font small, bool compact)
        {
            Item = item;
            this.compact = compact;
            icon = compact ? small : iconFont;
            Text = AccessibleName = item.Label;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            DoubleBuffered = true;
        }

        internal void SetChecked(bool value)
        {
            if (Checked == value) return;
            Checked = value;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            bool hot = hovered && Enabled;
            bool pressed = hot && MouseButtons == MouseButtons.Left;
            var background = pressed && !AppTheme.Dark ? AppTheme.Hover
                : Checked || pressed ? AppTheme.Selection : hot ? Hover : Surface;
            e.Graphics.Clear(background);
            var color = !Enabled ? Color.FromArgb(144, 150, 158)
                : Item.Command == FileCommand.Delete ? (AppTheme.Dark ? Color.Salmon : Color.FromArgb(190, 48, 48))
                : Checked || hot ? AppTheme.Accent : NavigationButton.Ink;
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            int upper = Height * 3 / 5, pad = LogicalToDeviceUnits(24);
            var picture = compact ? new Rectangle(0, 0, pad, Height) : new Rectangle(0, 0, Width, upper);
            var label = compact ? new Rectangle(pad, 0, Width - pad, Height) : new Rectangle(0, upper - 1, Width, Height - upper);
            TextRenderer.DrawText(e.Graphics, Item.Icon, icon, picture, color, flags);
            if (compact) flags &= ~TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(e.Graphics, Item.Label, Font, label, Enabled ? Ink : Color.FromArgb(128, 133, 139), flags);
            if (Checked) ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Color.FromArgb(155, 198, 247), ButtonBorderStyle.Solid);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -2, -2));
        }
    }
}
