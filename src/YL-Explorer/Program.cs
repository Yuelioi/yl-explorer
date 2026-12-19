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
        bool shellFolder = args.Length > 0 && args[0] == "--shell-folder";
        bool shell = shellFolder;
        string[] locations = smoke ? [] : args;
        if (args is ["--open-home"])
        {
            var home = (Workspace.Read(Workspace.DefaultPath).State.Options ?? Preferences.Default).Home;
            locations = [home];
            shell = true;
        }
        else if (shell)
        {
            if (args.Length != 2 || !ShellFolder.TryNormalize(args[1], out string folder))
            {
                MessageBox.Show("无法打开：不是完整文件夹路径。", "月离文件管理器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 2;
            }
            locations = [folder];
        }

        using var pipe = smoke ? null : new LaunchPipe();
        if (pipe is { IsPrimary: false })
        {
            if (quickerStart) return 0;
            string?[] paths = locations.Length == 0 ? [null] :
                locations.Take(Workspace.MaxTabs).Select(path => (string?)(shell || Workspace.ValidLocation(path) ? path :
                    Path.GetFullPath(Environment.ExpandEnvironmentVariables(path)))).ToArray();
            foreach (var path in paths)
                if (!pipe.Forward(path, shellFolder))
                {
                    MessageBox.Show("已有窗口，但当前无法接收打开请求。请在已有窗口中打开文件夹。",
                        "月离文件管理器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 3;
                }
            return 0;
        }

        if (!smoke)
        {
            using var session = new ExplorerSession(Workspace.DefaultPath);
            session.Start(locations, shell);
            using var quicker = new QuickerBridge(session);
            pipe!.Listen(session.Receive);
            Application.Run(session);
            return Environment.ExitCode;
        }
        using var window = new ExplorerWindow([], true, false);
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
            File.WriteAllText(report, "PASS: integrated frame and restore, native navigation, breadcrumb drive menu, compact panes, split view and restore, themes, pin, reorder/reopen, multi-window transfer and restore, grouped bookmarks, folder search, locate, selection, views, shell copy/move, ZIP, text/image previews, backup recovery, isolated routing, folder and selection extensions and same-user IPC. Settings: per-window and shared options, tab policy, shortcuts, version checks, shell integration and tool state.");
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
