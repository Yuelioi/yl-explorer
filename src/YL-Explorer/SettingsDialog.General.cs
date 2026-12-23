namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private readonly TextBox customPath = new() { ForeColor = Ink, BackColor = Canvas, AccessibleName = "自定义起始文件夹",
        BorderStyle = BorderStyle.None, Anchor = Across };
    private RadioButton customHome = null!;
    private readonly string originalHome;
    private string? newDirectory;

    private void GeneralPage()
    {
        string[] locations = [ExplorerPane.ThisPc, Preferences.QuickAccess,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)];
        int which = Array.FindIndex(locations, p => string.Equals(p, options.Home, StringComparison.OrdinalIgnoreCase));
        Group("启动");
        string draft = which < 0 ? options.Home : "";
        customHome = OptionsRow("起始位置", ["此电脑", "快速访问", "桌面", "文档", "自定义"], which < 0 ? 4 : which, UpdatePath)[^1];
        var row = Row();
        customPath.SetBounds(28, 18, row.Width - 164, 22);
        row.Controls.Add(customPath);
        row.Paint += (_, e) =>
        {
            int P(int n) => row.LogicalToDeviceUnits(n);
            var bounds = new Rectangle(P(18), P(10), row.Width - P(144), P(33));
            var corner = new Size(P(10), P(10));
            using var fill = new SolidBrush(Canvas);
            using var edge = new Pen(customPath.Focused ? Primary : Edge);
            e.Graphics.FillRoundedRectangle(fill, bounds, corner);
            e.Graphics.DrawRoundedRectangle(edge, bounds, corner);
        };
        customPath.GotFocus += (_, _) => row.Invalidate();
        customPath.LostFocus += (_, _) => row.Invalidate();
        customPath.TextChanged += (_, _) => { if (!customPath.ReadOnly) draft = customPath.Text; };
        ActionButton(row, "浏览…", row.Width - 112, 10, 94, () =>
        {
            using var dialog = new FolderBrowserDialog { Description = "选择起始位置", UseDescriptionForTitle = true,
                InitialDirectory = Directory.Exists(customPath.Text) ? customPath.Text : "" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            customHome.Checked = true;
            customPath.Text = dialog.SelectedPath;
        });
        void UpdatePath(int index)
        {
            if (index < 4) options = options with { Home = locations[index] };
            customPath.ReadOnly = index != 4;
            customPath.PlaceholderText = customPath.ReadOnly ? "点击「浏览」选择其他文件夹" : "请输入完整文件夹路径";
            customPath.Text = index switch { 4 => draft, 2 or 3 => options.Home, _ => "" };
        }
        UpdatePath(which < 0 ? 4 : which);
        Toggle("启动时恢复窗口和标签", view.Restore, value => view = view with { Restore = value },
            "没有可恢复的标签时打开起始位置。接管 Win+E 后也会打开这里。");
        Group("应用主题");
        Themes();
        Group("功能区与窗格");
        Toggle("折叠功能区", view.Collapse, v => view = view with { Collapse = v });
        OptionsRow("右侧窗格", ["关闭", "预览", "详细信息"], view.Preview ? 1 : view.Details ? 2 : 0,
            i => view = view with { Preview = i == 1, Details = i == 2 });
        ProfileDirectory();
        Group("系统托盘");
        Toggle("最小化到托盘", options.MinimizeToTray, v => options = options with { MinimizeToTray = v },
            "从任务栏隐藏窗口。单击托盘图标恢复，右键可选择窗口。");
        Toggle("关闭到托盘", options.CloseToTray, v => options = options with { CloseToTray = v },
            "点击右上角 × 保留标签并隐藏窗口。要退出，请右键托盘图标。");
        Toggle("启动时最小化到托盘", options.StartInTray, v => options = options with { StartInTray = v },
            "直接启动时隐藏窗口。用 Win+E 或打开文件夹时仍会显示窗口。");
    }

    private void ProfileDirectory()
    {
        Group("配置目录");
        string current = Path.GetDirectoryName(directory)!;
        var row = Row(86);
        var path = Caption(row, current, 18, 6, row.Width - 150, 30, bold);
        path.AutoEllipsis = true;
        path.Anchor = Across;
        tips.SetToolTip(path, current);
        var detail = Caption(row, "选择空文件夹。保存时复制标签、书签、设置和外部工具配置，保留原目录。",
            18, 36, row.Width - 150, 45, color: Muted);
        detail.Anchor = Across;
        var choose = ActionButton(row, "更改…", row.Width - 112, 26, 94, null);
        choose.Click += (_, _) =>
        {
            if (newDirectory == null)
            {
                using var dialog = new FolderBrowserDialog { Description = "选择存放配置的空文件夹", UseDescriptionForTitle = true };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                newDirectory = dialog.SelectedPath;
            }
            else newDirectory = null;
            choose.Text = choose.AccessibleName = newDirectory == null ? "更改…" : "撤销更改";
            path.Text = newDirectory ?? current;
            tips.SetToolTip(path, path.Text);
        };
        var help = Row(54);
        Caption(help, "系统盘还原后，先退出所有窗口，再双击配置目录里的「启动 YL-Explorer」快捷方式。",
            18, 0, help.Width - 36, help.Height, color: Muted).Anchor = Across;
    }

    private bool Commit()
    {
        if (customHome.Checked)
        {
            string input = customPath.Text.Trim().Trim('"');
            if (input != originalHome && (!Path.IsPathFullyQualified(input) || !Directory.Exists(input)))
            {
                navigation.SelectedIndex = (int)SettingsPage.General;
                MessageBox.Show(this, "请选择一个可以访问的文件夹，或输入完整路径。", "无法保存起始位置",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                customPath.Focus();
                customPath.SelectAll();
                return false;
            }
            options = options with { Home = input };
        }
        try
        {
            if (!options.IsValid() || !KeyMap.Valid(options)) throw new IOException("请检查起始位置和快捷键。");
            save(options, view, newDirectory);
            DialogResult = DialogResult.OK;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException or
            Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            MessageBox.Show(this, "请检查文件夹权限和可用空间，再重试。\n" + e.Message, "设置未保存",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void TabPage()
    {
        Group("标签栏位置");
        PreviewOptions("标签栏位置", ["顶部（横向）", "左侧（竖向）"], view.TabsOnLeft ? 1 : 0,
            i => view = view with { TabsOnLeft = i == 1 }, Preview.Tabs);
        Group("显示与切换");
        int[] sizes = [144, 196, 260];
        OptionsRow("横排标签最大宽度", ["紧凑", "标准", "宽松"], Array.IndexOf(sizes, options.TabWidth),
            i => options = options with { TabWidth = sizes[i] });
        int[] limits = [8, 12, 20, 0];
        OptionsRow("标签搜索结果", ["8 项", "12 项", "20 项", "到窗口底部"], Array.IndexOf(limits, options.TabSearchRows),
            i => options = options with { TabSearchRows = limits[i] });
        Toggle("滚动鼠标滚轮切换标签", options.WheelSwitch, v => options = options with { WheelSwitch = v });
        Group("打开");
        OptionsRow("新标签打开", ["起始位置", "当前文件夹", "此电脑", "桌面"], (int)options.NewTab,
            i => options = options with { NewTab = (NewTabLocation)i });
        OptionsRow("新标签插入位置", ["标签栏末尾", "当前标签右侧"], options.PlaceNext ? 1 : 0,
            i => options = options with { PlaceNext = i == 1 });
        Toggle("中键单击文件夹时在新标签打开", options.MiddleOpen, v => options = options with { MiddleOpen = v });
        Toggle("外部打开相同目录时切换到已有标签", options.ReuseExternal, v => options = options with { ReuseExternal = v },
            "从系统或其他程序打开文件夹时生效。手动复制标签仍会新建一页。");
        Group("关闭");
        OptionsRow("关闭最后一个标签时", ["关闭当前窗口", "回到起始位置"], (int)options.LastTab,
            i => options = options with { LastTab = (LastTabAction)i });
        Toggle("关闭含多个标签的窗口前询问", options.ConfirmClose, value => options = options with { ConfirmClose = value });
        Toggle("中键单击关闭标签", options.MiddleClose, v => options = options with { MiddleClose = v });
        Toggle("双击关闭标签", options.DoubleClose, v => options = options with { DoubleClose = v });
    }

    private CheckBox showNavigation = null!;
    private Label bookmarkHint = null!;

    private void BookmarksPage(Action manage)
    {
        Toggle("显示书签栏", view.Bookmarks, visible =>
        {
            view = view with { Bookmarks = visible };
            if (visible && view.BookmarksOnLeft) showNavigation.Checked = true;
            UpdateBookmarkHint();
        });
        Toggle("在新标签页中打开书签", options.OpenBookmarksInNewTab,
            value => options = options with { OpenBookmarksInNewTab = value },
            "单击书签时保留当前标签页。此设置对所有窗口生效。");
        Group("书签栏位置");
        PreviewOptions("书签栏位置", ["顶部", "左侧"], view.BookmarksOnLeft ? 1 : 0, i =>
        {
            view = view with { BookmarksOnLeft = i == 1 };
            if (view.Bookmarks && view.BookmarksOnLeft) showNavigation.Checked = true;
            UpdateBookmarkHint();
        }, Preview.Bookmarks);
        bookmarkHint = Caption(stack, "", Gap, y, Body - 2 * Gap, 42, color: Muted);
        bookmarkHint.Anchor = Across;
        y += bookmarkHint.Height;
        UpdateBookmarkHint();

        var row = Row(72);
        Caption(row, "整理与备份", 18, 7, row.Width - 166, 28, bold).Anchor = Across;
        Caption(row, "管理分组和书签，导入或导出 JSON、HTML、XML 文件。", 18, 31, row.Width - 166, 33,
            color: Muted).Anchor = Across;
        ActionButton(row, "管理书签…", row.Width - 130, 19, 112, manage);
    }

    private void UpdateBookmarkHint()
    {
        bookmarkHint.Text = !view.Bookmarks ? "已隐藏书签栏。重新显示时会使用上面选中的位置。" :
            !view.BookmarksOnLeft ? "书签显示在窗口顶部。拖入文件夹或标签页即可收藏。" :
            view.Tree ? "书签显示在左侧导航窗格顶部，和文件夹树一起滚动。" :
            "导航窗格已隐藏。请在「导航」里开启「显示导航窗格」以查看左侧书签。";
    }

    private void NavigationPage()
    {
        Group("左侧导航");
        showNavigation = Toggle("显示导航窗格", view.Tree, v =>
        {
            view = view with { Tree = v };
            UpdateBookmarkHint();
        }, "隐藏时一并收起左侧书签，保留竖向标签栏。");
        Toggle("自动定位当前文件夹", options.FollowFolder, v => options = options with { FollowFolder = v },
            "在左侧选中当前文件夹。若打开目录时卡顿，可关闭此项。");
        var expand = Toggle("启动时展开「此电脑」", options.ExpandComputer, v => options = options with { ExpandComputer = v });
        NavigationItems(expand);
        Group("文件列表");
        Toggle("双击空白处返回上一级", options.BlankUp, v => options = options with { BlankUp = v });
    }

    private void NavigationItems(CheckBox expand)
    {
        Group("侧栏显示项目");
        const int gridHeight = 4 * 30;
        var row = Row(gridHeight + 49);
        var grid = new TableLayoutPanel
        {
            Bounds = new(18, 6, row.Width - 36, gridHeight), Anchor = Across,
            ColumnCount = 3, RowCount = 4, TabStop = false
        };
        for (int i = 0; i < grid.ColumnCount; i++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / grid.ColumnCount));
        for (int i = 0; i < grid.RowCount; i++)
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / grid.RowCount));
        row.Controls.Add(grid);
        Caption(row, "只调整顶层入口，保留快速访问中固定的文件夹。", 18, grid.Bottom, row.Width - 154, 33, color: Muted).Anchor = Across;
        ActionButton(row, "全部显示", row.Width - 113, grid.Bottom, 95, () =>
        {
            foreach (CheckBox check in grid.Controls) check.Checked = true;
        });
        void Add(NavigationItem item, string label)
        {
            var check = new NavigationCheck
            {
                Text = label, AccessibleName = label, Dock = DockStyle.Fill, Margin = Padding.Empty,
                Cursor = Cursors.Hand, Checked = !options.HiddenNavigationItems.HasFlag(item)
            };
            check.CheckedChanged += (_, _) =>
            {
                var hidden = options.HiddenNavigationItems;
                options = options with { HiddenNavigationItems = check.Checked ? hidden & ~item : hidden | item };
                if (item == NavigationItem.Computer) expand.Enabled = check.Checked;
            };
            grid.Controls.Add(check);
        }
        Add(NavigationItem.QuickAccess, "快速访问");
        Add(NavigationItem.OneDrive, "OneDrive");
        Add(NavigationItem.User, "用户文件夹");
        Add(NavigationItem.Computer, "此电脑");
        Add(NavigationItem.Libraries, "库");
        Add(NavigationItem.Network, "网络");
        Add(NavigationItem.ControlPanel, "控制面板");
        Add(NavigationItem.Linux, "Linux");
        Add(NavigationItem.RecycleBin, "回收站");
        Add(NavigationItem.DesktopFolders, "桌面上的文件夹");
        expand.Enabled = !options.HiddenNavigationItems.HasFlag(NavigationItem.Computer);
    }

    private sealed class NavigationCheck : CheckBox
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            int P(int size) => LogicalToDeviceUnits(size);
            int side = P(16), y = (Height - side) / 2;
            var box = new Rectangle(0, y, side, side);
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Checked)
            {
                using var fill = new SolidBrush(Primary);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillRoundedRectangle(fill, box, new Size(P(3), P(3)));
                using var tick = new Pen(OnPrimary, P(2));
                g.DrawLines(tick, new Point[] { new(P(3), y + P(8)), new(P(7), y + P(12)), new(P(13), y + P(4)) });
            }
            else ControlPaint.DrawBorder(g, box, Muted, ButtonBorderStyle.Solid);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(P(22), 0, Width - P(22), Height), Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }
}
