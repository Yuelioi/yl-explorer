namespace YLExplorer;

// One message loop and one writer per workspace. Closing the first window must not close its peers.
internal sealed partial class ExplorerSession(string path, bool testing = false) : ApplicationContext
{
    internal string WorkspacePath { get; private set; } = path;
    private readonly ProfileStore profiles = testing ? new ProfileStore(path) : ProfileStore.User;
    private readonly List<ExplorerWindow> windows = [];
    private bool starting, exiting;
    private ExplorerWindow? recent;
    private SynchronizationContext? context;
    private ExplorerRevealMonitor? revealMonitor;
    internal List<Favorite> Favorites { get; } = [];
    internal IReadOnlyList<ExplorerWindow> Windows => windows;
    internal bool RestoreTabs { get; set; } = true;
    internal bool Exiting => exiting;

    internal void Start(string[] args, LaunchMode mode, bool allowTrayStart = true)
    {
        var (state, recovered) = Workspace.Read(WorkspacePath);
        if (ReferenceEquals(state, Workspace.Empty) && WorkspacePath != Workspace.DefaultPath && !testing)
            throw new IOException($"无法读取配置文件及其备份，请检查文件或访问权限。\n{WorkspacePath}");
        if (recovered && state.Options is { } restored)
            state = state with { Options = restored with { QuickerEnabled = false, EnhancedFolderRouting = false } };
        var options = state.Options ?? Preferences.Default;
        AppTheme.Configure(options.Theme);
        bool hidden = allowTrayStart && !recovered && mode == LaunchMode.Open && args.Length == 0 && options.StartInTray;
        Favorites.AddRange(state.Favorites);
        RestoreTabs = state.RestoreTabs;
        starting = true;
        try
        {
            if (state.RestoreTabs && state.OtherWindows != null)
                foreach (var secondary in state.OtherWindows)
                    Open(state.ForWindow(secondary), [], LaunchMode.Open, false, hidden: hidden);
            // A restored secondary window may already own the requested parent.
            var owner = mode == LaunchMode.Select && options.ReuseExternal
                ? FindOwner(args[0], mode) : null;
            recent = Open(state, owner == null ? args : [], owner == null ? mode : LaunchMode.Open,
                recovered, hidden: hidden);
            if (owner != null)
            {
                recent = owner;
                owner.AcceptLaunch(args[0], mode);
            }
            SetTray(options.UseTray);
            context = SynchronizationContext.Current;
            try { SetEnhancedRouting(recent.Options.EnhancedFolderRouting); }
            catch (IOException e) { recent.Notify(e.Message); }
            // Only a missing workspace is a first run. Restores and additional windows never start a tour.
            if (!recovered && ReferenceEquals(state, Workspace.Empty)) recent.StartGuide();
        }
        finally { starting = false; }
    }

    internal void SetEnhancedRouting(bool enabled)
    {
        if (testing) return;
        if (enabled) revealMonitor ??= new ExplorerRevealMonitor(RevealTarget);
        else
        {
            revealMonitor?.Dispose();
            revealMonitor = null;
        }
    }

