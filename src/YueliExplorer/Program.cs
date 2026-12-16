namespace YueliExplorer;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] is "--restore-explorer" or "--restore-explorer-if-current")
        {
            try
            {
                var routing = new FolderRouting();
                if (args[0] == "--restore-explorer-if-current") routing.DisableIfCurrent();
                else routing.Disable();
                return 0;
            }
            catch { return 1; }
        }
        ApplicationConfiguration.Initialize();
        bool smoke = args.Length is 2 or 3 && args[0] == "--smoke-test";
        bool shell = args.Length > 0 && args[0] == "--shell-folder";
        string[] locations = smoke ? [] : args;
        if (shell)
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
            string?[] paths = locations.Length == 0 ? [null] :
                locations.Take(Workspace.MaxTabs).Select(path => (string?)(shell || Workspace.ValidLocation(path) ? path :
                    Path.GetFullPath(Environment.ExpandEnvironmentVariables(path)))).ToArray();
            foreach (var path in paths)
                if (!pipe.Forward(path))
                {
                    MessageBox.Show("已有窗口，但当前无法接收新标签。请在已有窗口中打开文件夹。",
                        "月离文件管理器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 3;
                }
            return 0;
        }

        using var window = new ExplorerWindow(locations, smoke, shell);
        Application.AddMessageFilter(window);
        try
        {
            if (smoke)
                window.Shown += async (_, _) => await RunSmoke(window, args[1], args.Length == 3 ? args[2] : null);
            else
                window.Shown += (_, _) => pipe!.Listen(path =>
                {
                    if (window.IsDisposed || !window.IsHandleCreated) return false;
                    try { window.BeginInvoke(() => window.AcceptLaunch(path)); return true; }
                    catch (InvalidOperationException) { return false; }
                });
            Application.Run(window);
            return Environment.ExitCode;
        }
        finally { Application.RemoveMessageFilter(window); }
    }

    private static async Task RunSmoke(ExplorerWindow window, string report, string? preview)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "YueliExplorer-" + Guid.NewGuid().ToString("N"));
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
            File.WriteAllText(report, "PASS: native navigation, pin, tab reorder/reopen, lazy restore, favorites, backup recovery, isolated routing, extension manifests and same-user IPC.");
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
