namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private bool RestoreEnabled => session?.RestoreTabs ?? restoreTabs;
    internal void Notify(string message) => status.Text = message;
    internal bool HasLocation(string path) => tabs.Any(t => t.SearchQuery == null && Same(t.Location, path));

    internal void SetPlacement(WindowPlacement? position)
    {
        if (position == null || position.Width <= 0 || position.Height <= 0) return;
        var area = Screen.FromPoint(new Point(position.X, position.Y)).WorkingArea;
        int width = Math.Min(area.Width, Math.Max(position.Width, MinimumSize.Width));
        int height = Math.Min(area.Height, Math.Max(position.Height, MinimumSize.Height));
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(Math.Clamp(position.X, area.Left, area.Right - width),
            Math.Clamp(position.Y, area.Top, area.Bottom - height), width, height);
        if (position.Maximized) WindowState = FormWindowState.Maximized;
    }

    private void ToggleRestore()
    {
        if (session != null) session.RestoreTabs = !session.RestoreTabs;
        else restoreTabs = !restoreTabs;
        QueueSave();
    }

    private void BookmarksChanged()
    {
        SyncStar();
        session?.BookmarksChanged(this);
        QueueSave();
    }

    internal void ReloadBookmarks()
    {
        bookmarks.RefreshItems();
        SyncStar();
    }

    private void NewWindow()
    {
        if (Current is not { } tab || session == null) return;
        session.Create(this, new SavedTab(tab.Location, false, tab.SearchQuery));
    }

    private void OpenDropped(string[] paths)
    {
        foreach (string path in paths)
        {
            if (tabs.Count >= Workspace.MaxTabs) { Notify($"已打开 {Workspace.MaxTabs} 个标签，请先关闭一个。"); break; }
            if (!Path.IsPathFullyQualified(path)) continue;
            if (Directory.Exists(path)) OpenTab(path, false);
            else if (File.Exists(path)) RevealFile(path, true);
        }
    }

    private void DetachTab(int index, Point? point = null)
    {
        if (session == null || tabs.Count < 2 || (uint)index >= tabs.Count) return;
        var tab = tabs[index];
        var created = session.Create(this, new SavedTab(tab.Location, tab.Pinned, tab.SearchQuery), point, tab);
        if (created != null) FinishTransfer(tab);
    }

    private void TransferTab(int index, ExplorerWindow destination, int target)
    {
        if (session == null || destination.session != session || (uint)index >= tabs.Count) return;
        if (destination == this)
        {
            MoveTab(index, Math.Clamp(target, 0, tabs.Count - 1));
            return;
        }
        if (destination.tabs.Count >= Workspace.MaxTabs)
        { Notify("目标窗口的标签已满，请先关闭一个。"); return; }
        var tab = tabs[index];
        int insert = Math.Clamp(target, 0, destination.tabs.Count);
        if (destination.selected >= insert) destination.selected++;
        destination.tabs.Insert(insert, tab);
        destination.Select(insert);
        destination.RestoreWindow();
        FinishTransfer(tab);
    }

    private void FinishTransfer(FolderTab tab)
    {
        using var update = Dual && (tab == peer || tab == Current) ? BeginSplitUpdate() : null;
        var active = BeforeRemoval(tab);
        int index = tabs.IndexOf(tab);
        tabs.RemoveAt(index);
        if (tabs.Count == 0) { Close(); return; }
        selected = -1;
        Select(active == tab ? Math.Min(index, tabs.Count - 1) : tabs.IndexOf(active!));
    }

    private void CloseRange(int index, bool rightOnly)
    {
        if ((uint)index >= tabs.Count) return;
        var keep = tabs[index];
        var removing = tabs.Skip(rightOnly ? index + 1 : 0)
            .Where(t => t != keep && !t.Pinned).Reverse().ToArray();
        if (removing.Length == 0) return;
        var active = Current!;
        bool closeActive = removing.Contains(active);
        bool closePeer = peer != null && removing.Contains(peer);
        bool collapse = Dual && (closeActive || closePeer);
        using var update = collapse ? BeginSplitUpdate() : null;
        if (collapse)
        {
            if (closeActive != closePeer) keep = closeActive ? peer! : active;
            CollapseSplit();
        }
        foreach (var old in removing)
        {
            if (Workspace.ValidLocation(old.Location))
            {
                if (closed.Count >= Workspace.MaxTabs) TrimClosed();
                closed.Push(new SavedTab(old.Location, false, old.SearchQuery));
            }
            tabs.Remove(old);
            old.Pane?.Dispose();
        }
        if (Dual)
        {
            // Both live views survived. Preserve their focus, selection and edit controls.
            selected = tabs.IndexOf(active);
            RedrawTabs();
            QueueSave();
            return;
        }
        selected = -1;
        foreach (var other in tabs) if (other != keep) other.Pane?.Hide();
        Select(tabs.IndexOf(keep));
    }
}
