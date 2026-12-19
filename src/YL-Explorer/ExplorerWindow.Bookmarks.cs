namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private BookmarkLayout bookmarkLayout = new();
    private BookmarkBar.Sidebar? sidebar;
    private VScrollBar? treeScroll;
    private HScrollBar? treeAcross;
    private int horizontalWheelRemainder;
    private bool layingOutTree;
    private int wheelRemainder;
    private bool SideBookmarks => showBookmarks && bookmarkLayout.OnLeft;
    private bool TreeVisible => showTree && !left.Panel1Collapsed;
    private bool BookmarksVisible => showBookmarks && (!bookmarkLayout.OnLeft || TreeVisible);

    private void ArrangeBookmarkPane()
    {
        navigation.Visible = showTree;
        if (!SideBookmarks)
        {
            if (sidebar == null) return;
            navigation.RowsChanged -= ShellScrolled;
            navigation.WatchScrolling(false);
            left.Panel1.SizeChanged -= NavigationResized;
            treeScroll?.Dispose();
            treeScroll = null;
            treeAcross?.Dispose();
            treeAcross = null;
            wheelRemainder = horizontalWheelRemainder = 0;
            sidebar.Dispose();
            sidebar = null;
            navigation.Dock = DockStyle.Fill;
            return;
        }

        if (sidebar == null)
        {
            navigation.Dock = DockStyle.None;
            sidebar = new BookmarkBar.Sidebar(bookmarks, bookmarkLayout.Collapsed);
            treeScroll = new VScrollBar { TabStop = false, Visible = false, AccessibleName = "左侧导航滚动条" };
            treeScroll.HandleCreated += (sender, _) => AppTheme.StyleExplorerControl((Control)sender!);
            treeScroll.Scroll += (_, e) => PositionRows(e.NewValue);
            treeAcross = new HScrollBar { TabStop = false, Visible = false, AccessibleName = "左侧导航横向滚动条" };
            treeAcross.HandleCreated += (sender, _) => AppTheme.StyleExplorerControl((Control)sender!);
            treeAcross.ValueChanged += (_, _) => PositionRows();
            sidebar.RowsChanged += () =>
            {
                if (sidebar == null || closing) return;
                if (bookmarkLayout.Collapsed != sidebar.Collapsed)
                {
                    bookmarkLayout = bookmarkLayout with { Collapsed = sidebar.Collapsed };
                    QueueSave();
                }
                PositionRows();
            };
            sidebar.ScrollBy += ScrollByRows;
            sidebar.AfterSelect += (_, e) =>
            {
                if (e.Action == TreeViewAction.ByKeyboard && e.Node != null)
                {
                    var y = sidebar.Top + e.Node.Bounds.Top;
                    if (y < 0) ScrollByRows(-((sidebar.ItemHeight - 1 - y) / sidebar.ItemHeight));
                    if (y + sidebar.ItemHeight > left.Panel1.Height)
                        ScrollByRows(1 + (y + sidebar.ItemHeight - left.Panel1.Height - 1) / sidebar.ItemHeight);
                }
            };
            left.Panel1.Controls.Add(sidebar);
            sidebar.BringToFront();
            left.Panel1.Controls.Add(treeScroll);
            treeScroll.BringToFront();
            left.Panel1.Controls.Add(treeAcross);
            treeAcross.BringToFront();
            left.Panel1.SizeChanged += NavigationResized;
            navigation.RowsChanged += ShellScrolled;
            navigation.WatchScrolling(true);
        }
        PositionRows();
    }

    private void NavigationResized(object? sender, EventArgs e) => PositionRows();

    private void ShellScrolled(NavigationTree.ScrollState state, bool rangeChanged)
    {
        if (sidebar == null || treeScroll == null || treeAcross == null || !TreeVisible) return;
        int native = state.Position;
        // The native tree can pan to a selection on its own. Keep the shared
        // offset stable, without laying out either tree on every wheel step.
        if (!rangeChanged)
        {
            int column = treeAcross.Value + navigation.Left;
            if (state.Column != column) navigation.ScrollToColumn(column);
            if (navigation.Top == 0)
            {
                treeScroll.Value = Math.Min(treeScroll.Maximum, sidebar.RowCount + native);
                return;
            }
            if (native == 0) return;
        }
        // Restoring a folder and opening a bookmark both make the Shell scroll
        // to its selection asynchronously. Keep visible bookmarks in place
        // unless the user is navigating inside the Shell tree.
        if (treeScroll.Value >= sidebar.RowCount || (navigation.ContainsFocus && native != 0))
            PositionRows(sidebar.RowCount + native);
        else PositionRows();
    }

    // The two trees share a viewport. Keep both scrollbars on its edges even
    // when enough bookmarks are expanded to push the Shell below the fold.
    private void PositionRows(int? requested = null)
    {
        if (layingOutTree || closing || sidebar == null || treeScroll == null || treeAcross == null || left.Panel1Collapsed) return;
        layingOutTree = true;
        try
        {
            var host = left.Panel1.ClientSize;
            int row = sidebar.ItemHeight, count = sidebar.RowCount;
            int top = ScalePx(5), inset = ScalePx(4);
            var shell = navigation.ScrollMetrics();
            int total = count + shell.Count;
            int verticalBar = SystemInformation.VerticalScrollBarWidth;
            int page = Math.Max(1, (host.Height - top) / row);
            int gutter = total > page ? verticalBar : 0;
            // Give both trees at least the width of the bookmarks. The Shell's
            // native range then measures only the extra width of deeper folders.
            int bookmarkWidth = sidebar.ContentWidth + inset;
            int horizontalBar = SystemInformation.HorizontalScrollBarHeight;
            int pageWithBar = Math.Max(1, (host.Height - top - horizontalBar) / row);
            int gutterWithBar = total > pageWithBar ? verticalBar : 0;
            int shellWidth = bookmarkWidth > host.Width - gutter ? bookmarkWidth + gutterWithBar : host.Width;
            if (navigation.Width != shellWidth)
            {
                navigation.Width = shellWidth;
                shell = navigation.ScrollMetrics();
            }
            int sharedTravel = shellWidth - host.Width;
            int maxX = sharedTravel + shell.MaxX;
            int horizontal = 0;
            if (maxX > 0)
            {
                horizontal = horizontalBar;
                page = pageWithBar;
                gutter = gutterWithBar;
            }
            int width = Math.Max(1, host.Width - gutter);
            treeAcross.Maximum = width - 1 + maxX;
            treeAcross.LargeChange = width;
            treeAcross.SmallChange = ScalePx(16);
            treeAcross.Value = Math.Min(treeAcross.Value, maxX);
            if (horizontal > 0) treeAcross.SetBounds(0, host.Height - horizontal, width, horizontal);
            treeAcross.Visible = horizontal > 0;
            int offset = Math.Clamp(requested ?? treeScroll.Value, 0, Math.Max(0, total - page));
            int visible = Math.Max(0, count - offset);
            treeScroll.Maximum = Math.Max(0, total - 1);
            treeScroll.LargeChange = page;
            treeScroll.Value = offset;
            if (gutter > 0) treeScroll.SetBounds(host.Width - gutter, 0, gutter, Math.Max(0, host.Height - horizontal));
            treeScroll.Visible = gutter > 0;
            // Clip complete rows at the same inset as the Shell's first row.
            int hidden = (count - visible) * row;
            int shift = treeAcross.Value;
            var bounds = new Rectangle(inset - shift, top - hidden, Math.Max(1, width - inset + maxX), count * row);
            if (sidebar.Bounds != bounds)
            {
                sidebar.Bounds = bounds;
                sidebar.Region = hidden == 0 ? null : new Region(new Rectangle(0, hidden, bounds.Width, visible * row));
            }
            if (showTree)
            {
                int y = visible * row;
                // Cover the native track if present, otherwise reserve space for ours.
                int reserve = shell.MaxX > 0 ? 0 : horizontal;
                int pan = Math.Min(shift, sharedTravel);
                navigation.SetBounds(-pan, y, shellWidth, Math.Max(top + row + horizontal, host.Height - y - reserve));
                int target = Math.Max(0, offset - count);
                if (shell.Position != target) navigation.ScrollToRow(target);
                // Selecting the first visible row can also change the native X position.
                if (shell.MaxX > 0) navigation.ScrollToColumn(shift - pan);
            }
        }
        finally { layingOutTree = false; }
    }

    private void ScrollByRows(int delta)
    {
        if (treeScroll != null) PositionRows(treeScroll.Value + delta);
    }

    private bool ScrollSidebar(Message wheel)
    {
        if (!TreeVisible || sidebar == null || (wheel.WParam & 8) != 0 ||
            !left.Panel1.RectangleToScreen(left.Panel1.ClientRectangle).Contains(new Point(unchecked((int)wheel.LParam))))
            return false;
        int delta = (short)(wheel.WParam >> 16);
        if ((wheel.WParam & 4) != 0)
        {
            if (treeAcross is not { Visible: true }) return false;
            horizontalWheelRemainder -= delta * ScalePx(48);
            treeAcross.Value = Math.Clamp(treeAcross.Value + horizontalWheelRemainder / 120,
                0, treeAcross.Maximum + 1 - treeAcross.LargeChange);
            horizontalWheelRemainder %= 120;
            return true;
        }
        if (treeScroll is not { Visible: true }) return false;
        int lines = SystemInformation.MouseWheelScrollLines;
        if (lines < 0) lines = treeScroll.LargeChange;
        bool inShell = TreeVisible && navigation.Top == 0;
        if (inShell && navigation.ScrollWheel(wheel, delta > 0 ? (delta * lines + 119) / 120 : 0))
        {
            wheelRemainder = 0;
            return true;
        }
        wheelRemainder -= delta * lines;
        int start = inShell ? sidebar.RowCount + navigation.ScrollMetrics().Position : treeScroll.Value;
        if (Math.Abs(wheelRemainder) >= 120) PositionRows(start + wheelRemainder / 120);
        wheelRemainder %= 120;
        return true;
    }
}
