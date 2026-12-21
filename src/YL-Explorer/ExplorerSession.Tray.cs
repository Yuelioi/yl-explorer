using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerSession
{
    private TrayIcon? tray;
    internal bool HasTray => tray != null && !exiting;

    internal void SetTray(bool enabled)
    {
        if (enabled)
        {
            tray ??= new TrayIcon(this, !testing);
            return;
        }
        if (tray == null) return;
        // Saving settings in one window must not leave any other window unreachable.
        foreach (var window in windows.Where(w => !w.Visible).ToArray()) window.Show();
        tray.Dispose();
        tray = null;
    }

    private sealed class TrayIcon : IDisposable
    {
        private readonly ExplorerSession session;
        private readonly ContextMenuStrip menu = new();
        private readonly NotifyIcon icon;
        private readonly Icon image;

        internal TrayIcon(ExplorerSession session, bool visible)
        {
            this.session = session;
            image = Icon.ExtractIcon(Application.ExecutablePath, 0, SystemInformation.SmallIconSize.Width)
                ?? throw new IOException("无法读取 YL-Explorer 的托盘图标，请检查程序文件。");
            menu.Opening += (_, e) =>
            {
                if (session.exiting || session.recent == null) { e.Cancel = true; return; }
                BuildMenu(session.recent);
                e.Cancel = false;
            };
            icon = new NotifyIcon { Text = "YL-Explorer", Icon = image, ContextMenuStrip = menu,
                Visible = visible };
            icon.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left && session.recent is { Enabled: true } window)
                    window.RestoreWindow();
            };
        }

        private void BuildMenu(ExplorerWindow current)
        {
            while (menu.Items.Count > 0) menu.Items[0].Dispose();
            void Add(string text, Action action, bool enabled = true)
            {
                var item = new ToolStripMenuItem(text) { Enabled = enabled };
                item.Click += (_, _) => { if (!session.exiting && !current.IsDisposed) action(); };
                menu.Items.Add(item);
            }

            if (session.windows.Count == 1) Add("显示窗口", current.RestoreWindow, current.Enabled);
            else
            {
                foreach (var window in session.windows)
                    Add(window.TrayLabel, window.RestoreWindow, window.Enabled);
            }
            menu.Items.Add(new ToolStripSeparator());
            Add("新建窗口", () => session.Create(current, new SavedTab(current.Options.Home, false)),
                current.Enabled && session.windows.Count < Workspace.MaxWindows);
            Add("设置…", () =>
            {
                current.RestoreWindow();
                current.ShowSettings();
            }, current.Enabled);
            menu.Items.Add(new ToolStripSeparator());
            Add("退出所有窗口", session.ExitAll, session.windows.All(w => w.Enabled));
        }

        public void Dispose()
        {
            icon.Dispose();
            menu.Dispose();
            image.Dispose();
        }
    }
}

internal sealed partial class ExplorerWindow
{
    private bool CanHideToTray => started && !closing && session?.HasTray == true;
    internal string TrayLabel
    {
        get
        {
            var name = Current?.Name ?? "YL-Explorer";
            if (name.Length > 36) name = name[..35] + "…";
            return Escape(name) + (Visible ? "" : "（已隐藏）");
        }
    }

    private void CloseFromCaption()
    {
        if (CanHideToTray && Options.CloseToTray) Hide();
        else Close();
    }

    private void MinimizeWindow()
    {
        if (CanHideToTray && Options.MinimizeToTray) Hide();
        else WindowState = FormWindowState.Minimized;
    }

    internal void RestoreWindow()
    {
        if (closing || IsDisposed) return;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        // A launcher can supply SW_HIDE for the first Show(). An explicit
        // user request must show the native window at its current size too.
        ShowWindow(Handle, 5 /* SW_SHOW */);
        Activate();
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int command);
}
