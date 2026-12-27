using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    // A split shows two existing tabs. selected always identifies the command target.
    private FolderTab? peer;
    private bool rightActive, arrangingSplit, switching;
    private int splitPercent = 50;
    private const int MinSplitPercent = 15;
    private readonly SplitContainer columns = Split(FixedPanel.None);
    private readonly Panel second = new() { Dock = DockStyle.Fill };
    private readonly Panel header = new();
    private readonly PaneBar primaryBar, secondaryBar;
    private readonly Button splitToggle;
    private bool Dual => peer != null;
    private PaneBar CurrentBar => rightActive ? secondaryBar : primaryBar;
    private NavigationInput address => CurrentBar.Address;
    private FolderSearchBox find => CurrentBar.Search;
    private FolderAddress crumbs => CurrentBar.PathBox;
    private Button star => CurrentBar.Star;
    private Panel Host(bool rightSide) => rightSide ? second : content;

    private void InitializeColumns()
    {
        columns.Panel1.Controls.Add(content);
        columns.Panel2.Controls.Add(second);
        columns.Panel2Collapsed = true;
        right.Panel1.Controls.Add(columns);
        header.Controls.AddRange([primaryBar, secondaryBar, navigationToggle, previewToggle, splitToggle]);
        InitializeTabTools();
        foreach (var button in new[] { navigationToggle, previewToggle, splitToggle }) button.Dock = DockStyle.None;
        secondaryBar.Hide();
        header.Resize += (_, _) => PlaceBars();
        columns.Resize += (_, _) => ArrangeColumns();
        left.LocationChanged += (_, _) => PlaceBars();
        left.SplitterMoved += (_, _) => PlaceBars();
        columns.SplitterMoved += (_, _) => PlaceBars();
        TrackSplitter(columns, () =>
        {
            int free = columns.Width - columns.SplitterWidth;
            if (free > 0) splitPercent = (int)Math.Round(columns.SplitterDistance * 100d / free);
        });
    }

    private void PlaceBars()
    {
        if (header.IsDisposed || header.Width < 1) return;
        int unit = ScalePx(26), end = header.Width - ScalePx(5);
        foreach (var button in new[] { splitToggle, previewToggle, navigationToggle })
        {
            end -= unit;
            button.SetBounds(end, ScalePx(3), unit, Math.Max(1, header.Height - ScalePx(6)));
        }
        int start = Math.Min(left.Left, Math.Max(0, end));
        PlaceTabTools(start, unit);
        int middle = end;
        if (Dual)
        {
            int min = Math.Min(ScalePx(310), (end - start) / 2);
            int divider = left.Left + (left.Panel1Collapsed ? 0 : left.SplitterDistance + left.SplitterWidth)
                + columns.SplitterDistance + columns.SplitterWidth / 2;
            middle = Math.Clamp(divider, start + min, end - min);
            secondaryBar.SetBounds(middle, 0, end - middle, header.Height);
        }
        primaryBar.SetBounds(start, 0, middle - start, header.Height);
    }

    private void ArrangeColumns()
    {
        if (arrangingSplit || columns.IsDisposed) return;
        arrangingSplit = true;
        try
        {
            columns.Panel2Collapsed = !Dual;
            secondaryBar.Visible = Dual;
            if (Dual && columns.Width > columns.SplitterWidth + 4)
            {
                int free = columns.Width - columns.SplitterWidth;
                int min = Math.Min(Math.Max(ScalePx(240), (free * MinSplitPercent + 99) / 100), free / 2);
                columns.Panel1MinSize = min;
                columns.Panel2MinSize = min;
                columns.SplitterDistance = Math.Clamp((int)Math.Round(free * splitPercent / 100d), min, free - min);
            }
            else if (!Dual) columns.Panel1MinSize = columns.Panel2MinSize = 0;
            PlaceBars();
            MarkActive();
        }
        finally { arrangingSplit = false; }
    }

    private void MarkActive()
    {
        content.BackColor = Dual && !rightActive ? AppTheme.Accent : AppTheme.Paper;
        second.BackColor = Dual && rightActive ? AppTheme.Accent : AppTheme.Paper;
        SetPaneState(splitToggle, Dual, Options.WithHint("双栏", TabAction.Split));
    }

    // Shell windows paint independently of WinForms layout. Keep the previous
    // frame until both file hosts and their address bars have their final size.
    private sealed class SplitUpdate : IDisposable
    {
        private readonly ExplorerWindow owner;
        private readonly bool holdFrame;

        [DllImport("user32.dll")]
        private static extern nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);
        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(nint hwnd, nint rect, nint region, uint flags);
        private const int SetRedraw = 0x000B;

        internal SplitUpdate(ExplorerWindow window)
        {
            owner = window;
            owner.updatingSplit = true;
            // During restore the first frame is already buffered. In both cases
            // build the breadcrumb buttons only once, at the final pane widths.
            owner.primaryBar.PathBox.DeferTrail(true);
            owner.secondaryBar.PathBox.DeferTrail(true);
            holdFrame = owner.firstFramePainted;
            if (!holdFrame) return;
            SendMessage(owner.layout.Handle, SetRedraw, 0, 0);
            SendMessage(owner.strip.Handle, SetRedraw, 0, 0);
        }

        public void Dispose()
        {
            try
            {
                owner.primaryBar.PathBox.DeferTrail(false);
                owner.secondaryBar.PathBox.DeferTrail(false);
            }
            finally
            {
                owner.updatingSplit = false;
                if (holdFrame) ResumeDrawing();
            }
        }

        private void ResumeDrawing()
        {
            // A change of tab can also dispose a window. Never recreate handles on exit.
            if (owner.strip.IsHandleCreated) SendMessage(owner.strip.Handle, SetRedraw, 1, 0);
            if (owner.layout.IsHandleCreated) SendMessage(owner.layout.Handle, SetRedraw, 1, 0);
            const uint invalidate = 1, erase = 4, allChildren = 128, updateNow = 256, frame = 1024;
            if (owner.IsHandleCreated && !owner.closing)
                RedrawWindow(owner.Handle, 0, 0, invalidate | erase | allChildren | updateNow | frame);
        }
    }

    private bool updatingSplit;
    private SplitUpdate? BeginSplitUpdate() =>
        !updatingSplit && !startupCreating && !closing && layout.IsHandleCreated && layout.Visible &&
        strip.IsHandleCreated && strip.Visible ? new SplitUpdate(this) : null;

    private void ToggleSplit()
    {
        if (Dual) EndSplit();
        else if (Current != null) SplitWith(tabs.Count > 1 ? tabs[(selected + 1) % tabs.Count] : Current);
    }

    private void SplitWith(FolderTab target)
    {
        if (Current is not { } source) return;
        if (source == target)
        {
            if (tabs.Count >= Workspace.MaxTabs) { Notify("请先关闭一个标签，再复制到右栏。"); return; }
            target = new FolderTab(source.Location, false, false) { SearchQuery = source.SearchQuery };
            tabs.Insert(selected + 1, target);
        }
        using var update = BeginSplitUpdate();
        if (Dual) CollapseSplit();
        peer = source;
        rightActive = true;
        ArrangePanes();
        Select(tabs.IndexOf(target));
    }

    private void EndSplit()
    {
        using var update = BeginSplitUpdate();
        CollapseSplit();
    }

    private void CollapseSplit()
    {
        viewRevision++;
        peer?.Pane?.Hide();
        peer = null;
        rightActive = false;
        ArrangePanes();
        Select(selected);
    }

    private void ActivateSide(bool rightSide, bool focus = false)
    {
        if (switching || !Dual || rightSide == rightActive || closing) return;
        var next = peer!;
        viewRevision++;
        peer = Current;
        selected = tabs.IndexOf(next);
        rightActive = rightSide;
        status.Text = "";
        SyncWindow();
        MarkActive();
        RefreshPreview();
        RedrawTabs();
        QueueSave();
        if (focus) Active?.FocusFiles();
    }

    private void RouteSide(nint hwnd)
    {
        if (!Dual || switching) return;
        static bool Within(Control? control, nint h) => control is { IsHandleCreated: true } &&
            (control.Handle == h || IsChild(control.Handle, h));
        if (Within(peer?.Pane, hwnd) || Within(rightActive ? primaryBar : secondaryBar, hwnd))
            ActivateSide(!rightActive);
    }

    private void RestoreSplit(Workspace saved)
    {
        if (!saved.RestoreTabs || saved.Split is not { } pair ||
            (uint)pair.Peer >= saved.Tabs.Length || (uint)pair.Peer >= tabs.Count || pair.Peer == selected) return;
        splitPercent = Math.Clamp(pair.Percent, MinSplitPercent, 100 - MinSplitPercent);
        var active = Current!;
        var partner = tabs[pair.Peer];
        if (pair.RightActive) Select(pair.Peer);
        SplitWith(pair.RightActive ? active : partner);
        if (!pair.RightActive) ActivateSide(false, true);
    }

    // Closing or detaching either visible tab leaves its partner open in single view.
    private FolderTab? BeforeRemoval(FolderTab tab)
    {
        if (!Dual || (tab != peer && tab != Current)) return Current;
        var keep = tab == Current ? peer : Current;
        viewRevision++;
        peer = null;
        rightActive = false;
        ArrangePanes();
        return keep;
    }

    private void SyncWindow()
    {
        QueueShellRegistration();
        QueueFolderFollow();
        Text = Current == null ? "月离文件管理器 · YL-Explorer" : Current.Name + " | 月离文件管理器 · YL-Explorer";
    }

    private void SyncAddress()
    {
        CurrentBar.Sync(Current);
        SyncWindow();
        SyncStar();
    }

    private void SyncStar()
    {
        CurrentBar.SetStar(Current);
        if (Dual) (rightActive ? primaryBar : secondaryBar).SetStar(peer);
    }
}
