using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace YLExplorer;

// Observe new top-level Explorer windows only. A reused window or tab belongs to
// the user and must never be closed, even if its selection happens to match.
internal sealed class ExplorerRevealMonitor : IDisposable
{
    private const uint ObjectCreate = 0x8000, SkipOwnProcess = 2;
    private readonly WinEvent callback;
    private readonly Func<string, ExplorerWindow?> destination;
    private nint hook;

    internal ExplorerRevealMonitor(Func<string, ExplorerWindow?> destination)
    {
        this.destination = destination;
        callback = Created;
        hook = SetWinEventHook(ObjectCreate, ObjectCreate, 0, callback, 0, 0, SkipOwnProcess);
        if (hook == 0) throw new IOException("无法启用增强文件夹接管。请重新启动 YL-Explorer 后再试。");
    }

    public void Dispose()
    {
        if (hook != 0) UnhookWinEvent(hook);
        hook = 0;
    }

    private void Created(nint source, uint kind, nint hwnd, int objectId, int child, uint thread, uint time)
    {
        if (source != hook || hwnd == 0 || objectId != 0 || child != 0 ||
            GetAncestor(hwnd, 2) != hwnd || !ExplorerFrame(hwnd)) return;
        // Never call into the Shell from a WinEvent callback.
        _ = Transfer(hwnd, thread, time);
    }

    private static bool ExplorerFrame(nint hwnd)
    {
        var name = new StringBuilder(32);
        return GetClassName(hwnd, name, name.Capacity) > 0 && name.ToString() == "CabinetWClass";
    }

    private static bool SingleView(nint hwnd)
    {
        nint first = FindWindowEx(hwnd, 0, "ShellTabWindowClass", null);
        return first == 0 || FindWindowEx(hwnd, first, "ShellTabWindowClass", null) == 0;
    }

    private static uint? LastInput()
    {
        var input = new InputInfo { Size = 8 };
        return GetLastInputInfo(ref input) ? input.Time : null;
    }

    private async Task Transfer(nint hwnd, uint thread, uint created)
    {
        try
        {
            if (GetWindowThreadProcessId(hwnd, out var pid) != thread) return;
            uint started = created;
            bool Live() => hook != 0 && unchecked((uint)Environment.TickCount - started) < 4000 &&
                GetWindowThreadProcessId(hwnd, out var current) == thread && current == pid;
            await Task.Delay(80);
            while (Live() && !IsWindowVisible(hwnd))
                await Task.Delay(60);
            if (!Live() || !ExplorerFrame(hwnd) || LastInput() is not uint input) return;
            // Explorer can spend seconds creating a window before the first frame.
            // Bound the actual transfer separately from the wait for visibility.
            started = unchecked((uint)Environment.TickCount);
            // A window first shown in the background shouldn't become eligible when clicked later.
            for (int i = 0; i < 4 && GetForegroundWindow() != hwnd; i++) await Task.Delay(50);

            nint receivingWindow = 0;
            bool Pending()
            {
                nint front = GetForegroundWindow();
                return Live() && (front == hwnd || (receivingWindow != 0 && front == receivingWindow)) &&
                    IsWindowEnabled(hwnd) && IsWindowVisible(hwnd) && SingleView(hwnd) && LastInput() == input;
            }

            if (!Pending() || !await Task.Run(() => IsExplorer(pid))) return;
            // Registration and selection can lag behind the first visible frame.
            for (int i = 0; i < 8 && Pending(); i++)
            {
                string? file = await Task.Run(() => SelectedFile(hwnd));
                if (file == null) { await Task.Delay(90); continue; }
                if (!Pending()) return;
                string folder = Path.GetDirectoryName(file)!;
                var target = destination(folder);
                if (target == null || !target.IsHandleCreated) return;
                // The embedded Shell view may focus its host as soon as it starts navigating.
                receivingWindow = target.Handle;
                if (!await target.RevealExternal(folder, file, Pending) || !Pending()) return;

                // Recheck both views after asynchronous navigation. Never dismiss
                // the source if the user interacted or either selection changed.
                if (await Task.Run(() => SelectedFile(hwnd)) != file || !Pending() ||
                    !target.StillRevealed(file) || !Pending()) return;
                if (PostMessage(hwnd, 0x0010 /* WM_CLOSE */, 0, 0)) target.AcceptLaunch(null);
                return;
            }
        }
        catch (Exception e) when (e is ExternalException or InvalidOperationException or ArgumentException or
            IOException or UnauthorizedAccessException or InvalidCastException or
            Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            // Explorer can disappear at any point. Leave the original window alone.
            Debug.WriteLine($"Explorer reveal interrupted: {e.GetType().Name}");
        }
    }

    private static bool IsExplorer(uint pid)
    {
        using var process = Process.GetProcessById((int)pid);
        return string.Equals(process.MainModule?.FileName,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            StringComparison.OrdinalIgnoreCase);
    }

    // All automation objects live on the worker for this one snapshot.
    private static string? SelectedFile(nint hwnd)
    {
        var objects = new Stack<object>();
        dynamic Track(object value)
        {
            if (value == null || !Marshal.IsComObject(value)) throw new InvalidOperationException();
            objects.Push(value);
            return value;
        }

        try
        {
            dynamic windows = Track(new ShellWindows());
            object? match = null;
            int count = windows.Count;
            for (int i = 0; i < count; i++)
            {
                object entry = windows.Item(i);
                if (entry is ShellRevealWindow) continue;
                dynamic browser = Track(entry);
                if ((long)browser.HWND != hwnd.ToInt64()) continue;
                if (match != null) return null;
                match = browser;
            }
            if (match == null) return null;
            dynamic view = Track(((dynamic)match).Document);
            dynamic selection = Track(view.SelectedItems());
            if (selection.Count != 1) return null;
            dynamic item = Track(selection.Item(0));
            if (!item.IsFileSystem || item.IsFolder) return null;
            string file = item.Path;
            if (file.Length < 4 || !Path.IsPathFullyQualified(file) || file[1] != ':' ||
                new DriveInfo(file[..3]).DriveType != DriveType.Fixed) return null;
            dynamic folder = Track(view.Folder);
            dynamic self = Track(folder.Self);
            return string.Equals((string)self.Path, Path.GetDirectoryName(file), StringComparison.OrdinalIgnoreCase)
                && File.Exists(file) ? file : null;
        }
        finally
        {
            while (objects.TryPop(out object? item)) Marshal.ReleaseComObject(item);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputInfo { public uint Size, Time; }
    private delegate void WinEvent(nint hook, uint kind, nint hwnd, int objectId, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module,
        WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint hwnd, nint after, string name, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref InputInfo info);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);
}
