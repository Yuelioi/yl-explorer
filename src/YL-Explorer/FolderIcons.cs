using System.Runtime.InteropServices;

namespace YLExplorer;

// Bitmaps belong to the UI control. Only the Shell lookup runs on a worker.
internal sealed class FolderIcons : IDisposable
{
    // Concurrent cold starts of the Shell image list can return success with a null HICON.
    private static readonly SemaphoreSlim ShellReader = new(1, 1);
    private readonly Dictionary<string, Slot> cache = new(StringComparer.OrdinalIgnoreCase);
    private sealed class Slot
    {
        internal Bitmap? Image;
        internal bool Loading;
    }

    internal event Action<string>? Changed;

    internal Bitmap? Get(string path)
    {
        if (!IsDrivePath(path)) return null;
        if (!cache.TryGetValue(path, out var slot))
        {
            cache.Add(path, slot = new Slot());
            Load(path, slot);
        }
        return slot.Image;
    }

    private static bool IsDrivePath(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) &&
        path[1] == ':' && path[2] is '\\' or '/';

    internal void Refresh(string path)
    {
        if (cache.TryGetValue(path, out var slot) && !slot.Loading) Load(path, slot);
    }

    private async void Load(string path, Slot slot)
    {
        slot.Loading = true;
        await ShellReader.WaitAsync();
        Bitmap? next;
        try
        {
            if (cache.GetValueOrDefault(path) != slot) return;
            next = await Task.Run(() => Read(path));
        }
        finally { ShellReader.Release(); }
        if (cache.GetValueOrDefault(path) != slot)
        {
            next?.Dispose();
            return;
        }
        using var old = slot.Image;
        slot.Loading = false;
        slot.Image = next;
        if (old != null || next != null) Changed?.Invoke(path);
    }

    internal void Retain(IEnumerable<string> paths)
    {
        if (cache.Count == 0) return;
        var keep = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, slot) in cache)
            if (!keep.Contains(path))
            {
                cache.Remove(path);
                slot.Image?.Dispose();
            }
    }

    public void Dispose()
    {
        Changed = null;
        foreach (var slot in cache.Values) slot.Image?.Dispose();
        cache.Clear();
    }

    private static Bitmap? Read(string path)
    {
        // Don't reconnect mapped shares, query virtual locations or extract thumbnails.
        try
        {
            if (new DriveInfo(path[..2]).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram)
                || !Directory.Exists(path)) return null;
            int hr = CoInitializeEx(0, 0);
            try
            {
                const uint icon = 0x100;
                if (SHGetFileInfo(path, 0, out var info, (uint)Marshal.SizeOf<FileInfo>(), icon) == 0 ||
                    info.Icon == 0) return null;
                try
                {
                    using var image = Icon.FromHandle(info.Icon);
                    return image.ToBitmap();
                }
                finally { DestroyIcon(info.Icon); }
            }
            finally { if (hr >= 0) CoUninitialize(); }
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException
            or ExternalException or System.ComponentModel.Win32Exception) { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nuint SHGetFileInfo(string path, uint attributes, out FileInfo info, uint size, uint flags);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, uint mode);
    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();
}
