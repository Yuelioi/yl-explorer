namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    internal Preferences Options { get; private set; } = Preferences.Default;
    internal int TabCount => tabs.Count;
    private string CommandsDirectory => Path.Combine(Path.GetDirectoryName(session?.WorkspacePath ?? workspacePath ?? Workspace.DefaultPath)!, "commands");
    private WindowOptions ViewChoices => new(RestoreEnabled, showBookmarks, showTree, showPreview, showDetails,
        ribbon.Collapsed, bookmarkLayout.OnLeft, tabLayout.OnLeft);

    private void NewTab() => OpenTab(Options.NewLocation(Current?.Location), false);

    private bool RunBinding(Keys keys)
    {
        if (!Options.ShortcutsEnabled || keys == Keys.None) return false;
        foreach (var action in KeyMap.Commands.Keys)
        {
            if (Options.Binding(action) != keys) continue;
            switch (action)
            {
                case TabAction.Split: ToggleSplit(); break;
                case TabAction.OtherPane when !Dual: return false;
                case TabAction.OtherPane: ActivateSide(!rightActive, true); break;
                case TabAction.ToggleBookmarks: ToggleBookmarks(); break;
                case TabAction.New: NewTab(); break;
                case TabAction.NewWindow: NewWindow(); break;
                case TabAction.Duplicate when Current is { } tab: OpenTab(tab.Location, false, query: tab.SearchQuery); break;
                case TabAction.CloseWindow: Close(); break;
                case TabAction.Next: strip.Cycle(1); break;
                case TabAction.Previous: strip.Cycle(-1); break;
                case TabAction.Close: CloseTab(); break;
                case TabAction.Reopen: Reopen(); break;
                case TabAction.SaveBookmark: ToggleFavorite(); break;
                case TabAction.ManageBookmarks: ShowFavorites(); break;
            }
            return true;
        }
        return false;
    }

    private ToolStripMenuItem SettingsItem() => new("设置…", null, (_, _) => ShowSettings())
        { ShortcutKeyDisplayString = Options.ShortcutsEnabled ? "Ctrl+," : "" };

    internal void ShowSettings(SettingsPage page = SettingsPage.General)
    {
        using var dialog = new SettingsDialog(Options, ViewChoices, CommandsDirectory, SavePreferences, SaveQuicker, page);
        dialog.ShowDialog(this);
        if (closing) return;
        if (dialog.OpenCommands) OpenTab(CommandsDirectory, false);
        if (dialog.ManageBookmarks) ShowFavorites();
        if (dialog.GuideRequested) StartGuide();
    }

    private void ApplyPalette()
    {
        ForeColor = AppTheme.Ink;
        header.BackColor = layout.BackColor = left.BackColor = right.BackColor =
            bookmarks.BackColor = AppTheme.Paper;
        columns.BackColor = AppTheme.Dark ? Color.FromArgb(46, 50, 56) : Color.FromArgb(235, 239, 244);
        bookmarks.ForeColor = AppTheme.Ink;
        left.Panel1.BackColor = AppTheme.Paper;
        foreach (var button in new[] { foldTabs, searchTabs })
        {
            button.BackColor = AppTheme.Paper;
            button.ForeColor = NavigationButton.Ink;
        }
        if (status.Owner != null) status.Owner.BackColor = AppTheme.Surface;
        status.ForeColor = AppTheme.Ink;
        preview.ApplyTheme();
        details.ApplyTheme();
        ribbon.ApplyTheme();
        Invalidate(true);
    }

    private AppTheme.Mode? paintedTheme;

    private void SetPreferences(Preferences value)
    {
        bool rootsChanged = navigation.Configure(value.HiddenNavigationItems, value.ExpandComputer);
        bool followChanged = Options.FollowFolder != value.FollowFolder;
        Options = value;
        tips.SetToolTip(closeWindow, value.CloseToTray ? "隐藏到托盘" : "关闭窗口");
        tips.SetToolTip(minimize, value.MinimizeToTray ? "最小化到托盘" : "最小化");
        if (value.EnhancedFolderRouting) QueueShellRegistration();
        else UnregisterFolder();
        if (rootsChanged || followChanged) QueueFolderFollow();
        if (AppTheme.Resolve(value.Theme) != AppTheme.Current) AppTheme.Configure(value.Theme);
        bool themeChanged = paintedTheme != AppTheme.Current;
        if (themeChanged)
        {
            paintedTheme = AppTheme.Current;
            navigation.ApplyTheme();
            if (treeScroll != null) AppTheme.StyleExplorerControl(treeScroll);
            if (treeAcross != null) AppTheme.StyleExplorerControl(treeAcross);
            foreach (var tab in tabs)
                if (tab.Pane != null)
                {
                    tab.Pane.BackColor = AppTheme.Paper;
                    AppTheme.RefreshShell(tab.Pane);
                }
        }
        strip.Apply(value);
        ribbon.ApplyShortcuts(value);
        primaryBar.Apply(value);
        secondaryBar.Apply(value);
        ApplyPalette();
        MarkActive();
        SetPaneState(navigationToggle, TreeVisible, value.WithHint("导航窗格", "Alt+N"));
        SetPaneState(previewToggle, PreviewVisible, value.WithHint("预览窗格", "Alt+P"));
        BackColor = strip.BackColor;
        bool dark = AppTheme.Dark;
        minimize.ForeColor = maximize.ForeColor = closeWindow.ForeColor = dark ? Color.White : ForeColor;
        minimize.FlatAppearance.MouseOverBackColor = maximize.FlatAppearance.MouseOverBackColor =
            dark ? Color.FromArgb(55, 71, 94) : CaptionHover;
        minimize.FlatAppearance.MouseDownBackColor = maximize.FlatAppearance.MouseDownBackColor =
            dark ? Color.FromArgb(79, 95, 115) : Color.FromArgb(179, 189, 201);
        bookmarks.Options = value;
        SyncStar();
        if (started) bookmarks.RefreshItems();
        // Text previews embed a colour table. Replace pending reads and existing
        // content in every affected window, including those behind Settings.
        if (started && themeChanged) RefreshPreview();
    }

    private void ApplyPreferences(Preferences options, WindowOptions view)
    {
        session?.SetEnhancedRouting(options.EnhancedFolderRouting);
        if (session != null) session.RestoreTabs = view.Restore;
        restoreTabs = view.Restore;
        foreach (var window in session?.Windows ?? [this]) window.SetPreferences(options);
        showBookmarks = view.Bookmarks;
        bookmarkLayout = bookmarkLayout with { OnLeft = view.BookmarksOnLeft };
        SetTabLayout(tabLayout with { OnLeft = view.TabsOnLeft });
        showTree = view.Tree;
        showPreview = view.Preview;
        showDetails = view.Details;
        preferRightInCompact = Compact && !showTree && (showPreview || showDetails);
        ribbon.SetCollapsed(view.Collapse);
        ArrangePanes();
        RefreshPreview();
        UpdateCommands();
    }

    private void SaveQuicker(bool enabled)
    {
        // The session may pick a different window as the workspace's primary.
        // Change only this permission, without applying the dialog's pending edits.
        var windows = session?.Windows ?? [this];
        var previous = Options.QuickerEnabled;
        if (previous == enabled) return;
        void Apply(bool value)
        {
            foreach (var window in windows)
                window.Options = window.Options with { QuickerEnabled = value };
        }
        Apply(enabled);
        try { SaveWorkspace(); }
        catch
        {
            Apply(previous);
            throw;
        }
    }

    private void SavePreferences(Preferences options, WindowOptions view, string? newDirectory = null)
    {
        var previous = Options;
        var previousView = ViewChoices;
        try
        {
            ApplyPreferences(options, view);
            // Only hide the icon and reveal other windows once saving succeeds.
            if (options.UseTray) session?.SetTray(true);
            if (newDirectory == null) SaveWorkspace();
            else if (session != null) session.Save(this, false, newDirectory);
            else throw new IOException("此窗口无法更改配置目录。");
        }
        catch
        {
            ApplyPreferences(previous, previousView);
            session?.SetTray(previous.UseTray);
            throw;
        }
        if (!options.UseTray) session?.SetTray(false);
    }
}
