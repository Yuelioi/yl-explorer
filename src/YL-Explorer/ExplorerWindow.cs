using System.Diagnostics;
using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerWindow : Form, IMessageFilter
{
    internal sealed class FolderTab(string location, bool pinned, bool expand)
    {
        public string Location = location, Name = InitialName(location);
        public bool Pinned = pinned, Expand = expand;
        public ExplorerPane? Pane;
        public string? SearchQuery, SearchDraft, Reveal;
        public int RevealRequest;
        public readonly string Id = Guid.NewGuid().ToString("N");
        public long SelectionRevision;
    }

    private readonly List<FolderTab> tabs = [];
    private readonly Stack<SavedTab> closed = new();
    private readonly List<Favorite> favorites;
    private readonly ExplorerSession? session;
    private readonly Icon? appIcon = Icon.ExtractIcon(Application.ExecutablePath, 0, SystemInformation.IconSize.Width);
    private readonly TabStrip strip = new();
    private readonly NavigationTree navigation = new() { Dock = DockStyle.Fill, BackColor = Color.White };
    private readonly PreviewPane preview = new() { Dock = DockStyle.Fill };
    private readonly DetailsPane details = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly CommandRibbon ribbon = new();
    private readonly SplitContainer left = Split(FixedPanel.Panel1), right = Split(FixedPanel.Panel2);
    private readonly BookmarkBar bookmarks;
    private readonly TableLayoutPanel layout = new() { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 2 };
    private readonly ColumnStyle railColumn = new(SizeType.Absolute, 0);
    private readonly Button navigationToggle, previewToggle;
    private bool showBookmarks = true, showPreview = true, showTree = true, showDetails, arranging, previewQueued;
    private bool preferRightInCompact;
    private bool Compact => left.Width < ScalePx(Dual ? 1080 : 800);
    private bool CanShowSidePanes => !Dual || left.Width >= ScalePx(740);
    private bool PreviewVisible => showPreview && !right.Panel2Collapsed;
    private bool DetailsVisible => showDetails && !right.Panel2Collapsed;
    private int previewWidth = 360, navigationWidth = 220;
    private readonly Panel content = new() { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(0, 3, 0, 0) };
    private readonly ToolStripStatusLabel status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolTip tips = new();
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 650 };
    private readonly System.Windows.Forms.Timer followTimer = new() { Interval = 250 };
    private ContextMenuStrip? popup;
    private int selected = -1;
    private readonly bool smoke;
    private readonly string? workspacePath;
    private bool restoreTabs = true, started, closing, startupCreating;
    private FolderTab? Current => selected >= 0 && selected < tabs.Count ? tabs[selected] : null;
    private ExplorerPane? Active => Current?.Pane;

    public ExplorerWindow(string[] locations, bool smoke, LaunchMode mode, string? workspacePath = null,
        ExplorerSession? session = null)
    {
        this.smoke = smoke;
        this.session = session;
        favorites = session?.Favorites ?? [];
        this.workspacePath = workspacePath ?? (smoke ? null : Workspace.DefaultPath);
        Text = "月离文件管理器 · YL-Explorer";
        // Keep the 96-DPI design size until all child controls have been added.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9F);
        Size = new Size(1240, 740);
        MinimumSize = new Size(600, 390);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = appIcon;
        if (smoke) { ShowInTaskbar = false; Opacity = 0; }
        BackColor = TabStrip.Bar;
        strip.Tools += ShowTools;
        strip.SelectTab += Select;
        strip.CloseTab += CloseTabAt;
        strip.NewTab += NewTab;
        strip.MoveTab += MoveTab;
        strip.DetachTab += (index, point) => DetachTab(index, point);
        strip.TransferTab += TransferTab;
        strip.OpenDropped += OpenDropped;
        strip.TabMenu += ShowTabMenu;
        navigation.Browse += (path, newTab) =>
        {
            followTimer.Stop();
            GoTo(path, newTab);
        };
        navigation.VisibleChanged += (_, _) => QueueFolderFollow();
        followTimer.Tick += (_, _) =>
        {
            followTimer.Stop();
            if (CanFollowFolder && Active?.FolderPath is string folder) navigation.Follow(folder);
        };
        bookmarks = new BookmarkBar(favorites);
        bookmarks.OpenRequested += GoTo;
        bookmarks.OpenGroupRequested += OpenBookmarkGroup;
        bookmarks.ManageRequested += ShowFavorites;
        bookmarks.Changed += BookmarksChanged;
        bookmarks.Notice += notice => status.Text = notice;
        ribbon.Invoked += RunCommand;
        ribbon.FileMenu += ShowFileMenu;
        ribbon.Changed += () => { ArrangePanes(); UpdateCommands(); QueueSave(); };

        primaryBar = new PaneBar(this, false);
        secondaryBar = new PaneBar(this, true);
        navigationToggle = NavigationAction(FluentIcons.PanelLeft16, "显示或隐藏导航窗格（Alt+N）", ToggleTree);
        previewToggle = NavigationAction(FluentIcons.PanelRight16, "显示或隐藏预览窗格（Alt+P）", TogglePreview);
        splitToggle = NavigationAction(FluentIcons.SplitVertical16, "切换双栏", ToggleSplit);
        header.Dock = DockStyle.Fill;
        InitializeColumns();
        var footer = new StatusStrip { SizingGrip = false, BackColor = Color.FromArgb(248, 250, 253), Dock = DockStyle.Fill };
        footer.Items.Add(status);
        layout.ColumnStyles.Add(railColumn);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, BookmarkBar.LogicalHeight));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ribbon.PreferredLogicalHeight));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        status.TextChanged += (_, _) => layout.RowStyles[4].Height = string.IsNullOrEmpty(status.Text) ? 0 : ScalePx(24);
        left.Panel1.Controls.Add(navigation);
        left.Panel2.Controls.Add(right);
        right.Panel2.Controls.Add(preview);
        right.Panel2.Controls.Add(details);
        left.SizeChanged += (_, _) =>
        {
            bool treeHidden = left.Panel1Collapsed, sideHidden = right.Panel2Collapsed;
            bool couldShowSides = navigationToggle.Enabled;
            ArrangePanes();
            if (started && (treeHidden != left.Panel1Collapsed || sideHidden != right.Panel2Collapsed))
                RefreshPreview();
            else if (started && couldShowSides != CanShowSidePanes) UpdateCommands();
        };
        TrackSplitter(left, () => navigationWidth = (int)Math.Round(left.Panel1.Width * 96d / DeviceDpi));
        TrackSplitter(right, () => previewWidth = (int)Math.Round(right.Panel2.Width * 96d / DeviceDpi));
        // Only the file area shares its row with vertical tabs.
        void AddFullRow(Control control, int row)
        {
            control.Margin = Padding.Empty;
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 2);
        }
        AddFullRow(bookmarks, 0);
        AddFullRow(ribbon, 1);
        AddFullRow(header, 2);
        left.Margin = strip.Rail.Margin = Padding.Empty;
        layout.Controls.Add(strip.Rail, 0, 3);
        layout.Controls.Add(left, 1, 3);
        AddFullRow(footer, 4);
        Controls.AddRange([layout, strip]);
        strip.ResizeRail += width => SetTabLayout(tabLayout with { Width = width });
        ResumeLayout(true);
        InitializeFrame();

        void SizeInputs()
        {
            int height = new[] { primaryBar, secondaryBar }.Max(b => Math.Max(b.Search.InputHeight, b.Address.LineHeight));
            layout.RowStyles[2].Height = Math.Max(ScalePx(24), height + ScalePx(6)) + ScalePx(6);
            foreach (var b in new[] { primaryBar, secondaryBar })
            {
                b.Search.PerformLayout();
                b.PathBox.PerformLayout();
            }
        }
        primaryBar.FontChanged += (_, _) => SizeInputs();
        secondaryBar.FontChanged += (_, _) => SizeInputs();

        // Recompute absolute sizes from logical units, not the rounded result of the previous
        // monitor. Wait for the child HWNDs and their fonts to finish changing DPI.
        void ApplyDisplayMetrics()
        {
            if (closing || Disposing || IsDisposed) return;
            layout.SuspendLayout();
            header.SuspendLayout();
            try
            {
                bookmarks.ApplyDisplayMetrics(Font, ScalePx(16));
                primaryBar.Metrics();
                secondaryBar.Metrics();
                content.Padding = second.Padding = new Padding(0, ScalePx(3), 0, 0);
                columns.SplitterWidth = ScalePx(7);
                left.SplitterWidth = right.SplitterWidth = ScalePx(5);
                preview.ApplyDisplayMetrics(DeviceDpi);
                details.ApplyDisplayMetrics(DeviceDpi);
            }
            finally { header.ResumeLayout(true); layout.ResumeLayout(true); }
            SizeInputs();
            ArrangeFrame();
            ArrangePanes();
        }
        Load += (_, _) => ApplyDisplayMetrics();
        DpiChanged += (_, _) => BeginInvoke(ApplyDisplayMetrics);

        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Persist(); };
        ResizeEnd += (_, _) => QueueSave();
        Shown += (_, _) =>
        {
            if (smoke || session != null) return;
            Restore(locations, mode);
        };
    }

    protected override bool ShowWithoutActivation => smoke;

    private static SplitContainer Split(FixedPanel fixedPanel) => new PaneSplit()
    {
        Dock = DockStyle.Fill, FixedPanel = fixedPanel, SplitterWidth = 5, TabStop = false,
        BackColor = Color.White
    };

    private sealed class PaneSplit : SplitContainer
    {
        public PaneSplit() => ResizeRedraw = true;

        // Keep the full drag target, but draw a single rule instead of a dotted focus rectangle.
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Panel1Collapsed || Panel2Collapsed) return;
            if (FixedPanel == FixedPanel.None)
            {
                var bounds = SplitterRectangle;
                int width = LogicalToDeviceUnits(2);
                int center = bounds.Left + (bounds.Width - width) / 2;
                using var rule = new SolidBrush(Focused && ShowFocusCues ? AppTheme.Accent :
                    AppTheme.Dark ? Color.Gray : Color.FromArgb(154, 168, 185));
                e.Graphics.FillRectangle(rule, center, 0, width, Height);
                return;
            }
            var color = Focused && ShowFocusCues ? SystemColors.Highlight : AppTheme.Line;
            using var pen = new Pen(color);
            int x = Panel1.Right + SplitterWidth / 2;
            e.Graphics.DrawLine(pen, x, 0, x, ClientSize.Height);
        }
    }

    private int ScalePx(int value) => (int)Math.Round(value * DeviceDpi / 96d);

    // WinForms also raises SplitterMoved while resizing the window. Only a user adjustment
    // should replace the preferred width in the workspace.
    private void TrackSplitter(SplitContainer split, Action commit)
    {
        Size? dragSize = null;
        split.SplitterMoving += (_, _) => dragSize = split.ClientSize;
        split.SplitterMoved += (_, _) =>
        {
            bool adjusted = dragSize == split.ClientSize;
            dragSize = null;
            if (!adjusted || arranging || arrangingSplit || !started || split.Panel1Collapsed || split.Panel2Collapsed) return;
            commit();
            QueueSave();
        };
    }

    private void ArrangePanes()
    {
        if (arranging || left.Width < ScalePx(500)) return;
        arranging = true;
        try
        {
            // Keep saved pane choices independent of the space available at this instant.
            if (!Compact) preferRightInCompact = false;
            bool sideVisible = CanShowSidePanes && (showPreview || showDetails) &&
                (!Compact || !showTree || preferRightInCompact);
            bool leftVisible = CanShowSidePanes && showTree && (!Compact || !sideVisible);
            navigationToggle.Enabled = previewToggle.Enabled = CanShowSidePanes;
            // SplitContainer checks both minima even when one panel is collapsed.
            if (!sideVisible) right.Panel2MinSize = 0;
            if (!leftVisible) left.Panel1MinSize = 0;
            left.Panel1Collapsed = !leftVisible;
            right.Panel2Collapsed = !sideVisible;
            preview.Visible = PreviewVisible;
            details.Visible = DetailsVisible;
            int fileMin = ScalePx(Dual ? 520 : 300), previewMin = ScalePx(200), treeMin = ScalePx(140);
            if (leftVisible)
            {
                left.Panel1MinSize = treeMin;
                left.Panel2MinSize = fileMin + (sideVisible ? previewMin + right.SplitterWidth : 0);
                left.SplitterDistance = Math.Clamp(ScalePx(navigationWidth), treeMin,
                    Math.Max(treeMin, left.Width - left.SplitterWidth - left.Panel2MinSize));
            }
            if (sideVisible && right.Width >= fileMin + previewMin + right.SplitterWidth)
            {
                right.Panel1MinSize = fileMin;
                right.Panel2MinSize = previewMin;
                right.SplitterDistance = Math.Clamp(right.Width - right.SplitterWidth - ScalePx(previewWidth),
                    fileMin, right.Width - right.SplitterWidth - previewMin);
            }
            bool topBookmarks = showBookmarks && !bookmarkLayout.OnLeft;
            layout.RowStyles[0].Height = topBookmarks ? ScalePx(BookmarkBar.LogicalHeight) : 0;
            layout.RowStyles[1].Height = ScalePx(ribbon.PreferredLogicalHeight);
            bookmarks.Visible = topBookmarks;
            ArrangeBookmarkPane();
            ArrangeColumns();
            guide?.PositionAtTarget();
            SetPaneState(navigationToggle, TreeVisible, Options.WithHint("导航窗格", "Alt+N"));
            SetPaneState(previewToggle, PreviewVisible, Options.WithHint("预览窗格", "Alt+P"));
        }
        finally { arranging = false; }
    }

    private void ToggleBookmarks()
    {
        showBookmarks = !BookmarksVisible;
        if (SideBookmarks)
        {
            showTree = true;
            preferRightInCompact = false;
        }
        ArrangePanes(); RefreshPreview(); UpdateCommands(); QueueSave();
    }

    private void TogglePreview()
    {
        if (!CanShowSidePanes) return;
        showPreview = !PreviewVisible;
        showDetails = false;
        preferRightInCompact = Compact && showPreview;
        ArrangePanes(); RefreshPreview(); QueueSave();
    }

    private void ToggleDetails()
    {
        if (!CanShowSidePanes) return;
        showDetails = !DetailsVisible;
        showPreview = false;
        preferRightInCompact = Compact && showDetails;
        ArrangePanes(); RefreshPreview(); QueueSave();
    }

    private void ToggleTree()
    {
        if (!CanShowSidePanes) return;
        showTree = !TreeVisible;
        preferRightInCompact = false;
        ArrangePanes(); RefreshPreview(); QueueSave();
    }

    private void RefreshPreview()
    {
        if (closing || !IsHandleCreated) return;
        if (previewQueued) return;
        preview.ClearPreview();
        details.Reset();
        previewQueued = true;
        BeginInvoke(() =>
        {
            previewQueued = false;
            if (closing) return;
            UpdateCommands();
            if (PreviewVisible) preview.Display(Active?.SelectedFile());
            if (DetailsVisible) details.Display(Active);
        });
    }

    private void GoTo(string path, bool newTab)
    {
        if (newTab || Active == null) OpenTab(path, false);
        else if (Active.Results != null || !Same(Active.FolderPath, path)) Active.Navigate(path, false);
        else { SyncAddress(); Active.FocusFiles(); }
    }

    private void SetPaneState(Button button, bool visible, string label)
    {
        string action = (visible ? "隐藏" : "显示") + label;
        if (closing) return;
        button.BackColor = visible ? AppTheme.Selection : AppTheme.Paper;
        button.ForeColor = visible ? AppTheme.Accent : NavigationButton.Ink;
        if (button.AccessibleName != action) tips.SetToolTip(button, button.AccessibleName = action);
    }

    private NavigationButton NavigationAction(string text, string label, Action click)
    {
        var button = new NavigationButton(text, label) { Dock = DockStyle.Fill };
        button.Click += (_, _) => click();
        tips.SetToolTip(button, label);
        return button;
    }

    private void Restore(string[] args, LaunchMode mode)
    {
        var (saved, recovered) = workspacePath is null ? (Workspace.Empty, false) : Workspace.Read(workspacePath);
        LoadState(args, mode, saved, recovered);
    }

    internal void LoadState(string[] args, LaunchMode mode, Workspace saved, bool recovered, FolderTab? incoming = null)
    {
        restoreTabs = saved.RestoreTabs;
        SetPreferences(saved.Options ?? Preferences.Default);
        if (session == null) favorites.AddRange(saved.Favorites);
        showBookmarks = saved.ShowBookmarks;
        bookmarkLayout = saved.BookmarkPane ?? new();
        SetTabLayout(saved.TabPane ?? new());
        showPreview = saved.ShowPreview;
        showTree = saved.ShowTree;
        showDetails = !showPreview && saved.ShowDetails;
        ribbon.SetCollapsed(saved.CollapseRibbon);
        navigationWidth = Math.Clamp(saved.NavigationWidth, 140, 3200);
        previewWidth = Math.Clamp(saved.PreviewWidth, 200, 6400);
        bookmarks.RefreshItems();
        ArrangePanes();
        // A launch can select either saved partner. Route it through the live split
        // just like a request received from another process, after restoring both sides.
        bool restoreSplit = incoming == null && saved.RestoreTabs && saved.Split != null && saved.Tabs.Length > 1;
        void OpenRequestedLocations()
        {
            foreach (var path in args.Take(Workspace.MaxTabs)) AddExternal(path, mode, startup: true);
        }
        startupCreating = true;
        try
        {
            if (incoming != null) tabs.Add(incoming);
            else if (saved.RestoreTabs)
                foreach (var t in saved.Tabs)
                    tabs.Add(new FolderTab(t.Path, t.Pinned, false) { SearchQuery = t.Query });
            if (tabs.Count > 0)
                selected = Math.Clamp(saved.Selected, 0, tabs.Count - 1);
            if (!restoreSplit) OpenRequestedLocations();
            if (tabs.Count == 0) tabs.Add(new FolderTab(Options.Home, false, false));
        }
        finally { startupCreating = false; }
        started = true;
        using var update = new SplitUpdate(this);
        Select(Math.Max(0, selected));
        if (restoreSplit)
        {
            RestoreSplit(saved);
            OpenRequestedLocations();
        }
        if (recovered) status.Text = "已尝试从备份恢复上次的标签和书签。";
    }

    internal void AcceptLaunch(string? path, LaunchMode mode = LaunchMode.Open)
    {
        if (closing) return;
        if (path != null) AddExternal(path, mode);
        RestoreWindow();
    }

    private void AddExternal(string path, LaunchMode mode, bool startup = false)
    {
        string? reveal = null;
        if (mode == LaunchMode.Select)
        {
            reveal = path;
            path = Path.GetDirectoryName(path)!;
        }
        else if (Path.IsPathFullyQualified(path) && File.Exists(path))
        {
            RevealFile(path, true);
            return;
        }
        int existing = tabs.FindIndex(t => t.SearchQuery == null && Same(t.Location, path));
        if (Options.ReuseExternal && existing >= 0)
        {
            var tab = tabs[existing];
            Select(existing);
            if (reveal == null) return;
            // Restored tabs may still be waiting for their first native view.
            if (tab.Pane is null or { Navigating: true }) tab.Reveal = reveal;
            else RevealChild(tab, reveal);
        }
        else if (!startup && mode == LaunchMode.ShellFolder) GoTo(path, false);
        else OpenTab(path, startup && mode == LaunchMode.Open, reveal: reveal);
    }

    private ExplorerPane? OpenTab(string initialLocation, bool expandVariables = true, bool pinned = false,
        string? query = null, string? reveal = null)
    {
        if (tabs.Count >= Workspace.MaxTabs)
        {
            status.Text = $"已打开 {Workspace.MaxTabs} 个标签，请先关闭一个。";
            return null;
        }
        var model = new FolderTab(initialLocation, pinned, expandVariables) { SearchQuery = query, Reveal = reveal };
        int index = !startupCreating && Options.PlaceNext && Current != null ? selected + 1 : tabs.Count;
        if (selected >= index) selected++;
        tabs.Insert(index, model);
        Select(index);
        return model.Pane;
    }

    private void Select(int index)
    {
        if (index < 0 || index >= tabs.Count) return;
        if (tabs[index] == peer) { ActivateSide(!rightActive, true); return; }
        switching = true;
        try { ShowTab(index); }
        finally { switching = false; }
    }

    private void ShowTab(int index)
    {
        if (Current != tabs[index]) viewRevision++;
        var old = Active;
        selected = index;
        if (startupCreating) return;
        var host = Host(rightActive);
        status.Text = "";
        SyncAddress();
        var tab = tabs[index];
        if (tab.Pane is null)
        {
            var pane = new ExplorerPane(!smoke) { Dock = DockStyle.Fill, BackColor = AppTheme.Paper };
            tab.Pane = pane;
            pane.Enter += (_, _) =>
            {
                if (pane.FindForm() is ExplorerWindow w && w.peer == tab) w.ActivateSide(!w.rightActive);
            };
            pane.SelectionChanged += () =>
            {
                tab.SelectionRevision++;
                if (pane.FindForm() is ExplorerWindow w && w.Current == tab) w.RefreshPreview();
            };
            pane.FolderChanged += () =>
            {
                if (!Same(pane.FolderPath, tab.Location) || tab.SearchQuery != pane.Results?.Query)
                    tab.SearchDraft = null;
                if (pane.FolderPath != null) tab.Location = pane.FolderPath;
                tab.SearchQuery = pane.Results?.Query;
                tab.Name = pane.DisplayName;
                if (pane.FindForm() is not ExplorerWindow w) return;
                if (w.Current == tab)
                {
                    w.viewRevision++;
                    w.status.Text = "";
                    w.SyncAddress();
                    w.RefreshPreview();
                    if (!w.navigation.ContainsFocus) w.FocusAfterNavigation(pane);
                }
                else if (w.peer == tab) (w.rightActive ? w.primaryBar : w.secondaryBar).Sync(tab);
                if (tab.Reveal is { } target)
                {
                    tab.Reveal = null;
                    w.RevealChild(tab, target);
                }
                w.RedrawTabs(); w.QueueSave();
            };
            pane.NavigationFailed += error =>
            {
                tab.Reveal = null;
                if (pane.FindForm() is ExplorerWindow w && w.Current == tab) w.status.Text = error;
            };
            host.Controls.Add(pane);
            pane.Show();
            pane.BringToFront();
            if (AppTheme.Dark) pane.Update();
            if (tab.SearchQuery != null) pane.Search(new FolderSearch(tab.Location, tab.SearchQuery));
            else pane.Navigate(tab.Location, tab.Expand);
            tab.Expand = false;
        }
        else
        {
            if (tab.Pane.Parent != host) host.Controls.Add(tab.Pane);
            tab.Pane.Show();
            tab.Pane.BringToFront();
            FocusAfterNavigation(tab.Pane);
        }
        if (old != null && old != Active && old != peer?.Pane) old.Hide();
        RefreshPreview();
        RedrawTabs(); QueueSave();
    }

    private void CloseTab() => CloseTabAt(selected);

    private void CloseTabAt(int index)
    {
        if (index < 0 || index >= tabs.Count) return;
        var old = tabs[index];
        if (old.Pinned) { status.Text = "请先取消固定，再关闭这个标签。"; return; }
        if (tabs.Count == 1 && Options.LastTab == LastTabAction.CloseWindow) { Close(); return; }
        using var update = Dual && (old == peer || old == Current) ? BeginSplitUpdate() : null;
        var active = BeforeRemoval(old);
        if (Workspace.ValidLocation(old.Location))
        {
            if (closed.Count >= Workspace.MaxTabs) TrimClosed();
            closed.Push(new SavedTab(old.Location, false, old.SearchQuery));
        }
        tabs.RemoveAt(index);
        old.Pane?.Dispose();
        selected = -1;
        if (tabs.Count == 0) { OpenTab(Options.Home, false); return; }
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
        if (closed.Count == 0) return;
        if (tabs.Count >= Workspace.MaxTabs) { Notify($"已打开 {Workspace.MaxTabs} 个标签，请先关闭一个。"); return; }
        var tab = closed.Pop();
        OpenTab(tab.Path, false, tab.Pinned, tab.Query);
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

    private void RedrawTabs() => strip.RefreshTabs(tabs.Select(t => (t.Name, t.Location, t.Pinned, t.SearchQuery != null)), selected);

    private void NavigateAddress(bool newTab = false)
    {
        if (Current is not { } tab) return;
        string path = Environment.ExpandEnvironmentVariables(address.Text.Trim().Trim('"'));
        if (string.IsNullOrEmpty(path)) { crumbs.EndEdit(); return; }
        if (path == "此电脑") path = ExplorerPane.ThisPc;
        else if (tab.Location.StartsWith("::{", StringComparison.Ordinal) && Same(tab.Name, path)) path = tab.Location;
        else if (path.Length == 2 && char.IsAsciiLetter(path[0]) && path[1] == ':') path += "\\";
        else if (!Path.IsPathFullyQualified(path) && !path.StartsWith("::{", StringComparison.Ordinal) &&
            !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(tab.Location))
        {
            try { path = Path.GetFullPath(path, tab.Location); }
            catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
            { status.Text = "地址无效，请检查路径。"; return; }
        }
        if (Path.IsPathFullyQualified(path) && File.Exists(path)) RevealFile(path, newTab);
        else GoTo(path, newTab);
    }

    private void ToggleFavorite()
    {
        if (Current is not { } tab || !Workspace.ValidLocation(tab.Location)) return;
        if (bookmarks.Tree.Find(tab.Location) is { } existing) bookmarks.Remove(existing);
        else
        {
            string name = Favorite.Shorten(tab.SearchQuery == null ? tab.Name : InitialName(tab.Location));
            bookmarks.AddTab(new Favorite(tab.Location, name), bookmarks.Tree.Root);
        }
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
        using var dialog = new BookmarkManager(bookmarks, SaveWorkspace);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Picked is not { } picked) return;
        if (picked.IsGroup) OpenBookmarkGroup(picked.Locations());
        else GoTo(picked.Path, dialog.NewTab);
    }

    private void OpenBookmarkGroup(string[] paths)
    {
        if (paths.Length == 0) return;
        var missing = paths.Where(path => !HasLocation(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (tabs.Count + missing.Length > Workspace.MaxTabs)
        { Notify($"还需 {missing.Length} 个空位，请先关闭一些标签。"); return; }
        foreach (var path in missing) tabs.Add(new FolderTab(path, false, false));
        Select(tabs.FindIndex(t => t.SearchQuery == null && Same(t.Location, paths[0])));
    }

    private void ToggleTabRail() => SetTabLayout(tabLayout with { IconsOnly = !tabLayout.IconsOnly });

    private void ShowTabMenu(int index)
    {
        if (index < 0 || index >= tabs.Count) return;
        var tab = tabs[index];
        var menu = CreateMenu();
        menu.Items.Add(MenuItem(tab.Pinned ? "取消固定" : "固定标签", () => { tab.Pinned = !tab.Pinned; RedrawTabs(); QueueSave(); }));
        menu.Items.Add(MenuItem("复制标签", () => OpenTab(tab.Location, false, query: tab.SearchQuery)));
        menu.Items.Add(MenuItem("在右侧分栏打开", () => SplitWith(tab)));
        if (Dual) menu.Items.Add(MenuItem("退出双栏", EndSplit));
        menu.Items.Add(MenuItem("移到新窗口", () => DetachTab(index), session != null && tabs.Count > 1));
        if (session is { Windows.Count: > 1 })
        {
            var move = new ToolStripMenuItem("移到其他窗口");
            foreach (var target in session.Windows.Where(w => w != this))
            {
                string label = Escape(target.Current?.Name ?? "月离文件管理器") + $"（{target.tabs.Count} 个标签）";
                move.DropDownItems.Add(MenuItem(label, () =>
                {
                    if (!target.IsDisposed && !target.closing) TransferTab(tabs.IndexOf(tab), target, target.tabs.Count);
                }, target.tabs.Count < Workspace.MaxTabs));
            }
            menu.Items.Add(move);
        }
        if (Workspace.ValidLocation(tab.Location))
            menu.Items.Add(bookmarks.SaveTabMenu(new Favorite(tab.Location,
                Favorite.Shorten(tab.SearchQuery == null ? tab.Name : InitialName(tab.Location)))));
        menu.Items.Add(MenuItem("复制路径", () => Copy(tab.Location)));
        if (tabLayout.OnLeft)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(MenuItem(tabLayout.IconsOnly ? "展开标签栏" : "收起标签栏", ToggleTabRail));
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MenuItem("关闭标签", () => CloseTabAt(index), !tab.Pinned));
        menu.Items.Add(MenuItem("关闭其他标签", () => CloseRange(index, false), tabs.Any(t => t != tab && !t.Pinned)));
        menu.Items.Add(MenuItem(tabLayout.OnLeft ? "关闭下方标签" : "关闭右侧标签",
            () => CloseRange(index, true), tabs.Skip(index + 1).Any(t => !t.Pinned)));
        menu.Items.Add(MenuItem("恢复关闭的标签", Reopen, closed.Count > 0));
        menu.Show(Cursor.Position);
    }

    private void ShowTools()
    {
        var menu = CreateMenu();
        menu.Items.Add(SettingsItem());
        var vertical = MenuItem("竖向标签栏", () => SetTabLayout(tabLayout with { OnLeft = !tabLayout.OnLeft }));
        vertical.Checked = tabLayout.OnLeft;
        menu.Items.Add(vertical);
        menu.Items.Add(new ToolStripSeparator());
        var split = MenuItem("双栏", ToggleSplit);
        split.Checked = Dual;
        split.ShortcutKeyDisplayString = Options.Hint(TabAction.Split);
        menu.Items.Add(split);
        var bar = MenuItem("书签栏", ToggleBookmarks);
        bar.Checked = BookmarksVisible;
        bar.ShortcutKeyDisplayString = Options.Hint(TabAction.ToggleBookmarks);
        menu.Items.Add(bar);
        var saved = new ToolStripMenuItem("书签");
        bookmarks.FillBookmarks(saved, menu, Current?.Location, ToggleFavorite);
        menu.Items.Add(saved);
        var tree = MenuItem("导航窗格", ToggleTree, CanShowSidePanes);
        tree.Checked = TreeVisible;
        if (Options.ShortcutsEnabled) tree.ShortcutKeyDisplayString = "Alt+N";
        menu.Items.Add(tree);
        var pane = MenuItem("预览窗格", TogglePreview, CanShowSidePanes);
        pane.Checked = PreviewVisible;
        if (Options.ShortcutsEnabled) pane.ShortcutKeyDisplayString = "Alt+P";
        menu.Items.Add(pane);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MenuItem("打开系统资源管理器", OpenSystemExplorer));
        menu.Items.Add(MenuItem("复制当前路径", () => { if (Current is not null) Copy(Current.Location); }, Current is not null));
        menu.Items.Add(MenuItem("在当前目录打开 PowerShell", OpenTerminal, Current is not null && Path.IsPathFullyQualified(Current.Location)));
        menu.Items.Add(new ToolStripSeparator());
        var restore = MenuItem("启动时恢复窗口和标签", ToggleRestore);
        restore.Checked = RestoreEnabled;
        menu.Items.Add(restore);
        menu.Items.Add(MenuItem("文件夹接管…", ConfigureRouting));
        menu.Items.Add(BuildExtensionsMenu());
        menu.Items.Add(MenuItem("关于", () => ShowSettings(SettingsPage.About)));
        menu.Show(strip, new Point(0, strip.Height));
    }

    private ToolStripMenuItem BuildExtensionsMenu()
    {
        var menu = new ToolStripMenuItem("扩展命令");
        string directory = CommandsDirectory;
        try
        {
            var (commands, invalid) = Extensions.Read(directory);
            var folder = Active?.FolderPath;
            bool hasSelection = Active?.Count(true) > 0;
            foreach (var command in commands)
            {
                bool enabled = command.UseSelection ? hasSelection : folder != null && Path.IsPathFullyQualified(folder);
                var item = MenuItem(Escape(command.Name), () => RunExtension(command), enabled);
                item.ShortcutKeyDisplayString = command.UseSelection ? "选中项目" : "当前文件夹";
                item.ToolTipText = command.Executable;
                menu.DropDownItems.Add(item);
            }
            if (invalid > 0) menu.DropDownItems.Add($"忽略 {invalid} 项无效配置").Enabled = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { menu.DropDownItems.Add("无法读取扩展目录").Enabled = false; }
        if (menu.DropDownItems.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(MenuItem("添加外部工具…", () =>
        {
            using var editor = new ToolEditor(directory);
            if (editor.ShowDialog(this) == DialogResult.OK)
                status.Text = $"已添加「{editor.ToolName}」。点击左上角的应用图标，在「扩展命令」中使用。";
        }));
        menu.DropDownItems.Add(MenuItem("打开配置目录", () =>
        {
            try { Directory.CreateDirectory(directory); OpenTab(directory, false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { status.Text = "无法打开配置目录：" + e.Message; }
        }));
        return menu;
    }

    private void RunExtension(Extensions.Command command)
    {
        try
        {
            if (Active == null) return;
            var start = Extensions.CreateLaunch(command, Active.FolderPath, command.UseSelection ? Active.SelectionPaths() : []);
            using var confirm = new ToolConfirmation(command, start);
            if (confirm.ShowDialog(this) != DialogResult.OK) return;
            using var proc = Process.Start(start);
            status.Text = "";
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 206)
        { status.Text = "路径总长度超过系统限制，请减少选中项目后再运行。"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException or
            InvalidOperationException or ArgumentException or NotSupportedException)
        { status.Text = "扩展命令未运行，请检查工具和所选路径。" + e.Message; }
    }

    private void ConfigureRouting() => ShowSettings(SettingsPage.Integration);

    private void OpenSystemExplorer()
    {
        string? path = Active?.FolderPath;
        Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            argument: path != null && Path.IsPathFullyQualified(path) ? path : null);
    }

    private void OpenTerminal()
    {
        string? path = Current?.Location;
        if (path is null || !Path.IsPathFullyQualified(path)) return;
        Start(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), path);
    }

    private void Start(string path, string? workingDirectory = null, string? argument = null)
    {
        try
        {
            var info = new ProcessStartInfo(path) { UseShellExecute = false };
            if (workingDirectory is not null) info.WorkingDirectory = workingDirectory;
            if (argument != null) info.ArgumentList.Add(argument);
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

    internal Workspace CaptureWorkspace()
    {
        var valid = tabs.Where(t => Workspace.ValidLocation(t.Location)).ToArray();
        int other = Array.IndexOf(valid, peer);
        var position = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        return new Workspace(valid.Select(t => new SavedTab(t.Location, t.Pinned, t.SearchQuery)).ToArray(),
            Math.Max(0, Array.IndexOf(valid, Current)), favorites.ToArray(), RestoreEnabled,
            showBookmarks, showPreview, previewWidth, navigationWidth, showTree, showDetails, ribbon.Collapsed,
            new WindowPlacement(position.X, position.Y, position.Width, position.Height, WindowState == FormWindowState.Maximized),
            Options: Options, Split: other >= 0 ? new SavedSplit(other, rightActive, splitPercent) : null,
            BookmarkPane: bookmarkLayout, TabPane: tabLayout);
    }

    private void SaveWorkspace()
    {
        if (session != null) session.Save(this, closing);
        else if (workspacePath != null) CaptureWorkspace().Save(workspacePath);
    }

    private void Persist()
    {
        if (!started || workspacePath is null) return;
        try { SaveWorkspace(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { status.Text = "无法保存标签和书签：" + e.Message; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;
        if (e.CloseReason == CloseReason.UserClosing && Options.ConfirmClose && tabs.Count > 1 &&
            session?.Exiting != true && !smoke && MessageBox.Show(this,
                $"关闭此窗口和其中的 {tabs.Count} 个标签？", "关闭窗口", MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK)
        { e.Cancel = true; return; }
        closing = true; saveTimer.Stop(); Persist();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closing = true;
            UnregisterFolder();
            followTimer.Dispose();
            saveTimer.Dispose();
            tips.Dispose();
            popup?.Dispose();
            captionFont.Dispose();
        }
        base.Dispose(disposing);
        if (disposing) appIcon?.Dispose();
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (Dual && m.Msg is 0x100 or 0x104 or 0x201 or 0x204 or 0x207 or 0x20B)
            RouteSide(m.HWnd);
        if (m.Msg is not (0x100 or 0x104 or 0x202 or 0x208 or 0x20A or 0x20B or 0x20C) ||
            !IsHandleCreated || (m.HWnd != Handle && !IsChild(Handle, m.HWnd))) return false;
        if (m.Msg is 0x202 or 0x208)
        {
            if (Active is { IsHandleCreated: true } pane && IsChild(pane.Handle, m.HWnd) &&
                (m.Msg == 0x208 ? Options.MiddleOpen :
                    Options.BlankUp && ModifierKeys == Keys.None && DoubleClickInList(m.HWnd, m.LParam)))
                FilePointer(pane, m.HWnd, m.LParam, m.Msg == 0x208);
            return false;
        }
        if (m.Msg == 0x20A)
        {
            const int control = 0x08, shift = 0x04;
            if ((m.WParam & (control | shift)) == control &&
                ZoomFileView(new Point(unchecked((int)m.LParam)), (short)(m.WParam >> 16))) return true;
            if (ScrollSidebar(m)) return true;
            if (navigation.TryScrollHorizontally(m)) return true;
            return strip.HandleWheel((short)((long)m.WParam >> 16), Cursor.Position);
        }
        if (m.Msg is 0x20B or 0x20C)
        {
            if (m.Msg == 0x20C) History(((long)m.WParam >> 16) == 1 ? ExplorerPane.Back : ExplorerPane.Forward);
            return true;
        }
        var mods = ModifierKeys;
        var key = (Keys)m.WParam.ToInt32();
        var files = Active;
        bool inView = files != null && files.IsHandleCreated && (m.HWnd == files.Handle || IsChild(files.Handle, m.HWnd));
        // Native inline rename is a real edit control. Its editing shortcuts and Escape belong to it.
        var targetClass = inView ? WindowClass(m.HWnd) : "";
        if (targetClass.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            targetClass.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase))
        {
            // WinForms still sees the last managed button as the dialog default.
            // Dispatch these keys to the native rename editor before dialog preprocessing.
            if (m.Msg != 0x100 || key is not (Keys.Enter or Keys.Escape)) return false;
            SendMessageW(m.HWnd, m.Msg, m.WParam, m.LParam);
            return true;
        }
        if (guide != null && key == Keys.Escape && mods == Keys.None && !address.Focused && !find.ContainsFocus)
        {
            EndGuide();
            return true;
        }
        if (HandleShortcut(key | mods)) return true;
        if (key == Keys.Delete && mods is Keys.None or Keys.Shift &&
            targetClass is "DirectUIHWND" or "SysListView32" &&
            files?.FolderPath is { } folder && Path.IsPathFullyQualified(folder))
        {
            // Ignore key repeats: after a deletion the Shell can select the next row.
            if ((m.LParam & (1 << 30)) == 0)
                DeleteSelection(files, permanent: mods == Keys.Shift, confirm: false);
            return true;
        }
        // Ctrl+D must not become a Shell delete when its bookmark binding is removed.
        if (key == Keys.D && mods == Keys.Control && (inView || navigation.ContainsFocus)) return true;
        return inView && files!.TranslateKey(m);
    }

    private bool HandleShortcut(Keys chord)
    {
        if (!Options.ShortcutsEnabled) return false;
        var key = chord & Keys.KeyCode;
        var mods = chord & Keys.Modifiers;
        if ((mods is Keys.Alt or Keys.Control) && key >= Keys.D1 && key <= Keys.D9)
        {
            int index = key == Keys.D9 ? tabs.Count - 1 : (int)key - (int)Keys.D1;
            Select(index); return true;
        }
        if (RunBinding(chord)) return true;
        switch (chord)
        {
            case Keys.Control | Keys.Oemcomma: ShowSettings(); return true;
            case Keys.Alt | Keys.N: ToggleTree(); return true;
            case Keys.Alt | Keys.P: TogglePreview(); return true;
            case Keys.Alt | Keys.Shift | Keys.P: ToggleDetails(); return true;
            case Keys.Control | Keys.F1: ribbon.SetCollapsed(!ribbon.Collapsed); return true;
            case Keys.Alt | Keys.F: ribbon.OpenFileMenu(); return true;
            case Keys.Alt | Keys.M: ShowTools(); return true;
            case Keys.Alt | Keys.H: ribbon.ShowPage(0); return true;
            case Keys.Alt | Keys.S: ribbon.ShowPage(1); return true;
            case Keys.Alt | Keys.V: ribbon.ShowPage(2); return true;
            case Keys.Control | Keys.Shift | Keys.N when !address.Focused && !find.ContainsFocus:
                RunCommand(FileCommand.NewFolder, ribbon); return true;
            case Keys.Control | Keys.Shift | Keys.C when !address.Focused && !find.ContainsFocus:
                RunCommand(FileCommand.CopyPaths, ribbon); return true;
            case Keys.Control | Keys.Enter when !address.Focused && !find.ContainsFocus:
                RunCommand(FileCommand.OpenTab, ribbon); return true;
            case Keys.Control | Keys.L: case Keys.Alt | Keys.D: case Keys.F4: crumbs.Edit(); return true;
            case Keys.Control | Keys.F: case Keys.Control | Keys.E: case Keys.F3: find.Edit(); return true;
            case Keys.F5: case Keys.Control | Keys.R: RefreshFolder(); return true;
            case Keys.Escape when Active?.Results != null && !address.Focused && !find.ContainsFocus:
                ClearSearch(); return true;
            case Keys.Control | Keys.Tab when Options.Enabled(TabAction.Next):
            case Keys.Control | Keys.Shift | Keys.Tab when Options.Enabled(TabAction.Previous):
                if (tabs.Count > 1)
                {
                    int step = (mods & Keys.Shift) != 0 ? -1 : 1;
                    Select((selected + step + tabs.Count) % tabs.Count);
                }
                return true;
            case Keys.Alt | Keys.Left: History(ExplorerPane.Back); return true;
            case Keys.Alt | Keys.Right: History(ExplorerPane.Forward); return true;
            case Keys.Alt | Keys.Up: History(ExplorerPane.ParentFolder); return true;
            default: return false;
        }
    }

    private static string WindowClass(nint window)
    {
        var name = new System.Text.StringBuilder(64);
        return GetClassName(window, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, System.Text.StringBuilder name, int length);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint window, int message, nint wParam, nint lParam);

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
        address.Text = Path.Combine(system, "__yl_explorer_missing_" + Guid.NewGuid().ToString("N"));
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

        using var restored = new ExplorerWindow([], true, LaunchMode.Open, stateFile);
        // Checking the final colours misses a white toolbar shown for just a few frames.
        bool tabsPainted = false, ribbonPainted = false, addressPainted = false;
        bool? firstFrameReady = null;
        restored.strip.Paint += (_, _) => tabsPainted = true;
        restored.ribbon.Paint += (_, _) => ribbonPainted = true;
        restored.primaryBar.PathBox.Paint += (_, _) => addressPainted = true;
        restored.Shown += (_, _) => firstFrameReady = tabsPainted && ribbonPainted && addressPainted;
        restored.Show();
        restored.Restore([], LaunchMode.Open);
        await WaitUntil(() => firstFrameReady.HasValue, "Restored window did not appear");
        if (firstFrameReady != true)
            throw new InvalidOperationException("Restored window appeared before its toolbars were painted");
        await ExpectPath(restored.Active!, ExplorerPane.ThisPc);
        if (restored.tabs[0].Pane is not null || restored.favorites.Count != 1)
            throw new InvalidOperationException("Session must restore tabs lazily and keep favorites");
        restored.Select(0);
        await ExpectPath(restored.Active!, system);
        restored.WindowState = FormWindowState.Maximized;
        restored.Close();
        if (!restored.IsDisposed) throw new InvalidOperationException("Closing a maximized window did not release it");

        TestWindowFrame();
        await TestCustomIcon(scratch);
        await TestAddressNavigation(scratch);
        await TestSelectLaunch(scratch);
        await TestRename(scratch);
        await TestPreview(scratch);
        await TestFileWorkflows(scratch);
        await TestPreferences(scratch);
        await TestSplit(scratch);
        FolderRouting.TestScratch();
        IntegrationTests.Run();
        using var testBar = new BookmarkBar([]);
        testBar.SmokeTest(scratch);
        Extensions.Test(scratch);
    }

    private static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Escape(string value) => value.Replace("&", "&&", StringComparison.Ordinal);
    private static string InitialName(string location)
    {
        if (location == ExplorerPane.ThisPc) return "此电脑";
        if (location == Preferences.QuickAccess) return "快速访问";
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