    private ExplorerWindow? RevealTarget(string folder)
    {
        if (exiting || recent == null || !recent.Options.EnhancedFolderRouting || !recent.Enabled)
            return null;
        return recent.Options.ReuseExternal
            ? windows.Find(w => w.Enabled && w.HasLocation(folder)) ?? recent : recent;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            revealMonitor?.Dispose();
            tray?.Dispose();
        }
        base.Dispose(disposing);
    }

    private ExplorerWindow Open(Workspace state, string[] args, LaunchMode mode, bool recovered,
        ExplorerWindow.FolderTab? incoming = null, bool hidden = false)
    {
        var form = new ExplorerWindow(args, testing, mode, WorkspacePath, this);
        windows.Add(form);
        form.SetPlacement(state.Position);
        form.Activated += (_, _) => recent = form;
        form.FormClosed += (_, _) =>
        {
            Application.RemoveMessageFilter(form);
            windows.Remove(form);
            if (recent == form) recent = windows.LastOrDefault();
            if (windows.Count == 0 && !testing) ExitThread();
        };
        Application.AddMessageFilter(form);
        if (hidden)
        {
            // Create the native host for Shell and IPC without showing a taskbar button.
            _ = form.Handle;
            form.LoadState(args, mode, state, recovered, incoming);
            return form;
        }
        // Load runs after child handles and DPI metrics are ready, before the
        // first visible frame. Never expose the default layout while restoring tabs.
        void Initialize(object? sender, EventArgs e)
        {
            form.Load -= Initialize;
            form.LoadState(args, mode, state, recovered, incoming);
        }
        form.Load += Initialize;
        form.Show();
        return form;
    }

    internal ExplorerWindow? Create(ExplorerWindow source, SavedTab tab, Point? point = null,
        ExplorerWindow.FolderTab? incoming = null)
    {
        if (windows.Count >= Workspace.MaxWindows)
        {
            source.Notify($"最多同时打开 {Workspace.MaxWindows} 个窗口，请先关闭一个。");
            return null;
        }
        var state = source.CaptureWorkspace();
        var pos = state.Position!;
        var start = point.HasValue ? new Point(point.Value.X - 80, point.Value.Y - 42) :
            new Point(pos.X + 32, pos.Y + 32);
        return Open(state with
        {
            Tabs = [tab], Selected = 0, Split = null, RestoreTabs = true, Position = pos with { X = start.X, Y = start.Y, Maximized = false }
        }, [], LaunchMode.Open, false, incoming);
    }

    internal void BookmarksChanged(ExplorerWindow sender)
    {
        foreach (var window in windows.ToArray())
            if (window != sender) window.ReloadBookmarks();
    }

    private ExplorerWindow? FindOwner(string location, LaunchMode mode)
    {
        var folder = mode == LaunchMode.Select ? Path.GetDirectoryName(location) : location;
        return folder == null ? null : windows.Find(w => w.HasLocation(folder));
    }

    internal bool Receive(string? location, LaunchMode mode = LaunchMode.Open)
    {
        var ui = context;
        if (ui == null) return false;
        try
        {
            ui.Post(_ =>
            {
                if (exiting) return;
                var destination = location == null || recent?.Options.ReuseExternal != true
                    ? recent : FindOwner(location, mode) ?? recent;
                destination?.AcceptLaunch(location, mode);
            }, null);
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

    internal void Save(ExplorerWindow sender, bool closing, string? newDirectory = null)
    {
        if (starting || exiting || windows.Count == 0) return;
        var keeping = windows.Where(w => !closing || windows.Count == 1 || w != sender).ToArray();
        var primary = keeping.FirstOrDefault(w => w == recent) ?? keeping[^1];
        var state = primary.CaptureWorkspace();
        var others = keeping.Where(w => w != primary).Select(w => w.CaptureWorkspace().Window()).ToArray();
        if (!RestoreTabs) state = state with { Tabs = [], Selected = 0 };
        state = state with { OtherWindows = RestoreTabs ? others : null, RestoreTabs = RestoreTabs };
        if (newDirectory != null) WorkspacePath = profiles.Migrate(WorkspacePath, newDirectory, state);
        else
        {
            if (!testing && WorkspacePath != Workspace.DefaultPath && !Directory.Exists(Path.GetDirectoryName(WorkspacePath)))
                throw new IOException("配置目录不可用，请检查磁盘或文件夹。");
            state.Save(WorkspacePath);
        }
    }

    internal void ExitAll()
    {
        if (exiting || windows.Count == 0) return;
        var owner = recent ?? windows[0];
        if (!testing && owner.Options.ConfirmClose && windows.Any(w => w.TabCount > 1))
        {
            if (!owner.Visible) owner.RestoreWindow();
            if (MessageBox.Show(owner, $"退出全部 {windows.Count} 个窗口并关闭其中的 {windows.Sum(w => w.TabCount)} 个标签？",
                "退出月离文件管理器", MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        }
        try { Save(owner, false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            owner.RestoreWindow();
            owner.Notify("未能保存窗口，请检查工作区后重试。" + e.Message);
            return;
        }
        exiting = true;
        foreach (var form in windows.ToArray()) form.Close();
    }
}
