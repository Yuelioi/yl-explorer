namespace YLExplorer;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--quicker-fm", ..]) return QuickerBridge.Run(args);
        if (args is ["--quicker-launch"]) return QuickerBridge.Launch();
        bool quickerStart = args is ["--quicker-start"];
        if (quickerStart) args = [];
        // The lite installer starts its staged EXE before replacing an existing install.
        // Reaching Main verifies both shared frameworks without opening a workspace.
        if (args is ["--check-runtime" or "--check-runtime-ui"]) return 0;
        if (args is ["--check-instance"] or ["--check-instance", "setup-test"])
        {
            string name = args.Length == 1 ? LaunchPipe.SessionName : "YL-Explorer.SetupTest";
            // The installer must not briefly become the primary instance during a launch.
            try
            {
                if (!Mutex.TryOpenExisting(@"Local\" + name, out var running)) return 0;
                running.Dispose();
                return 32;
            }
            catch (UnauthorizedAccessException) { return 32; }
        }
        if (args.Length == 1 && args[0] is "--restore-explorer" or "--restore-explorer-if-current")
        {
            try
            {
                new ShellIntegration().RestoreAll(args[0] == "--restore-explorer-if-current");
                return 0;
            }
            catch { return 1; }
        }
        bool smoke = args.Length is 2 or 3 && args[0] == "--smoke-test";
        if (smoke) Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        ApplicationConfiguration.Initialize();
        bool profile = args is ["--profile", _];
        bool shellFolder = args.Length > 0 && args[0] == "--shell-folder";
        var mode = shellFolder ? LaunchMode.ShellFolder : LaunchMode.Open;
        string[] locations = smoke || profile ? [] : args;
        if (args.Length > 0 && args[0].StartsWith(ShellFolder.SelectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!ShellFolder.TryParseSelect(args, out var target)) return 2;
            locations = [target];
            mode = LaunchMode.Select;
        }
        using var pipe = smoke ? null : new LaunchPipe();
        string workspace = Workspace.DefaultPath;
        if (!smoke)
        {
            try
            {
                if (profile)
                {
                    workspace = ProfileStore.Existing(args[1]);
                    if (!pipe!.IsPrimary && !string.Equals(workspace, ProfileStore.User.Resolve(), StringComparison.OrdinalIgnoreCase))
                    {
                        MessageBox.Show("请先在「文件」菜单中选择「退出所有窗口」，再用配置目录里的快捷方式启动。",
                            "切换配置目录", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 2;
                    }
                    if (pipe.IsPrimary)
                    {
                        if (ReferenceEquals(Workspace.Read(workspace).State, Workspace.Empty))
                            throw new IOException("该目录没有可读取的工作区。请检查配置文件及其备份。");
                        if (!ProfileStore.User.IsSelected(workspace))
                        {
                            if (MessageBox.Show($"将从下列位置恢复标签、书签、外部工具和授权设置，之后启动也会使用此配置。请仅使用自己的配置。\n\n{workspace}",
                                "使用这份配置？", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK)
                                return 0;
                            ProfileStore.User.Select(workspace);
                        }
                    }
                }
                else if (pipe!.IsPrimary || args is ["--open-home"]) workspace = ProfileStore.User.Resolve();
                if (args is ["--open-home"])
                {
                    locations = [(Workspace.Read(workspace).State.Options ?? Preferences.Default).Home];
                    // A running instance opens Home as a normal target, not an in-place folder verb.
                    if (pipe!.IsPrimary) mode = LaunchMode.ShellFolder;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (!quickerStart)
                    MessageBox.Show($"{e.Message}\n\n请恢复磁盘或从正确配置目录中的快捷方式启动。", "无法加载配置",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
        }
        if (shellFolder)
        {
            if (args.Length != 2 || !ShellFolder.TryNormalize(args[1], out string folder))
            {
                MessageBox.Show("无法打开：不是完整文件夹路径。", "月离文件管理器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 2;
            }
            locations = [folder];
        }

        if (pipe is { IsPrimary: false })
        {
            if (quickerStart) return 0;
            string?[] paths = locations.Length == 0 ? [null] :
                locations.Take(Workspace.MaxTabs).Select(path => (string?)(mode != LaunchMode.Open || Workspace.ValidLocation(path) ? path :
                    Path.GetFullPath(Environment.ExpandEnvironmentVariables(path)))).ToArray();
            foreach (var path in paths)
                if (!pipe.Forward(path, mode))
                {
                    MessageBox.Show("已有窗口，但当前无法接收打开请求。请在已有窗口中打开文件夹。",
                        "月离文件管理器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 3;
                }
            return 0;
        }

        if (!smoke)
        {
            using var session = new ExplorerSession(workspace);
            try { session.Start(locations, mode, allowTrayStart: !profile && !quickerStart); }
            catch (IOException e)
            {
                if (!quickerStart) MessageBox.Show(e.Message, "无法启动 YL-Explorer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
            using var quicker = new QuickerBridge(session);
            pipe!.Listen(session.Receive);
#if !QUICKER_TEST
            _ = Task.Run(() =>
            {
                try { new FolderRouting().UpgradeMenu(); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
                    System.Security.SecurityException or System.Text.Json.JsonException or ArgumentException)
                {
                    // Leave the undo record intact. Settings can still inspect and repair it.
                    System.Diagnostics.Trace.TraceWarning("Folder routing upgrade: {0}", e.GetType().Name);
                }
            });
#endif
            Application.Run(session);
            return Environment.ExitCode;
        }
        using var window = new ExplorerWindow([], true, LaunchMode.Open);
        Application.AddMessageFilter(window);
        try
        {
            window.Shown += async (_, _) => await RunSmoke(window, args[1], args.Length == 3 ? args[2] : null);
            Application.Run(window);
            return Environment.ExitCode;
        }
        finally { Application.RemoveMessageFilter(window); }
    }

    private static async Task RunSmoke(ExplorerWindow window, string report, string? preview)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "YL-Explorer-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(scratch);
            await window.SmokeTest(scratch);
            if (preview is not null)
            {
                window.AcceptLaunch(scratch);
                await Task.Delay(450);
                using var image = new Bitmap(window.Width, window.Height);
                window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(preview, System.Drawing.Imaging.ImageFormat.Png);
            }
            await LaunchPipe.Test(window);
            File.WriteAllText(report, "PASS: integrated frame and restore, native navigation, breadcrumb drive menu, compact panes, split view and restore, themes, pin, reorder/reopen, multi-window transfer and restore, tray, grouped bookmarks, folder search, locate, selection, views, inline rename (Enter/Escape), shell copy/move, ZIP, text/image previews, thumbnail and file details, backup recovery, isolated routing, folder and selection extensions and same-user IPC. Settings: per-window and shared options, tab policy, shortcuts, version checks, shell integration and tool state.");
        }
        catch (Exception e)
        {
            Environment.ExitCode = 1;
            File.WriteAllText(report, "FAIL: " + e);
        }
        finally
        {
            try
            {
                File.Delete(Path.Combine(scratch, "workspace.json"));
                File.Delete(Path.Combine(scratch, "workspace.json.bak"));
                if (Directory.Exists(scratch)) Directory.Delete(scratch);
            }
            catch (IOException) { }
            window.Close();
        }
    }
}
