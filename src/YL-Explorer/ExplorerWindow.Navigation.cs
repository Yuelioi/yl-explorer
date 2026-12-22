namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private bool CanFollowFolder => !closing && Options.FollowFolder && TreeVisible && navigation.Visible;

    // Shell tree selection can enumerate parents on the UI thread. Let the
    // file view paint first and follow only the last folder in a navigation burst.
    private void QueueFolderFollow()
    {
        if (closing) return;
        followTimer.Stop();
        if (CanFollowFolder && Active?.FolderPath != null) followTimer.Start();
    }

    private void FocusAfterNavigation(ExplorerPane pane)
    {
        if (smoke || closing || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            if (!closing && !pane.IsDisposed && Active == pane && Form.ActiveForm == this &&
                !address.Focused && !find.ContainsFocus && !left.Panel1.ContainsFocus) pane.FocusFiles();
        });
    }

    private void Search(string query, bool newTab)
    {
        if (Active?.FolderPath is not { } scope) return;
        if (newTab) OpenTab(scope, false, query: query);
        else if (Active.Results?.Query == query) RefreshFolder();
        else Active.Search(new FolderSearch(scope, query));
    }

    private void ClearSearch()
    {
        if (Active?.Results is { } search) Active.Navigate(search.Scope, false);
        else Active?.FocusFiles();
    }

    private void History(uint direction)
    {
        if (Active == null) return;
        if (direction == ExplorerPane.Back && !Active.CanGoBack && Active.Results != null) ClearSearch();
        else Active.NavigateHistory(direction);
    }

    private void RefreshFolder()
    {
        if (Active?.FolderPath is { } path)
        {
            strip.RefreshIcon(path);
            bookmarks.RefreshIcon(path);
        }
        try { Active?.Reload(); }
        catch (System.Runtime.InteropServices.COMException) { status.Text = "刷新失败，请检查文件夹是否仍可访问。"; }
    }

    internal async Task<bool> RevealExternal(string folder, string file, Func<bool> pending)
    {
        if (closing || switching || !Enabled || !Options.EnhancedFolderRouting || !pending()) return false;
        int existing = Options.ReuseExternal
            ? tabs.FindIndex(t => t.SearchQuery == null && Same(t.Location, folder)) : -1;
        if (existing >= 0) Select(existing);
        else if (OpenTab(folder, false) == null) return false;

        var tab = Current;
        if (tab?.Pane is not { } pane) return false;
        int request = ++tab.RevealRequest;
        while (pending() && !closing && Enabled && Current == tab && !pane.IsDisposed &&
            pane.FindForm() == this && request == tab.RevealRequest && Options.EnhancedFolderRouting)
        {
            if (!pane.Navigating && pane.Results == null && Same(pane.FolderPath, folder) && pane.SelectChild(file))
                return true;
            await Task.Delay(60);
        }
        return false;
    }

    internal bool StillRevealed(string file) => !closing && Enabled && Options.EnhancedFolderRouting &&
        Active is { Navigating: false, Results: null } pane && Same(pane.SelectedFile(), file);

    private void RevealFile(string file, bool newTab)
    {
        var folder = Path.GetDirectoryName(file);
        if (folder == null) { status.Text = "无法定位这个项目的上级文件夹。"; return; }
        if (newTab || Current == null || Active == null) OpenTab(folder, false, reveal: file);
        else if (Active.Results == null && Same(Active.FolderPath, folder))
        {
            SyncAddress();
            RevealChild(Current, file);
        }
        else
        {
            Current.Reveal = file;
            Active.Navigate(folder, false);
        }
    }

    // The shell may finish navigation before it has enumerated the child to select.
    private async void RevealChild(FolderTab tab, string file, bool rename = false)
    {
        if (tab.Pane is not { } pane) return;
        int request = ++tab.RevealRequest;
        string? folder = Path.GetDirectoryName(file);
        if (folder == null) return;
        for (int i = 0; i < 50; i++)
        {
            await Task.Delay(i == 0 ? 1 : 80);
            if (closing || pane.IsDisposed || pane.FindForm() != this || pane.Results != null ||
                !Same(pane.FolderPath, folder) || request != tab.RevealRequest) return;
            if (pane.SelectChild(file))
            {
                if (tab == Current)
                {
                    pane.FocusFiles();
                    RefreshPreview();
                    if (rename) RunCommand(FileCommand.Rename, ribbon);
                }
                return;
            }
        }
        if (Current == tab) status.Text = "已打开所在文件夹，未找到要选中的项目。请检查它是否被移动或隐藏。";
    }
}
