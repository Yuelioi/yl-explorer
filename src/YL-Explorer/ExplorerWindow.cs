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
    private readonly FolderSearchBox find = new();
    private readonly FolderAddress crumbs;
    private readonly Button back, forward, up, refresh;
    private readonly TableLayoutPanel layout = new() { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1 };
    private readonly Button navigationToggle, previewToggle;
    private bool showBookmarks = true, showPreview = true, showTree = true, showDetails, arranging, previewQueued;
    private bool preferRightInCompact;
    private bool Compact => left.Width < ScalePx(800);
    private bool PreviewVisible => showPreview && !right.Panel2Collapsed;
    private bool DetailsVisible => showDetails && !right.Panel2Collapsed;
    private int previewWidth = 360, navigationWidth = 220;
    private readonly Panel content = new() { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(0, 3, 0, 0) };
    private readonly NavigationInput address = new() { AccessibleName = "地址" };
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

    public ExplorerWindow(string[] locations, bool smoke, bool shellLaunch, string? workspacePath = null,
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
        navigation.Browse += GoTo;
        bookmarks = new BookmarkBar(favorites);
        bookmarks.OpenRequested += GoTo;
        bookmarks.OpenGroupRequested += OpenBookmarkGroup;
        bookmarks.ManageRequested += ShowFavorites;
        bookmarks.Changed += BookmarksChanged;
        bookmarks.Notice += notice => status.Text = notice;
        ribbon.Invoked += RunCommand;
        ribbon.FileMenu += ShowFileMenu;
        ribbon.Changed += () => { ArrangePanes(); UpdateCommands(); QueueSave(); };

        back = NavigationAction("\uE72B", "后退（Alt+←）", () => History(ExplorerPane.Back));
        forward = NavigationAction("\uE72A", "前进（Alt+→）", () => History(ExplorerPane.Forward));
        up = NavigationAction("\uE74A", "上一级（Alt+↑）", () => History(ExplorerPane.ParentFolder));
        refresh = NavigationAction("\uE72C", "刷新（F5）", RefreshFolder);
        star = NavigationAction("\uE734", "添加或移除书签（Ctrl+D）", ToggleFavorite);
        navigationToggle = NavigationAction("\uE90C", "显示或隐藏导航窗格（Alt+N）", ToggleTree, 10);
        previewToggle = NavigationAction("\uE90D", "显示或隐藏预览窗格（Alt+P）", TogglePreview, 10);
        crumbs = new FolderAddress(address, refresh, star);
        crumbs.Browse += GoTo;
        crumbs.CopyPath += () => { if (Current != null) Copy(Current.Location); };
        find.Requested += Search;
        find.Dismissed += ClearSearch;
        find.Edited += text =>
        {
            if (Current is { } tab) tab.SearchDraft = text == (tab.SearchQuery ?? "") ? null : text;
        };
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 7, Padding = new Padding(5, 3, 5, 3),
            BackColor = Color.White
        };
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var command in new[] { back, forward, up })
        {
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));
            bar.Controls.Add(command);
        }
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var searchColumn = new ColumnStyle(SizeType.Absolute, 250);
        bar.ColumnStyles.Add(searchColumn);
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));
        void SizeSearch() => searchColumn.Width = Math.Clamp(bar.Width / 4, ScalePx(144), ScalePx(320));
        bar.SizeChanged += (_, _) => SizeSearch();
        bar.Controls.AddRange([crumbs, find, navigationToggle, previewToggle]);

        address.Enter += (_, _) => address.SelectAll();
        address.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                NavigateAddress(e.Control && Options.ShortcutsEnabled);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                SyncAddress();
                Active?.FocusFiles();
            }
        };

        var footer = new StatusStrip { SizingGrip = false, BackColor = Color.FromArgb(248, 250, 253), Dock = DockStyle.Fill };
        footer.Items.Add(status);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, BookmarkBar.LogicalHeight));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ribbon.PreferredLogicalHeight));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        status.TextChanged += (_, _) => layout.RowStyles[4].Height = string.IsNullOrEmpty(status.Text) ? 0 : ScalePx(24);
        left.Panel1.Controls.Add(navigation);
        left.Panel2.Controls.Add(right);
        right.Panel1.Controls.Add(content);
        right.Panel2.Controls.Add(preview);
        right.Panel2.Controls.Add(details);
        left.SizeChanged += (_, _) =>
        {
            bool treeHidden = left.Panel1Collapsed, sideHidden = right.Panel2Collapsed;
            ArrangePanes();
            if (started && (treeHidden != left.Panel1Collapsed || sideHidden != right.Panel2Collapsed))
                RefreshPreview();
        };
        TrackSplitter(left);
        TrackSplitter(right);
        foreach (var control in new Control[] { bookmarks, ribbon, bar, left, footer })
        {
            control.Margin = Padding.Empty;
            layout.Controls.Add(control, 0, layout.Controls.Count);
        }
        Controls.AddRange([layout, strip]);
        ResumeLayout(true);
        InitializeFrame();

        void SizeInputs()
        {
            int textHeight = Math.Max(find.InputHeight, address.LineHeight);
            layout.RowStyles[2].Height = Math.Max(ScalePx(24), textHeight + ScalePx(6)) + bar.Padding.Vertical;
            find.PerformLayout();
            crumbs.PerformLayout();
        }
        bar.FontChanged += (_, _) => SizeInputs();

        // Recompute absolute sizes from logical units, not the rounded result of the previous
        // monitor. Wait for the child HWNDs and their fonts to finish changing DPI.
        void ApplyDisplayMetrics()
        {
            if (closing || Disposing || IsDisposed) return;
            layout.SuspendLayout();
            bar.SuspendLayout();
            try
            {
                bookmarks.ApplyDisplayMetrics(Font, ScalePx(16));
                bar.Padding = new Padding(ScalePx(5), ScalePx(3), ScalePx(5), ScalePx(3));
                foreach (ColumnStyle column in bar.ColumnStyles)
                    if (column.SizeType == SizeType.Absolute && column != searchColumn) column.Width = ScalePx(26);
                SizeSearch();
                crumbs.Margin = new Padding(ScalePx(4), 0, 0, 0);
                find.Margin = new Padding(ScalePx(8), 0, ScalePx(6), 0);
                content.Padding = new Padding(0, ScalePx(3), 0, 0);
                left.SplitterWidth = right.SplitterWidth = ScalePx(5);
                preview.ApplyDisplayMetrics(DeviceDpi);
                details.ApplyDisplayMetrics(DeviceDpi);
            }
            finally { bar.ResumeLayout(true); layout.ResumeLayout(true); }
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
            Restore(locations, shellLaunch);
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
            var color = Focused && ShowFocusCues ? SystemColors.Highlight : Color.FromArgb(218, 223, 230);
            using var pen = new Pen(color);
            int x = Panel1.Right + SplitterWidth / 2;
            e.Graphics.DrawLine(pen, x, 0, x, ClientSize.Height);
        }
    }

    private int ScalePx(int value) => (int)Math.Round(value * DeviceDpi / 96d);

    // WinForms also raises SplitterMoved while resizing the window. Only a user adjustment
    // should replace the preferred width in the workspace.
    private void TrackSplitter(SplitContainer split)
    {
        Size? dragSize = null;
        split.SplitterMoving += (_, _) => dragSize = split.ClientSize;
        split.SplitterMoved += (_, _) =>
        {
            bool adjusted = dragSize == split.ClientSize;
            dragSize = null;
            if (!adjusted || arranging || !started || split.Panel1Collapsed || split.Panel2Collapsed) return;
            if (split == left) navigationWidth = (int)Math.Round(left.Panel1.Width * 96d / DeviceDpi);
            else previewWidth = (int)Math.Round(right.Panel2.Width * 96d / DeviceDpi);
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
            bool sideVisible = (showPreview || showDetails) && (!Compact || !showTree || preferRightInCompact);
            bool treeVisible = showTree && (!Compact || !sideVisible);
            // SplitContainer checks both minima even when one panel is collapsed.
            if (!sideVisible) right.Panel2MinSize = 0;
            if (!treeVisible) left.Panel1MinSize = 0;
            left.Panel1Collapsed = !treeVisible;
            right.Panel2Collapsed = !sideVisible;
            preview.Visible = PreviewVisible;
            details.Visible = DetailsVisible;
            int fileMin = ScalePx(300), previewMin = ScalePx(200), treeMin = ScalePx(140);
            if (treeVisible)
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
            layout.RowStyles[0].Height = showBookmarks ? ScalePx(BookmarkBar.LogicalHeight) : 0;
            layout.RowStyles[1].Height = ScalePx(ribbon.PreferredLogicalHeight);
            bookmarks.Visible = showBookmarks;
            guide?.PositionAtTarget();
            SetPaneState(navigationToggle, treeVisible, Options.WithHint("导航窗格", "Alt+N"));
            SetPaneState(previewToggle, PreviewVisible, Options.WithHint("预览窗格", "Alt+P"));
        }
        finally { arranging = false; }
    }

    private void ToggleBookmarks()
    {
        showBookmarks = !showBookmarks; ArrangePanes(); UpdateCommands(); QueueSave();
    }

    private void TogglePreview()
    {
        showPreview = !PreviewVisible;
        showDetails = false;
        preferRightInCompact = Compact && showPreview;
        ArrangePanes(); RefreshPreview(); QueueSave();
    }

    private void ToggleDetails()
    {
        showDetails = !DetailsVisible;
        showPreview = false;
        preferRightInCompact = Compact && showDetails;
        ArrangePanes(); RefreshPreview(); QueueSave();
    }

    private void ToggleTree()
    {
        showTree = left.Panel1Collapsed;
        preferRightInCompact = false;
        ArrangePanes(); RefreshPreview(); QueueSave();
        if (showTree && Options.FollowFolder && Active?.FolderPath is string folder) navigation.Follow(folder);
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
        if (closing || button.AccessibleName == action) return;
        button.BackColor = visible ? Color.FromArgb(230, 241, 255) : Color.White;
        button.ForeColor = visible ? Color.FromArgb(0, 101, 181) : NavigationButton.Ink;
        tips.SetToolTip(button, button.AccessibleName = action);
    }

    private NavigationButton NavigationAction(string text, string label, Action click, float glyphPoints = 9)
    {
        var button = new NavigationButton(text, label, glyphPoints) { Dock = DockStyle.Fill };
        button.Click += (_, _) => click();
        tips.SetToolTip(button, label);
        return button;
    }

    private void Restore(string[] args, bool shellLaunch)
    {
        var (saved, recovered) = workspacePath is null ? (Workspace.Empty, false) : Workspace.Read(workspacePath);
        LoadState(args, shellLaunch, saved, recovered);
    }

    internal void LoadState(string[] args, bool shellLaunch, Workspace saved, bool recovered, FolderTab? incoming = null)
    {
        restoreTabs = saved.RestoreTabs;
        SetPreferences(saved.Options ?? Preferences.Default);
        if (session == null) favorites.AddRange(saved.Favorites);
        showBookmarks = saved.ShowBookmarks;
        showPreview = saved.ShowPreview;
        showTree = saved.ShowTree;
        showDetails = !showPreview && saved.ShowDetails;
        ribbon.SetCollapsed(saved.CollapseRibbon);
        navigationWidth = Math.Clamp(saved.NavigationWidth, 140, 3200);
        previewWidth = Math.Clamp(saved.PreviewWidth, 200, 6400);
        bookmarks.RefreshItems();
        ArrangePanes();
        startupCreating = true;
        try
        {
            if (incoming != null) tabs.Add(incoming);
            else if (saved.RestoreTabs)
                foreach (var t in saved.Tabs)
                    tabs.Add(new FolderTab(t.Path, t.Pinned, false) { SearchQuery = t.Query });
            if (tabs.Count > 0)
                selected = Math.Clamp(saved.Selected, 0, tabs.Count - 1);
            foreach (var path in args.Take(Workspace.MaxTabs))
                AddExternal(path, !shellLaunch);
            if (tabs.Count == 0) tabs.Add(new FolderTab(Options.Home, false, false));
        }
        finally { startupCreating = false; }
        started = true;
        Select(Math.Max(0, selected));
        if (recovered) status.Text = "已尝试从备份恢复上次的标签和书签。";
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
        if (Path.IsPathFullyQualified(path) && File.Exists(path))
        {
            RevealFile(path, true);
            return;
        }
        int existing = tabs.FindIndex(t => t.SearchQuery == null && Same(t.Location, path));
        if (Options.ReuseExternal && existing >= 0) Select(existing);
        else OpenTab(path, expandVariables);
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
        tabs.Insert(index, model);
        Select(index);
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
            var pane = new ExplorerPane(!smoke) { Dock = DockStyle.Fill };
            tab.Pane = pane;
            pane.SelectionChanged += () =>
            {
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
                    w.status.Text = "";
                    w.SyncAddress();
                    w.RefreshPreview();
                    if (!w.navigation.ContainsFocus) w.FocusAfterNavigation(pane);
                }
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
            content.Controls.Add(pane);
            pane.Show();
            pane.BringToFront();
            if (tab.SearchQuery != null) pane.Search(new FolderSearch(tab.Location, tab.SearchQuery));
            else pane.Navigate(tab.Location, tab.Expand);
            tab.Expand = false;
        }
        else
        {
            if (tab.Pane.Parent != content) content.Controls.Add(tab.Pane);
            tab.Pane.Show();
            tab.Pane.BringToFront();
            FocusAfterNavigation(tab.Pane);
        }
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
        var active = Current;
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

    private void SyncAddress()
    {
        string path = Current?.Location ?? "";
        string name = Current?.SearchQuery == null ? Current?.Name ?? "" : InitialName(path);
        crumbs.SetPath(path, name);
        find.SetScope(name, Current?.SearchQuery, Current?.SearchDraft);
        back.Enabled = Active?.CanGoBack == true || Active?.Results != null;
        forward.Enabled = Active?.CanGoForward == true;
        if (Options.FollowFolder && Active?.FolderPath is string folder) navigation.Follow(folder);
        Text = Current == null ? "月离文件管理器 · YL-Explorer" : Current.Name + " | 月离文件管理器 · YL-Explorer";
        SyncStar();
    }

    private void SyncStar()
    {
        bool starred = Current is not null && bookmarks.Tree.Find(Current.Location) != null;
        star.Text = starred ? "\uE735" : "\uE734";
        string action = starred ? "移除当前书签" : "添加当前文件夹到书签";
        tips.SetToolTip(star, star.AccessibleName = Options.WithHint(action, TabAction.SaveBookmark));
        star.ForeColor = starred ? Color.FromArgb(209, 135, 0) : NavigationButton.Ink;
    }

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
        using var dialog = new BookmarkManager(bookmarks);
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

    private void ShowTabMenu(int index)
    {
        if (index < 0 || index >= tabs.Count) return;
        var tab = tabs[index];
        var menu = CreateMenu();
        menu.Items.Add(MenuItem(tab.Pinned ? "取消固定" : "固定标签", () => { tab.Pinned = !tab.Pinned; RedrawTabs(); QueueSave(); }));
        menu.Items.Add(MenuItem("复制标签", () => OpenTab(tab.Location, false, query: tab.SearchQuery)));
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
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MenuItem("关闭标签", () => CloseTabAt(index), !tab.Pinned));
        menu.Items.Add(MenuItem("关闭其他标签", () => CloseRange(index, false), tabs.Any(t => t != tab && !t.Pinned)));
        menu.Items.Add(MenuItem("关闭右侧标签", () => CloseRange(index, true), tabs.Skip(index + 1).Any(t => !t.Pinned)));
        menu.Items.Add(MenuItem("恢复关闭的标签", Reopen, closed.Count > 0));
        menu.Show(Cursor.Position);
    }

    private void ShowTools()
    {
        var menu = CreateMenu();
        menu.Items.Add(SettingsItem());
        menu.Items.Add(new ToolStripSeparator());
        var bar = MenuItem("书签栏", ToggleBookmarks);
        bar.Checked = showBookmarks;
        if (Options.ShortcutsEnabled) bar.ShortcutKeyDisplayString = "Ctrl+Shift+B";
        menu.Items.Add(bar);
        var saved = new ToolStripMenuItem("书签");
        bookmarks.FillBookmarks(saved, menu, Current?.Location, ToggleFavorite);
        menu.Items.Add(saved);
        var tree = MenuItem("导航窗格", ToggleTree);
        tree.Checked = !left.Panel1Collapsed;
        if (Options.ShortcutsEnabled) tree.ShortcutKeyDisplayString = "Alt+N";
        menu.Items.Add(tree);
        var pane = MenuItem("预览窗格", TogglePreview);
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
        var position = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        return new Workspace(valid.Select(t => new SavedTab(t.Location, t.Pinned, t.SearchQuery)).ToArray(),
            Math.Max(0, Array.IndexOf(valid, Current)), favorites.ToArray(), RestoreEnabled,
            showBookmarks, showPreview, previewWidth, navigationWidth, showTree, showDetails, ribbon.Collapsed,
            new WindowPlacement(position.X, position.Y, position.Width, position.Height, WindowState == FormWindowState.Maximized),
            Options: Options);
    }

    private void Persist()
    {
        if (!started || workspacePath is null) return;
        try
        {
            if (session != null) session.Save(this, closing);
            else CaptureWorkspace().Save(workspacePath);
        }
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
            if (!Options.WheelSwitch || !strip.RectangleToScreen(strip.ClientRectangle).Contains(Cursor.Position)) return false;
            strip.Cycle((short)((long)m.WParam >> 16) > 0 ? -1 : 1);
            return true;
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
        if (inView && IsEditingName(m.HWnd)) return false;
        if (guide != null && key == Keys.Escape && mods == Keys.None && !address.Focused && !find.ContainsFocus)
        {
            EndGuide();
            return true;
        }
        if (HandleShortcut(key | mods)) return true;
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
            case Keys.Control | Keys.Shift | Keys.B: ToggleBookmarks(); return true;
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

    private static bool IsEditingName(nint window)
    {
        var name = new System.Text.StringBuilder(64);
        return GetClassName(window, name, name.Capacity) > 0 && (name.ToString().Equals("Edit",
            StringComparison.OrdinalIgnoreCase) || name.ToString().StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, System.Text.StringBuilder name, int length);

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

        using var restored = new ExplorerWindow([], true, false, stateFile);
        restored.Show();
        restored.Restore([], false);
        await ExpectPath(restored.Active!, ExplorerPane.ThisPc);
        if (restored.tabs[0].Pane is not null || restored.favorites.Count != 1)
            throw new InvalidOperationException("Session must restore tabs lazily and keep favorites");
        restored.Select(0);
        await ExpectPath(restored.Active!, system);
        restored.WindowState = FormWindowState.Maximized;
        restored.Close();
        if (!restored.IsDisposed) throw new InvalidOperationException("Closing a maximized window did not release it");

        TestWindowFrame();
        await TestAddressNavigation(scratch);
        await TestPreview(scratch);
        await TestFileWorkflows(scratch);
        await TestPreferences(scratch);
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
