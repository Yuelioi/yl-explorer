using System.Diagnostics;
using System.Runtime.InteropServices;

namespace YueliExplorer;

internal sealed class ExplorerWindow : Form, IMessageFilter
{
    private sealed class FolderTab(string location, bool pinned, bool expand)
    {
        public string Location = location, Name = InitialName(location);
        public bool Pinned = pinned, Expand = expand;
        public ExplorerPane? Pane;
    }

    private readonly List<FolderTab> tabs = [];
    private readonly Stack<SavedTab> closed = new();
    private readonly List<Favorite> favorites = [];
    private readonly TabStrip strip = new();
    private readonly FlowLayoutPanel sidebar = new() { Dock = DockStyle.Left, FlowDirection = FlowDirection.TopDown,
        WrapContents = false, AutoScroll = true, BackColor = Color.FromArgb(242, 246, 252), Padding = new Padding(10, 12, 8, 8) };
    private readonly List<(Button Button, string Path)> places = [];
    private readonly Panel content = new() { Dock = DockStyle.Fill, BackColor = Color.White };
    private readonly TextBox address = new() { Dock = DockStyle.Fill, Margin = new Padding(5, 7, 5, 5), AccessibleName = "地址" };
    private readonly ToolStripStatusLabel status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolTip tips = new();
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 650 };
    private readonly Button star;
    private ContextMenuStrip? popup;
    private int selected = -1;
    private readonly bool smoke;
    private readonly string? workspacePath;
    private bool restoreTabs = true, started, closing, startupCreating;
    private FolderTab? Current => selected >= 0 && selected < tabs.Count ? tabs[selected] : null;
    private ExplorerPane? Active => Current?.Pane;

    public ExplorerWindow(string[] locations, bool smoke, bool shellLaunch, string? workspacePath = null)
    {
        this.smoke = smoke;
        this.workspacePath = workspacePath ?? (smoke ? null : Workspace.DefaultPath);
        Text = "月离文件管理器";
        Font = new Font("Microsoft YaHei UI", 9F);
        ClientSize = new Size(1130, 710);
        MinimumSize = new Size(590, 390);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }
        if (smoke) { ShowInTaskbar = false; Opacity = 0; }
        strip.SelectTab += Select;
        strip.CloseTab += CloseTabAt;
        strip.NewTab += () => OpenTab(ExplorerPane.ThisPc);
        strip.MoveTab += MoveTab;
        strip.TabMenu += ShowTabMenu;

        var bar = new TableLayoutPanel {
            Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 7, Padding = new Padding(6, 2, 6, 2),
            BackColor = Color.FromArgb(248, 250, 253)
        };
        for (int i = 0; i < 3; i++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 37));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 35));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 63));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 43));
        AddButton(bar, 0, "←", "后退（Alt+←）", () => Active?.NavigateHistory(ExplorerPane.Back));
        AddButton(bar, 1, "→", "前进（Alt+→）", () => Active?.NavigateHistory(ExplorerPane.Forward));
        AddButton(bar, 2, "↑", "上一级（Alt+↑）", () => Active?.NavigateHistory(ExplorerPane.ParentFolder));
        bar.Controls.Add(address, 3, 0);
        star = AddButton(bar, 4, "☆", "收藏当前文件夹（Ctrl+D）", ToggleFavorite);
        AddButton(bar, 5, "收藏", "打开收藏", ShowFavorites);
        AddButton(bar, 6, "⋯", "工具与设置", ShowTools);

        address.Enter += (_, _) => address.SelectAll();
        address.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                NavigateAddress();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                SyncAddress();
            }
        };

        var footer = new StatusStrip { SizingGrip = false, BackColor = Color.FromArgb(248, 250, 253), Dock = DockStyle.Fill };
        footer.Items.Add(status);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        var body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        sidebar.Width = (int)(174 * DeviceDpi / 96f);
        BuildPlaces();
        body.Controls.Add(content);
        body.Controls.Add(sidebar);
        body.Resize += (_, _) => sidebar.Visible = body.ClientSize.Width > 640 * DeviceDpi / 96f;
        foreach (var control in new Control[] { strip, bar, body, footer })
        {
            control.Margin = Padding.Empty;
            layout.Controls.Add(control, 0, layout.Controls.Count);
        }
        Controls.Add(layout);

        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Persist(); };
        Shown += (_, _) =>
        {
            if (smoke) return;
            Restore(locations, shellLaunch);
        };
    }

    protected override bool ShowWithoutActivation => smoke;

    private Button AddButton(TableLayoutPanel bar, int column, string text, string label, Action click)
    {
        var button = new Button { Text = text, Dock = DockStyle.Fill, Margin = new Padding(2), AccessibleName = label,
            FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(24, 46, 76), UseMnemonic = false };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(226, 237, 251);
        button.Click += (_, _) => click();
        tips.SetToolTip(button, label);
        bar.Controls.Add(button, column, 0);
        return button;
    }

    private void Restore(string[] args, bool shellLaunch)
    {
        var (saved, recovered) = workspacePath is null ? (Workspace.Empty, false) : Workspace.Read(workspacePath);
        restoreTabs = saved.RestoreTabs;
        favorites.AddRange(saved.Favorites);
        startupCreating = true;
        try
        {
            if (saved.RestoreTabs)
                foreach (var t in saved.Tabs)
                    tabs.Add(new FolderTab(t.Path, t.Pinned, false));
            if (tabs.Count > 0)
                selected = Math.Clamp(saved.Selected, 0, tabs.Count - 1);
            foreach (var path in args.Take(Workspace.MaxTabs))
                AddExternal(path, !shellLaunch);
            if (tabs.Count == 0) tabs.Add(new FolderTab(ExplorerPane.ThisPc, false, false));
        }
        finally { startupCreating = false; }
        started = true;
        Select(Math.Max(0, selected));
        if (recovered) status.Text = "已尝试从备份恢复上次的标签和收藏。";
    }

    internal void AcceptLaunch(string? path)
    {
        if (closing) return;
        if (path != null) AddExternal(path, expandVariables: false);
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void AddExternal(string path, bool expandVariables)
    {
        int existing = tabs.FindIndex(t => Same(t.Location, path));
        if (existing >= 0) Select(existing);
        else OpenTab(path, expandVariables);
    }

    private ExplorerPane? OpenTab(string initialLocation, bool expandVariables = true, bool pinned = false)
    {
        if (tabs.Count >= Workspace.MaxTabs)
        {
            status.Text = $"已打开 {Workspace.MaxTabs} 个标签，请先关闭一个。";
            return null;
        }
        var model = new FolderTab(initialLocation, pinned, expandVariables);
        tabs.Add(model);
        Select(tabs.Count - 1);
        return model.Pane;
    }

    private void Select(int index)
    {
        if (index < 0 || index >= tabs.Count) return;
        var old = Active;
        selected = index;
        if (startupCreating) return;
        if (old != null && old != Active) old.Hide();
        status.Text = "";
        SyncAddress();
        var tab = tabs[index];
        if (tab.Pane is null)
        {
            var pane = new ExplorerPane { Dock = DockStyle.Fill };
            tab.Pane = pane;
            pane.FolderChanged += () =>
            {
                if (pane.FolderPath != null) tab.Location = pane.FolderPath;
                tab.Name = pane.DisplayName;
                if (Current == tab) { status.Text = ""; SyncAddress(); }
                RedrawTabs(); QueueSave();
            };
            pane.NavigationFailed += error => { if (Current == tab) status.Text = error; };
            content.Controls.Add(pane);
            pane.Show();
            pane.BringToFront();
            pane.Navigate(tab.Location, tab.Expand);
            tab.Expand = false;
        }
        else { tab.Pane.Show(); tab.Pane.BringToFront(); }
        RedrawTabs(); QueueSave();
    }

    private void CloseTab() => CloseTabAt(selected);

    private void CloseTabAt(int index)
    {
        if (index < 0 || index >= tabs.Count) return;
        var old = tabs[index];
        if (old.Pinned) { status.Text = "请先取消固定，再关闭这个标签。"; return; }
        if (tabs.Count == 1) { Close(); return; }
        var active = Current;
        if (Workspace.ValidLocation(old.Location))
        {
            if (closed.Count >= Workspace.MaxTabs) TrimClosed();
            closed.Push(new SavedTab(old.Location, false));
        }
        tabs.RemoveAt(index);
        old.Pane?.Dispose();
        selected = -1;
        Select(active == old ? Math.Min(index, tabs.Count - 1) : tabs.IndexOf(active!));
    }

    private void TrimClosed()
    {
        var keep = closed.Take(Workspace.MaxTabs - 1).Reverse().ToArray();
        closed.Clear();
        foreach (var state in keep) closed.Push(state);
    }

    private void Reopen()
    {
        if (closed.Count == 0 || tabs.Count >= Workspace.MaxTabs) return;
        var tab = closed.Pop();
        OpenTab(tab.Path, false, tab.Pinned);
    }

    private void MoveTab(int from, int to)
    {
        if (from < 0 || to < 0 || from >= tabs.Count || to >= tabs.Count || from == to) return;
        var active = Current;
        var tab = tabs[from];
        tabs.RemoveAt(from);
        tabs.Insert(to, tab);
        selected = tabs.IndexOf(active!);
        RedrawTabs(); QueueSave();
    }

    private void RedrawTabs() => strip.RefreshTabs(tabs.Select(t => (t.Name, t.Location, t.Pinned)), selected);

    private void SyncAddress()
    {
        address.Text = Current is null ? "" : Current.Location.StartsWith("::{", StringComparison.Ordinal) ?
            Current.Name : Current.Location;
        foreach (var place in places)
            place.Button.BackColor = Current is not null && Same(Current.Location, place.Path) ?
                Color.FromArgb(217, 231, 251) : sidebar.BackColor;
        Text = Current == null ? "月离文件管理器" : Current.Name + " | 月离文件管理器";
        star.Text = Current is not null && favorites.Any(f => Same(f.Path, Current.Location)) ? "★" : "☆";
    }

    private void NavigateAddress()
    {
        if (Current is { } tab && tab.Location.StartsWith("::{", StringComparison.Ordinal) &&
            Same(tab.Name, address.Text.Trim())) return;
        Active?.Navigate(address.Text);
    }

    private void BuildPlaces()
    {
        var heading = new Label { Text = "快速访问", AutoSize = true, Margin = new Padding(6, 1, 0, 8),
            ForeColor = Color.FromArgb(69, 91, 120) };
        sidebar.Controls.Add(heading);
        foreach (var (name, path) in QuickPlaces.All())
        {
            var button = new Button { Text = name, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false,
                FlatStyle = FlatStyle.Flat, AccessibleName = name, Width = sidebar.Width - 24, Height = 32,
                Margin = new Padding(0, 1, 0, 1), Padding = new Padding(9, 0, 0, 0),
                ForeColor = Color.FromArgb(24, 46, 76), BackColor = sidebar.BackColor };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) =>
            {
                if ((ModifierKeys & Keys.Control) != 0 || Active == null) OpenTab(path, false);
                else Active.Navigate(path, false);
            };
            tips.SetToolTip(button, path);
            places.Add((button, path));
            sidebar.Controls.Add(button);
        }
    }
    private void Duplicate() { if (Current is not null) OpenTab(Current.Location, expandVariables: false); }

    private void ToggleFavorite()
    {
        if (Current is not { } tab || !Workspace.ValidLocation(tab.Location)) return;
        int index = favorites.FindIndex(f => Same(f.Path, tab.Location));
        if (index >= 0) { favorites.RemoveAt(index); status.Text = "已移出收藏"; }
        else
        {
            if (favorites.Count >= Workspace.MaxFavorites) { status.Text = "收藏已满，请先移除一个。"; return; }
            string name = tab.Name.Length > 150 ? tab.Name[..150] : tab.Name;
            favorites.Add(new Favorite(tab.Location, name)); status.Text = "已收藏";
        }
        SyncAddress(); QueueSave();
    }

    private ToolStripMenuItem MenuItem(string label, Action action, bool enabled = true)
    {
        var item = new ToolStripMenuItem(label) { Enabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private ContextMenuStrip CreateMenu()
    {
        popup?.Dispose();
        return popup = new ContextMenuStrip();
    }

    private void ShowFavorites()
    {
        var menu = CreateMenu();
        if (favorites.Count == 0)
            menu.Items.Add("暂无收藏。点击地址栏旁的 ☆ 添加。").Enabled = false;
        foreach (var f in favorites)
        {
            var item = MenuItem(Escape(f.Name), () => AddExternal(f.Path, expandVariables: false));
            item.ToolTipText = f.Path;
            menu.Items.Add(item);
        }
        if (favorites.Count != 0)
        {
            menu.Items.Add(new ToolStripSeparator());
            var remove = new ToolStripMenuItem("移除收藏");
            foreach (var f in favorites)
                remove.DropDownItems.Add(MenuItem(Escape(f.Name), () => { favorites.Remove(f); SyncAddress(); QueueSave(); }));
            menu.Items.Add(remove);
        }
        menu.Show(PointToScreen(new Point(Math.Max(0, Width - 285), strip.Bottom + 39)));
    }

    private void ShowTabMenu(int index)
    {
        if (index < 0 || index >= tabs.Count) return;
        var tab = tabs[index];
        var menu = CreateMenu();
        menu.Items.Add(MenuItem(tab.Pinned ? "取消固定" : "固定标签", () => { tab.Pinned = !tab.Pinned; RedrawTabs(); QueueSave(); }));
        menu.Items.Add(MenuItem("复制标签", () => OpenTab(tab.Location, expandVariables: false)));
        menu.Items.Add(MenuItem("复制路径", () => Copy(tab.Location)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MenuItem("关闭标签", () => CloseTabAt(index), !tab.Pinned));
        menu.Items.Add(MenuItem("恢复关闭的标签", Reopen, closed.Count > 0));
        menu.Show(Cursor.Position);
    }

    private void ShowTools()
    {
        var menu = CreateMenu();
        menu.Items.Add(MenuItem("打开系统资源管理器", OpenSystemExplorer));
        menu.Items.Add(MenuItem("复制当前路径", () => { if (Current is not null) Copy(Current.Location); }, Current is not null));
        menu.Items.Add(MenuItem("在当前目录打开 PowerShell", OpenTerminal, Current is not null && Path.IsPathFullyQualified(Current.Location)));
        menu.Items.Add(new ToolStripSeparator());
        var restore = MenuItem("启动时恢复标签", () => { restoreTabs = !restoreTabs; QueueSave(); });
        restore.Checked = restoreTabs;
        menu.Items.Add(restore);
        menu.Items.Add(MenuItem("文件夹接管…", ConfigureRouting));
        menu.Items.Add(BuildExtensionsMenu());
        menu.Items.Add(MenuItem("关于", () => MessageBox.Show(this,
            "月离文件管理器\n使用 Windows 原生文件视图的多标签文件管理器。\n\nCtrl+T 新建 · Ctrl+Shift+T 恢复 · Ctrl+D 收藏",
            "关于", MessageBoxButtons.OK, MessageBoxIcon.Information)));
        menu.Show(PointToScreen(new Point(Math.Max(0, Width - 230), strip.Bottom + 39)));
    }

    private ToolStripMenuItem BuildExtensionsMenu()
    {
        var menu = new ToolStripMenuItem("扩展命令");
        try
        {
            var (commands, invalid) = Extensions.Read(Extensions.DirectoryPath);
            var folder = Current?.Location;
            if (commands.Length == 0) menu.DropDownItems.Add("未安装扩展命令").Enabled = false;
            foreach (var command in commands)
            {
                var item = MenuItem(Escape(command.Name), () =>
                {
                    if (folder is null) return;
                    if (MessageBox.Show(this, $"运行此程序？\n{command.Executable}\n\n它会以你的权限运行，并收到当前文件夹路径。",
                        command.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    try { using var proc = Process.Start(Extensions.CreateLaunch(command, folder)); }
                    catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or ArgumentException)
                    { status.Text = "扩展命令未运行：" + e.Message; }
                }, folder is not null && Path.IsPathFullyQualified(folder));
                item.ToolTipText = command.Executable;
                menu.DropDownItems.Add(item);
            }
            if (invalid > 0) menu.DropDownItems.Add($"忽略 {invalid} 项无效配置").Enabled = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { menu.DropDownItems.Add("无法读取扩展目录").Enabled = false; }
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(MenuItem("打开配置目录", () =>
        {
            try { Directory.CreateDirectory(Extensions.DirectoryPath); OpenTab(Extensions.DirectoryPath, false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { status.Text = "无法打开配置目录：" + e.Message; }
        }));
        return menu;
    }

    private void ConfigureRouting()
    {
        using var dialog = new RoutingDialog();
        dialog.ShowDialog(this);
    }

    private void OpenSystemExplorer() => Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));

    private void OpenTerminal()
    {
        string? path = Current?.Location;
        if (path is null || !Path.IsPathFullyQualified(path)) return;
        Start(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), path);
    }

    private void Start(string path, string? workingDirectory = null)
    {
        try
        {
            var info = new ProcessStartInfo(path) { UseShellExecute = false };
            if (workingDirectory is not null) info.WorkingDirectory = workingDirectory;
            using var proc = Process.Start(info);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        { status.Text = "无法打开：" + e.Message; }
    }

    private void Copy(string path)
    {
        try { Clipboard.SetText(path); status.Text = "已复制路径"; }
        catch (ExternalException) { status.Text = "剪贴板正被占用，请重试。"; }
    }

    private void QueueSave()
    {
        if (!started || closing || workspacePath is null) return;
        saveTimer.Stop(); saveTimer.Start();
    }

    private Workspace CaptureWorkspace()
    {
        var valid = tabs.Where(t => Workspace.ValidLocation(t.Location)).ToArray();
        return new Workspace(valid.Select(t => new SavedTab(t.Location, t.Pinned)).ToArray(),
            Math.Max(0, Array.IndexOf(valid, Current)), favorites.ToArray(), restoreTabs);
    }

    private void Persist()
    {
        if (!started || workspacePath is null) return;
        try { CaptureWorkspace().Save(workspacePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { status.Text = "无法保存标签和收藏：" + e.Message; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;
        closing = true; saveTimer.Stop(); Persist();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { saveTimer.Dispose(); tips.Dispose(); popup?.Dispose(); }
        base.Dispose(disposing);
    }

    public bool PreFilterMessage(ref Message m)
    {
        if ((m.Msg != 0x100 && m.Msg != 0x104) ||
            !IsHandleCreated || (m.HWnd != Handle && !IsChild(Handle, m.HWnd))) return false;
        var mods = ModifierKeys;
        var key = (Keys)m.WParam.ToInt32();
        if (mods == Keys.Alt && key >= Keys.D1 && key <= Keys.D9)
        {
            int index = key == Keys.D9 ? tabs.Count - 1 : (int)key - (int)Keys.D1;
            Select(index); return true;
        }
        switch (key | mods)
        {
            case Keys.Control | Keys.T: OpenTab(ExplorerPane.ThisPc); return true;
            case Keys.Control | Keys.W: CloseTab(); return true;
            case Keys.Control | Keys.Shift | Keys.T: Reopen(); return true;
            case Keys.Control | Keys.D: ToggleFavorite(); return true;
            case Keys.Control | Keys.L: case Keys.Alt | Keys.D: address.Focus(); address.SelectAll(); return true;
            case Keys.Control | Keys.Tab:
            case Keys.Control | Keys.Shift | Keys.Tab:
                if (tabs.Count > 1)
                {
                    int step = (mods & Keys.Shift) != 0 ? -1 : 1;
                    Select((selected + step + tabs.Count) % tabs.Count);
                }
                return true;
            case Keys.Alt | Keys.Left: Active?.NavigateHistory(ExplorerPane.Back); return true;
            case Keys.Alt | Keys.Right: Active?.NavigateHistory(ExplorerPane.Forward); return true;
            case Keys.Alt | Keys.Up: Active?.NavigateHistory(ExplorerPane.ParentFolder); return true;
            default: return false;
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(nint parent, nint window);

    internal async Task SmokeTest(string scratch)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var system32 = Path.Combine(system, "System32");
        var first = OpenTab(system)!;
        await ExpectPath(first, system);
        ToggleFavorite();
        var second = OpenTab(ExplorerPane.ThisPc)!;
        await ExpectPath(second, ExplorerPane.ThisPc);
        Select(0);
        if (!Same(address.Text, system)) throw new InvalidOperationException("Tab state leaked");
        address.Text = system32;
        NavigateAddress();
        await ExpectPath(first, system32);
        first.NavigateHistory(ExplorerPane.Back);
        await ExpectPath(first, system);
        first.NavigateHistory(ExplorerPane.Forward);
        await ExpectPath(first, system32);
        first.NavigateHistory(ExplorerPane.ParentFolder);
        await ExpectPath(first, system);
        address.Text = Path.Combine(system, "__yueli_missing_" + Guid.NewGuid().ToString("N"));
        NavigateAddress();
        if (string.IsNullOrEmpty(status.Text) || !Same(first.FolderPath, system))
            throw new InvalidOperationException("Invalid path must not replace the current view");
        Select(1);
        if (!Same(address.Text, "此电脑")) throw new InvalidOperationException("Second tab lost location");
        Current!.Pinned = true;
        CloseTab();
        if (tabs.Count != 2) throw new InvalidOperationException("Pinned tab was closed");
        MoveTab(1, 0);
        if (selected != 0 || Active != second) throw new InvalidOperationException("Drag reorder lost selected pane");
        Current!.Pinned = false;
        CloseTab();
        if (tabs.Count != 1 || Active != first || !first.HasNativeView())
            throw new InvalidOperationException("Closing a tab damaged the remaining view");
        Reopen();
        await ExpectPath(Active!, ExplorerPane.ThisPc);
        var drive = Path.GetPathRoot(system)!;
        if (!ShellFolder.TryNormalize(drive + @"\.", out string normalized) || !Same(normalized, drive))
            throw new InvalidOperationException("Drive argument was not normalized");

        var stateFile = Path.Combine(scratch, "workspace.json");
        var state = CaptureWorkspace();
        state.Save(stateFile);
        var (loaded, recovered) = Workspace.Read(stateFile);
        if (recovered || loaded.Tabs.Length != 2 || loaded.Favorites.Length != 1 || loaded.Selected != selected)
            throw new InvalidOperationException("Workspace round trip did not preserve state");
        state.Save(stateFile);
        File.WriteAllText(stateFile, "{ corrupt");
        (loaded, recovered) = Workspace.Read(stateFile);
        if (!recovered || loaded.Tabs.Length != 2) throw new InvalidOperationException("The backup was not recovered");

        using var restored = new ExplorerWindow([], true, false, stateFile);
        restored.Show();
        restored.Restore([], false);
        await ExpectPath(restored.Active!, ExplorerPane.ThisPc);
        if (restored.tabs[0].Pane is not null || restored.favorites.Count != 1)
            throw new InvalidOperationException("Session must restore tabs lazily and keep favorites");
        restored.Select(0);
        await ExpectPath(restored.Active!, system);
        restored.Close();

        FolderRouting.TestScratch();
        Extensions.Test(scratch);
    }

    private static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Escape(string value) => value.Replace("&", "&&", StringComparison.Ordinal);
    private static string InitialName(string location)
    {
        if (location == ExplorerPane.ThisPc) return "此电脑";
        if (location.StartsWith("::{", StringComparison.Ordinal)) return "文件夹";
        string tail = Path.GetFileName(Path.TrimEndingDirectorySeparator(location));
        return string.IsNullOrWhiteSpace(tail) ? location : tail;
    }

    private static async Task ExpectPath(ExplorerPane pane, string expected)
    {
        for (int tries = 0; tries < 200; tries++)
        {
            if (Same(pane.FolderPath, expected) && pane.HasNativeView()) return;
            await Task.Delay(25);
        }
        throw new InvalidOperationException($"Expected native view at {expected}, got {pane.FolderPath ?? "(no location)"}");
    }
}
