namespace YLExplorer;

internal enum NewTabLocation { Home, Current, Computer, Desktop }
internal enum LastTabAction { CloseWindow, ReturnHome }
internal enum TabAction { New, Duplicate, Close, Reopen, NewWindow, CloseWindow, Next, Previous, SaveBookmark, ManageBookmarks, Split, OtherPane, ToggleBookmarks }
internal enum BarTheme { Light, Dark, System }

[Flags]
internal enum NavigationItem
{
    None = 0, QuickAccess = 1, OneDrive = 2, User = 4, Computer = 8, Libraries = 16,
    Network = 32, ControlPanel = 64, Linux = 128, RecycleBin = 256, DesktopFolders = 512
}

internal sealed record Preferences
{
    internal static readonly Preferences Default = new();
    internal const string QuickAccess = "::{679f85cb-0220-4080-b29b-5540cc05aab6}";
    public string Home { get; init; } = ExplorerPane.ThisPc;
    public NewTabLocation NewTab { get; init; }
    public LastTabAction LastTab { get; init; }
    public bool PlaceNext { get; init; }
    public bool MiddleClose { get; init; } = true;
    public bool DoubleClose { get; init; }
    public bool WheelSwitch { get; init; } = true;
    public bool MiddleOpen { get; init; } = true;
    public bool BlankUp { get; init; } = true;
    public bool ReuseExternal { get; init; } = true;
    public bool OpenBookmarksInNewTab { get; init; }
    public bool EnhancedFolderRouting { get; init; }
    public bool QuickerEnabled { get; init; }
    public bool FollowFolder { get; init; } = true;
    public bool ExpandComputer { get; init; } = true;
    public NavigationItem HiddenNavigationItems { get; init; }
    public bool ConfirmClose { get; init; }
    public bool MinimizeToTray { get; init; }
    public bool CloseToTray { get; init; }
    public bool StartInTray { get; init; }
    internal bool UseTray => MinimizeToTray || CloseToTray || StartInTray;
    public int TabWidth { get; init; } = 196;
    public int TabSearchRows { get; init; } = 12;
    public BarTheme Theme { get; init; } = BarTheme.System;
    public bool ShortcutsEnabled { get; init; } = true;
    public Dictionary<TabAction, Keys> Shortcuts { get; init; } = [];

    internal string NewLocation(string? current) => NewTab switch
    {
        NewTabLocation.Current when current != null => current,
        NewTabLocation.Computer => ExplorerPane.ThisPc,
        NewTabLocation.Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        _ => Home
    };

    internal bool IsValid() => TabSearchRows is 8 or 12 or 20 or 0 &&
        (Home is ExplorerPane.ThisPc or QuickAccess ||
        (Workspace.ValidLocation(Home) && Path.IsPathFullyQualified(Home) && Home.IndexOfAny(Path.GetInvalidPathChars()) < 0));

    internal Keys Binding(TabAction action) => Shortcuts.GetValueOrDefault(action, KeyMap.Commands[action].Default);
    internal bool Enabled(TabAction action) => ShortcutsEnabled && Binding(action) != Keys.None;
    internal string Hint(TabAction action) => ShortcutsEnabled ? KeyMap.Format(Binding(action)) : "";
    internal string WithHint(string label, TabAction action) => Enabled(action) ? $"{label}（{Hint(action)}）" : label;
    internal string WithHint(string label, string keys) => ShortcutsEnabled ? $"{label}（{keys}）" : label;
}

internal static class KeyMap
{
    internal static readonly IReadOnlyDictionary<TabAction, (string Label, Keys Default)> Commands =
        new Dictionary<TabAction, (string, Keys)>
        {
            [TabAction.New] = ("新建标签", Keys.Control | Keys.T),
            [TabAction.Duplicate] = ("复制标签", Keys.Control | Keys.K),
            [TabAction.Close] = ("关闭标签", Keys.Control | Keys.W),
            [TabAction.Reopen] = ("恢复关闭的标签", Keys.Control | Keys.Shift | Keys.T),
            [TabAction.NewWindow] = ("新建窗口", Keys.Control | Keys.N),
            [TabAction.CloseWindow] = ("关闭窗口", Keys.Control | Keys.Shift | Keys.W),
            [TabAction.Next] = ("下一个标签", Keys.Control | Keys.PageDown),
            [TabAction.Previous] = ("上一个标签", Keys.Control | Keys.PageUp),
            [TabAction.SaveBookmark] = ("添加或移除书签", Keys.Control | Keys.D),
            [TabAction.ManageBookmarks] = ("管理书签", Keys.Control | Keys.Shift | Keys.O),
            [TabAction.Split] = ("切换双栏", Keys.F9),
            [TabAction.OtherPane] = ("切换左右栏", Keys.F6),
            [TabAction.ToggleBookmarks] = ("显示/隐藏书签栏", Keys.Control | Keys.Shift | Keys.B)
        };

    private static readonly Keys[] Reserved =
    [
        Keys.Control | Keys.A, Keys.Control | Keys.C, Keys.Control | Keys.V, Keys.Control | Keys.X,
        Keys.Control | Keys.Y, Keys.Control | Keys.Z, Keys.Control | Keys.L, Keys.Control | Keys.F,
        Keys.Control | Keys.E, Keys.Control | Keys.R,
        Keys.Control | Keys.Shift | Keys.C, Keys.Control | Keys.Shift | Keys.N,
        Keys.Alt | Keys.N, Keys.Alt | Keys.P, Keys.Alt | Keys.Shift | Keys.P, Keys.Alt | Keys.D,
        Keys.Alt | Keys.F, Keys.Alt | Keys.M, Keys.Alt | Keys.H, Keys.Alt | Keys.S, Keys.Alt | Keys.V
    ];

    internal static string? Problem(Keys keys, TabAction changed, Preferences options)
    {
        if (keys == Keys.None) return null;
        var key = keys & Keys.KeyCode;
        var mods = keys & Keys.Modifiers;
        if (keys is not (Keys.F6 or Keys.F9) && (mods is not (Keys.Control or Keys.Alt or (Keys.Control | Keys.Shift) or (Keys.Alt | Keys.Shift))
            || key is not (>= Keys.A and <= Keys.Z or Keys.PageDown or Keys.PageUp)))
            return "请按 F6、F9，或用 Ctrl 或 Alt 搭配字母、Page Up 或 Page Down。";
        if (Reserved.Contains(keys)) return $"{Format(keys)} 已用于其他操作。";
        foreach (var (action, value) in Commands)
            if (action != changed && options.Binding(action) == keys)
                return $"{Format(keys)} 已用于「{value.Label}」。";
        return null;
    }

    internal static bool Valid(Preferences options) => options.Shortcuts != null &&
        options.Shortcuts.Keys.All(Commands.ContainsKey) &&
        Commands.Keys.All(a => Problem(options.Binding(a), a, options) == null);

    internal static string Format(Keys value)
    {
        if (value == Keys.None) return "";
        if (value is Keys.F6 or Keys.F9) return value.ToString();
        string key = (value & Keys.KeyCode) switch
        {
            Keys.PageDown => "PgDn", Keys.PageUp => "PgUp", var other => other.ToString()
        };
        return ((value & Keys.Control) != 0 ? "Ctrl+" : "Alt+") + ((value & Keys.Shift) != 0 ? "Shift+" : "") + key;
    }
}

internal sealed record WindowOptions(bool Restore, bool Bookmarks, bool Tree, bool Preview, bool Details, bool Collapse,
    bool BookmarksOnLeft = false, bool TabsOnLeft = false);
