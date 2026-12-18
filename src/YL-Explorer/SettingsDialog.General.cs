namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private readonly TextBox customPath = new() { ForeColor = Ink, BackColor = Canvas, AccessibleName = "自定义起始文件夹", Anchor = Across };
    private ComboBox home = null!;
    private readonly string originalHome;

    private void GeneralPage()
    {
        string[] locations = [ExplorerPane.ThisPc, Preferences.QuickAccess,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)];
        int which = Array.FindIndex(locations, p => string.Equals(p, options.Home, StringComparison.OrdinalIgnoreCase));
        Group("启动");
        home = Choice("起始位置", ["此电脑", "快速访问", "桌面", "文档", "自定义文件夹"], which < 0 ? 4 : which, index =>
        {
            if (index < 4) options = options with { Home = locations[index] };
        });
        var row = Row();
        customPath.SetBounds(18, 14, row.Width - 144, 27);
        row.Controls.Add(customPath);
        string draft = which < 0 ? options.Home : "";
        customPath.TextChanged += (_, _) => { if (!customPath.ReadOnly) draft = customPath.Text; };
        ActionButton(row, "浏览…", row.Width - 112, 10, 94, () =>
        {
            using var dialog = new FolderBrowserDialog { Description = "选择起始位置", UseDescriptionForTitle = true,
                InitialDirectory = Directory.Exists(customPath.Text) ? customPath.Text : "" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            home.SelectedIndex = 4;
            customPath.Text = dialog.SelectedPath;
        });
        void UpdatePath()
        {
            customPath.ReadOnly = home.SelectedIndex != 4;
            customPath.PlaceholderText = customPath.ReadOnly ? "点击浏览可选择其他文件夹" : "请输入完整文件夹路径";
            customPath.Text = home.SelectedIndex switch { 4 => draft, 2 or 3 => options.Home, _ => "" };
        }
        home.SelectedIndexChanged += (_, _) => UpdatePath();
        UpdatePath();
        Toggle("启动时恢复窗口和标签", view.Restore, value => view = view with { Restore = value },
            "没有可恢复的标签时打开起始位置。接管 Win+E 后也会打开这里。");
        Group("关闭");
        Choice("关闭最后一个标签时", ["关闭当前窗口", "回到起始位置"], (int)options.LastTab,
            i => options = options with { LastTab = (LastTabAction)i });
        Toggle("关闭含多个标签的窗口前询问", options.ConfirmClose, value => options = options with { ConfirmClose = value });
    }

    private bool Commit()
    {
        if (home.SelectedIndex == 4)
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
            save(options, view);
            DialogResult = DialogResult.OK;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show(this, "请检查文件夹权限和可用空间，再重试。\n" + e.Message, "设置未保存",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void TabPage()
    {
        Group("打开");
        Choice("新标签打开", ["起始位置", "当前文件夹", "此电脑", "桌面"], (int)options.NewTab,
            i => options = options with { NewTab = (NewTabLocation)i });
        Choice("新标签插入位置", ["标签栏末尾", "当前标签右侧"], options.PlaceNext ? 1 : 0,
            i => options = options with { PlaceNext = i == 1 });
        Toggle("外部打开相同目录时切换到已有标签", options.ReuseExternal, v => options = options with { ReuseExternal = v },
            "从系统或其他程序打开文件夹时生效。手动复制标签仍会新建一页。");
        Group("标签栏操作");
        Toggle("中键单击关闭标签", options.MiddleClose, v => options = options with { MiddleClose = v });
        Toggle("双击关闭标签", options.DoubleClose, v => options = options with { DoubleClose = v });
        Toggle("滚动鼠标滚轮切换标签", options.WheelSwitch, v => options = options with { WheelSwitch = v });
    }

    private void AppearancePage()
    {
        Group("主题与标签栏");
        Choice("应用主题", ["浅色", "深色", "跟随系统"], (int)options.Theme, i => options = options with { Theme = (BarTheme)i });
        int[] sizes = [144, 196, 260];
        Choice("标签最大宽度", ["紧凑", "标准", "宽松"], Array.IndexOf(sizes, options.TabWidth),
            i => options = options with { TabWidth = sizes[i] });
        Group("当前窗口");
        Toggle("显示书签栏", view.Bookmarks, v => view = view with { Bookmarks = v });
        Toggle("折叠功能区", view.Collapse, v => view = view with { Collapse = v });
        Choice("右侧窗格", ["关闭", "预览", "详细信息"], view.Preview ? 1 : view.Details ? 2 : 0,
            i => view = view with { Preview = i == 1, Details = i == 2 });
    }

    private void NavigationPage()
    {
        Group("左侧导航");
        Toggle("显示导航窗格", view.Tree, v => view = view with { Tree = v });
        Toggle("自动定位当前文件夹", options.FollowFolder, v => options = options with { FollowFolder = v },
            "切换标签或打开目录时，在左侧同步选中位置。");
        Toggle("启动时展开「此电脑」", options.ExpandComputer, v => options = options with { ExpandComputer = v });
        Group("文件列表");
        Toggle("中键单击文件夹时在新标签打开", options.MiddleOpen, v => options = options with { MiddleOpen = v });
        Toggle("双击空白处返回上一级", options.BlankUp, v => options = options with { BlankUp = v });
    }
}
