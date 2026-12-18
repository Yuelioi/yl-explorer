namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    internal Preferences Options { get; private set; } = Preferences.Default;
    internal int TabCount => tabs.Count;
    private string CommandsDirectory => Path.Combine(Path.GetDirectoryName(workspacePath ?? Workspace.DefaultPath)!, "commands");
    private WindowOptions ViewChoices => new(RestoreEnabled, showBookmarks, showTree, showPreview, showDetails, ribbon.Collapsed);

    private void NewTab() => OpenTab(Options.NewLocation(Current?.Location), false);

    private bool RunBinding(Keys keys)
    {
        if (!Options.ShortcutsEnabled || keys == Keys.None) return false;
        foreach (var action in KeyMap.Commands.Keys)
        {
            if (Options.Binding(action) != keys) continue;
            switch (action)
            {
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

    private void ShowSettings(SettingsPage page = SettingsPage.General)
    {
        using var dialog = new SettingsDialog(Options, ViewChoices, CommandsDirectory, SavePreferences, page);
        dialog.ShowDialog(this);
        if (closing) return;
        if (dialog.OpenCommands) OpenTab(CommandsDirectory, false);
        if (dialog.GuideRequested) StartGuide();
    }

    private void SetPreferences(Preferences value)
    {
        if (Options.ExpandComputer != value.ExpandComputer) navigation.ExpandComputer(value.ExpandComputer);
        Options = value;
        strip.Apply(value);
        ribbon.ApplyShortcuts(value.ShortcutsEnabled);
        crumbs.ApplyShortcuts(value.ShortcutsEnabled);
        find.ApplyShortcuts(value.ShortcutsEnabled);
        void Hint(Button button, string name, string keys) =>
            tips.SetToolTip(button, button.AccessibleName = value.WithHint(name, keys));
        Hint(back, "后退", "Alt+←");
        Hint(forward, "前进", "Alt+→");
        Hint(up, "上一级", "Alt+↑");
        Hint(refresh, "刷新", "F5");
        SetPaneState(navigationToggle, !left.Panel1Collapsed, value.WithHint("导航窗格", "Alt+N"));
        SetPaneState(previewToggle, PreviewVisible, value.WithHint("预览窗格", "Alt+P"));
        BackColor = strip.BackColor;
        bool dark = value.Theme == BarTheme.Dark;
        minimize.ForeColor = maximize.ForeColor = closeWindow.ForeColor = dark ? Color.White : ForeColor;
        minimize.FlatAppearance.MouseOverBackColor = maximize.FlatAppearance.MouseOverBackColor =
            dark ? Color.FromArgb(55, 71, 94) : CaptionHover;
        minimize.FlatAppearance.MouseDownBackColor = maximize.FlatAppearance.MouseDownBackColor =
            dark ? Color.FromArgb(79, 95, 115) : Color.FromArgb(179, 189, 201);
        bookmarks.Options = value;
        SyncStar();
        if (started) bookmarks.RefreshItems();
    }

    private void ApplyPreferences(Preferences options, WindowOptions view)
    {
        if (session != null) session.RestoreTabs = view.Restore;
        restoreTabs = view.Restore;
        foreach (var window in session?.Windows ?? [this]) window.SetPreferences(options);
        showBookmarks = view.Bookmarks;
        showTree = view.Tree;
        showPreview = view.Preview;
        showDetails = view.Details;
        preferRightInCompact = Compact && !showTree && (showPreview || showDetails);
        ribbon.SetCollapsed(view.Collapse);
        ArrangePanes();
        if (showTree && options.FollowFolder && Active?.FolderPath is string folder) navigation.Follow(folder);
        RefreshPreview();
        UpdateCommands();
    }

    private void SavePreferences(Preferences options, WindowOptions view)
    {
        var previous = Options;
        var previousView = ViewChoices;
        try
        {
            ApplyPreferences(options, view);
            if (session != null) session.Save(this, false);
            else if (workspacePath != null) CaptureWorkspace().Save(workspacePath);
        }
        catch
        {
            ApplyPreferences(previous, previousView);
            throw;
        }
    }
}
