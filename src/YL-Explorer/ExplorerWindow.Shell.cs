using System.Runtime.InteropServices;

namespace YLExplorer;

// One ShellWindows entry per top-level HWND. In split mode only the side
// receiving commands owns it. Never register a virtual or network location.
internal sealed partial class ExplorerWindow
{
    private ShellRevealWindow? registeredFolder;
    private IShellWindows? shellWindows;
    private int folderCookie;
    private bool registrationQueued;

    private void QueueShellRegistration()
    {
        if (registrationQueued || smoke || closing || !IsHandleCreated ||
            (!Options.EnhancedFolderRouting && registeredFolder == null)) return;
        // Do not reenter the Shell from an IExplorerBrowser navigation callback.
        registrationQueued = true;
        BeginInvoke(() =>
        {
            registrationQueued = false;
            UpdateShellRegistration();
        });
    }

    private void UpdateShellRegistration()
    {
        var pane = Active;
        string? path = !closing && IsHandleCreated && Options.EnhancedFolderRouting &&
            pane is { Navigating: false, Results: null } ? pane.FolderPath : null;
        if (path != null && registeredFolder?.Current == pane) return;
        UnregisterFolder();
        if (path == null || path.Length < 3 || path[1] != ':' || !Path.IsPathFullyQualified(path)) return;

        try
        {
            if (new DriveInfo(path[..3]).DriveType != DriveType.Fixed) return;
            var receiver = new ShellRevealWindow(this, path, () =>
                IsHandleCreated && !InvokeRequired && !closing && !switching && Enabled && Options.EnhancedFolderRouting &&
                Active == pane && pane is { IsDisposed: false, Navigating: false, Results: null } &&
                Same(pane.FolderPath, path) ? pane : null);
            var windows = (IShellWindows)new ShellWindows();
            shellWindows = windows;
            registeredFolder = receiver;

            // The two calls must run on the HWND's thread, without awaiting in
            // between. Keep the pending cookie so a failed Register is revoked.
            const int browser = 1; // SWC_BROWSER
            object location = path;
            object? root = null;
            folderCookie = windows.RegisterPending(GetCurrentThreadId(), ref location, ref root, browser);
            int cookie = windows.Register(receiver, (int)receiver.HWND, browser);
            if (cookie != folderCookie)
            {
                windows.Revoke(cookie);
                throw new COMException();
            }
        }
        catch (Exception e) when (e is ExternalException or InvalidCastException or IOException or UnauthorizedAccessException)
        {
            UnregisterFolder();
            if (!closing) Notify("无法向 Windows 登记当前目录。请重新打开该目录后再试。");
        }
    }

    private void UnregisterFolder()
    {
        registeredFolder?.Disconnect();
        registeredFolder = null;
        var windows = shellWindows;
        shellWindows = null;
        int cookie = folderCookie;
        folderCookie = 0;
        if (windows == null) return;
        try { if (cookie != 0) windows.Revoke(cookie); }
        catch (COMException) { /* Explorer can terminate before its registered windows. */ }
        finally { Marshal.ReleaseComObject(windows); }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        registrationQueued = false;
        UnregisterFolder();
        base.OnHandleDestroyed(e);
    }

    [DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }
        object Item(object index);
        object NewEnum();
        int Register([MarshalAs(UnmanagedType.IDispatch)] object receiver, int hwnd, int kind);
        int RegisterPending(int thread, [In, MarshalAs(UnmanagedType.Struct)] ref object location,
            [In, MarshalAs(UnmanagedType.Struct)] ref object? root, int kind);
        void Revoke(int cookie);
    }
}

[ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
internal class ShellWindows { }
