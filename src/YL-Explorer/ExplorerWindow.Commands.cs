using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private bool ZoomFileView(Point screen, int delta)
    {
        // WM_MOUSEWHEEL may be addressed to the focused pane while the pointer is over its peer.
        ExplorerPane? UnderPointer(ExplorerPane? p) => p is { Visible: true, IsHandleCreated: true } &&
            p.ClientRectangle.Contains(p.PointToClient(screen)) ? p : null;
        var pane = UnderPointer(Active) ?? UnderPointer(peer?.Pane);
        if (closing || pane == null || pane.Navigating) return false;
        try
        {
            if (pane.ZoomView(delta) && pane == Active) UpdateCommands();
        }
        catch (Exception e) when (e is ExternalException or InvalidOperationException)
        {
            status.Text = "此文件夹不支持调整视图大小。";
        }
        return true;
    }

    private void UpdateCommands()
    {
        if (closing || IsDisposed || !IsHandleCreated) return;
        var pane = Active;
        int count = pane?.Count(true) ?? 0;
        bool ready = pane?.FolderPath != null;
        bool writableLocation = ready && pane!.Results == null && Path.IsPathFullyQualified(pane.FolderPath!);
        var options = pane?.ViewOptions() ?? default;
        string? selectedFile = count == 1 ? pane?.SelectedFile() : null;
        bool hasFile = selectedFile != null;
        ribbon.UpdateButtons(command => command switch
        {
            FileCommand.ShowTree or FileCommand.ShowPreview or FileCommand.ShowDetails => CanShowSidePanes,
            FileCommand.Bookmarks or FileCommand.Options => true,
            FileCommand.Paste or FileCommand.PasteLink or FileCommand.NewFolder or FileCommand.NewText => writableLocation,
            FileCommand.OpenTab or FileCommand.ShareFolder => count == 1 && !hasFile,
            FileCommand.Share => count > 1 || hasFile,
            FileCommand.OpenWith => hasFile,
            FileCommand.Extract => hasFile && selectedFile!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase),
            FileCommand.Locate => count == 1,
            FileCommand.ClearSelection or FileCommand.Copy or FileCommand.Cut or FileCommand.CopyPaths or FileCommand.MoveTo or
                FileCommand.CopyTo or FileCommand.Delete or FileCommand.Rename or FileCommand.Open or FileCommand.Zip or
                FileCommand.Shortcut => count > 0,
            _ => ready
        }, command => command switch
        {
            FileCommand.Bookmarks => BookmarksVisible,
            FileCommand.ShowTree => TreeVisible,
            FileCommand.ShowPreview => PreviewVisible,
            FileCommand.ShowDetails => DetailsVisible,
            FileCommand.Checks => options.Checks,
            FileCommand.ExtraLarge => options.Mode == 1 && options.Size > 128,
            FileCommand.Large => options.Mode == 1 && options.Size is > 48 and <= 128,
            FileCommand.Medium => options.Mode == 1 && options.Size is > 24 and <= 48,
            FileCommand.Small => options.Mode == 2 || (options.Mode == 1 && options.Size <= 24),
            FileCommand.List => options.Mode == 3,
            FileCommand.Details => options.Mode == 4,
            FileCommand.Tiles => options.Mode == 6,
            FileCommand.Content => options.Mode == 8,
            _ => false
        });
    }

    private void RunCommand(FileCommand command, Control anchor)
    {
        if (closing) return;
        status.Text = "";
        try
        {
            switch (command)
            {
                case FileCommand.ShowTree: ToggleTree(); return;
                case FileCommand.ShowPreview: TogglePreview(); return;
                case FileCommand.ShowDetails: ToggleDetails(); return;
                case FileCommand.Bookmarks: ToggleBookmarks(); return;
                case FileCommand.Options:
                    using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "control.exe"), "folders")
                        { UseShellExecute = false })) { }
                    return;
            }
            var pane = Active;
            if (pane?.FolderPath is not { } path) return;
            switch (command)
            {
                case FileCommand.Copy: pane.InvokeSelection("copy"); break;
                case FileCommand.Cut: pane.InvokeSelection("cut"); break;
                case FileCommand.Paste: case FileCommand.PasteLink:
                    pane.InvokeBackground(command == FileCommand.Paste ? "paste" : "pastelink");
                    break;
                case FileCommand.Shortcut: pane.InvokeSelection("link"); break;
                case FileCommand.CopyPaths: Copy(string.Join(Environment.NewLine, pane.SelectionPaths())); break;
                case FileCommand.MoveTo: case FileCommand.CopyTo:
                    Transfer(pane, command == FileCommand.MoveTo); break;
                case FileCommand.Delete:
                    DeleteSelection(pane, permanent: false, confirm: true);
                    return;
                case FileCommand.Rename: pane.Rename(); break;
                case FileCommand.NewFolder:
                    if (pane.Results != null || !Path.IsPathFullyQualified(path))
                        throw new InvalidOperationException("请先打开要新建文件夹的位置。");
                    pane.FocusFiles();
                    pane.InvokeBackground("NewFolder");
                    break;
                case FileCommand.NewText: NewTextDocument(path); break;
                case FileCommand.Open:
                    if (pane.SelectedFolder() is { } folder) GoTo(folder, false);
                    else pane.InvokeSelection(null);
                    break;
                case FileCommand.OpenTab:
                    if (pane.SelectedFolder() is { } target) OpenTab(target, false);
                    else status.Text = "请选择一个文件夹，再在新标签中打开。";
                    break;
                case FileCommand.Locate:
                    if (pane.SelectionPaths() is [var location]) RevealFile(location, false);
                    break;
                case FileCommand.Properties:
                    if (pane.Count(true) > 0) pane.InvokeSelection("properties");
                    else pane.InvokeBackground("properties");
                    break;
                case FileCommand.SelectAll: pane.ChangeSelection(SelectionChange.All); break;
                case FileCommand.ClearSelection: pane.ChangeSelection(SelectionChange.None); break;
                case FileCommand.Invert: pane.ChangeSelection(SelectionChange.Invert); break;
                case FileCommand.Share: pane.InvokeSelection("Windows.ModernShare"); break;
                case FileCommand.ShareFolder: pane.InvokeSelection("Windows.Share"); break;
                case FileCommand.OpenWith: pane.InvokeSelection("openas"); break;
                case FileCommand.Zip: case FileCommand.Extract:
                    RunArchive(pane.SelectionPaths(), command == FileCommand.Extract); break;
                case FileCommand.ExtraLarge: pane.ChangeView(1, 256); break;
                case FileCommand.Large: pane.ChangeView(1, 96); break;
                case FileCommand.Medium: pane.ChangeView(1, 48); break;
                case FileCommand.Small: pane.ChangeView(2, 16); break;
                case FileCommand.List: pane.ChangeView(3); break;
                case FileCommand.Details: pane.ChangeView(4); break;
                case FileCommand.Tiles: pane.ChangeView(6); break;
                case FileCommand.Content: pane.ChangeView(8); break;
                case FileCommand.Sort: case FileCommand.Group:
                    ShowArrangement(anchor, command == FileCommand.Group); break;
                case FileCommand.Checks: pane.ToggleChecks(); break;
            }
            UpdateCommands();
        }
        catch (COMException e) when (e.HResult == unchecked((int)0x800704C7)) { status.Text = "已取消。"; }
        catch (ExternalException)
        {
            status.Text = command is FileCommand.Paste or FileCommand.PasteLink
                ? "无法粘贴。请先复制文件或文件夹，并检查目标目录是否可写。"
                : "Windows 无法对当前项目执行此操作。请检查选择、文件占用和访问权限。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or
            ArgumentException or NotSupportedException or Win32Exception)
        { status.Text = e.Message; }
    }

    private readonly HashSet<ExplorerPane> deleting = [];

    private async void DeleteSelection(ExplorerPane pane, bool permanent, bool confirm)
    {
        const string busy = "此标签页正在删除项目，请等本次删除结束后再试。";
        if (closing || pane.Navigating || pane.FolderPath is not { } path) return;
        if (!deleting.Add(pane))
        {
            status.Text = busy;
            return;
        }
        try
        {
            int count = pane.Count(true);
            if (count == 0) return;
            Task<bool>? job = null;
            pane.WithSelection(items =>
            {
                if (confirm && MessageBox.Show(this, $"删除选中的 {count} 个项目？\n部分位置不支持回收站，删除后可能无法还原。",
                    "删除项目", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                // Virtual folders (e.g. Recycle Bin) define their own delete verb.
                if (!Path.IsPathFullyQualified(path))
                    pane.InvokeSelection("delete");
                else
                    job = FileOperations.DeleteAsync(items, permanent);
            });
            if (job != null && !await job && !closing)
                status.Text = "删除已取消或未全部完成，请检查原文件夹。";
        }
        // ERROR_CANCELLED and COPYENGINE_E_USER_CANCELLED (No on the permanent-delete prompt).
        catch (COMException e) when ((uint)e.HResult is 0x800704C7 or 0x80270000)
        {
            if (!closing && Active == pane) status.Text = "已取消删除。";
        }
        catch (Exception e) when (e is ExternalException or IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or NotSupportedException or InvalidCastException)
        {
            if (!closing) status.Text = "无法删除所选项目。请检查文件占用和访问权限后重试。";
        }
        finally
        {
            deleting.Remove(pane);
            if (!closing && Active == pane)
            {
                if (status.Text == busy) status.Text = "";
                UpdateCommands();
            }
        }
    }

    private void NewTextDocument(string folder)
    {
        for (int i = 1; ; i++)
        {
            var filename = Path.Combine(folder, i == 1 ? "新建文本文档.txt" : $"新建文本文档 ({i}).txt");
            try { using var stream = new FileStream(filename, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException ex) when (ex.HResult == unchecked((int)0x80070050)) { continue; }
            if (Current != null) RevealChild(Current, filename, rename: true);
            break;
        }
    }

    private void Transfer(ExplorerPane pane, bool move)
    {
        using var picker = new FolderBrowserDialog
        {
            Description = move ? "移动到文件夹" : "复制到文件夹", UseDescriptionForTitle = true, ShowNewFolderButton = true
        };
        pane.WithSelection(selection =>
        {
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            bool completed = FileOperations.Transfer(Handle, selection, picker.SelectedPath, move);
            status.Text = completed ? (move ? "已移动到 " : "已复制到 ") + picker.SelectedPath : "操作未全部完成，请检查目标文件夹。";
        });
    }

    private void ShowArrangement(Control anchor, bool group)
    {
        var menu = CreateMenu();
        var columns = new (string Name, PropertyKey Key)[]
        {
            ("名称", PropertyKey.Name), ("修改日期", PropertyKey.Modified), ("类型", PropertyKey.Type),
            ("大小", PropertyKey.Size), ("创建日期", PropertyKey.Created)
        };
        var key = PropertyKey.Name;
        bool ascending = true;
        if (Active?.View<IFolderView2>() is { } view)
        {
            try
            {
                if (group) view.GetGroupBy(out key, out ascending);
                else if (view.GetSortColumns(out var column, 1) >= 0)
                { key = column.Key; ascending = column.Direction > 0; }
            }
            finally { Marshal.ReleaseComObject(view); }
        }
        void Change(PropertyKey property, bool up)
        {
            try { if (group) Active?.Group(property, up); else Active?.Sort(property, up); }
            catch (COMException) { status.Text = "此文件夹不支持该视图设置。"; }
        }
        void Add(string label, PropertyKey column, bool up, bool check, bool enabled = true)
        {
            var item = MenuItem(label, () => Change(column, up), enabled);
            item.Checked = check;
            menu.Items.Add(item);
        }
        if (group) Add("不分组", default, true, key == default);
        foreach (var c in columns) Add(c.Name, c.Key, ascending, c.Key == key);
        menu.Items.Add(new ToolStripSeparator());
        Add("递增", key, true, ascending, key != default);
        Add("递减", key, false, !ascending, key != default);
        menu.Show(anchor, 0, anchor.Height);
    }

    private void ShowFileMenu(Control button)
    {
        var menu = CreateMenu();
        void Add(string label, TabAction action, Action click, bool enabled = true)
        {
            var item = MenuItem(label, click, enabled);
            item.ShortcutKeyDisplayString = Options.Hint(action);
            menu.Items.Add(item);
        }
        Add("新建标签", TabAction.New, NewTab);
        Add("新建窗口", TabAction.NewWindow, NewWindow);
        Add("恢复关闭的标签", TabAction.Reopen, Reopen, closed.Count > 0);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MenuItem("打开系统资源管理器", OpenSystemExplorer));
        menu.Items.Add(MenuItem("在此处打开 PowerShell", OpenTerminal, Current != null && Path.IsPathFullyQualified(Current.Location)));
        menu.Items.Add(MenuItem("复制当前路径", () => { if (Current != null) Copy(Current.Location); }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(SettingsItem());
        menu.Items.Add(MenuItem("文件夹接管…", ConfigureRouting));
        menu.Items.Add(BuildExtensionsMenu());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MenuItem("关闭窗口\tAlt+F4", Close));
        if (session != null) menu.Items.Add(MenuItem("退出所有窗口", session.ExitAll));
        menu.Show(button, 0, button.Height);
    }
}
