using System.Runtime.InteropServices;

namespace YueliExplorer;

internal static class QuickPlaces
{
    private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    internal static IEnumerable<(string Name, string Path)> All()
    {
        yield return ("此电脑", ExplorerPane.ThisPc);
        foreach (var item in new[] {
            ("桌面", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            ("下载", Folder(Downloads)),
            ("文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("图片", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))
        })
            if (Path.IsPathFullyQualified(item.Item2)) yield return item;
    }

    private static string Folder(Guid id)
    {
        int hr = SHGetKnownFolderPath(in id, 0x00004000, 0, out var name); // KF_FLAG_DONT_VERIFY
        try { return hr >= 0 ? Marshal.PtrToStringUni(name) ?? "" : ""; }
        finally { if (name != 0) Marshal.FreeCoTaskMem(name); }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid folderId, uint flags, nint token, out nint path);
}
