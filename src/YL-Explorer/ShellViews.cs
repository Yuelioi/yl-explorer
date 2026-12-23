using System.Runtime.InteropServices;

namespace YLExplorer;

internal static class ShellItems
{
    internal const uint FileSystemPath = 0x80058000, ParsingName = 0x80028000;
    internal const string Libraries = "::{031E4825-7B94-4DC3-B131-E946B44C8DD5}";
    internal const string Network = "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}";
    internal const string ControlPanel = "::{26EE0668-A00A-44D7-9371-BEB064C98683}";
    internal const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";
    internal static string ParseLocation(string path) =>
        path.StartsWith("::{", StringComparison.Ordinal) ? "shell:" + path : path;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SHCreateItemFromParsingName(string name, nint context, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    internal static string? SingleName(IShellItemArray items, uint kind)
    {
        if (items.GetCount(out uint count) < 0 || count != 1 ||
            items.GetItemAt(0, out var item) < 0 || item == null) return null;
        try
        {
            const uint folder = 0x20000000, stream = 0x00400000;
            if (kind == FileSystemPath &&
                (item.GetAttributes(folder | stream, out var attributes) < 0 || (attributes & (folder | stream)) == folder))
                return null;
            return item.GetDisplayName(kind, out var name) >= 0 ? name : null;
        }
        finally { Marshal.ReleaseComObject(item); }
    }
}

[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid iid, out nint result);
    [PreserveSig] int GetParent(out IShellItem parent);
    [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int GetAttributes(uint mask, out uint attributes);
    [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
}

[ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemArray
{
    [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid iid, out nint result);
    [PreserveSig] int GetPropertyStore(uint flags, in Guid iid, out nint result);
    [PreserveSig] int GetPropertyDescriptionList(nint key, in Guid iid, out nint result);
    [PreserveSig] int GetAttributes(uint flags, uint mask, out uint attributes);
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetItemAt(uint index, out IShellItem item);
}

[ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFolderView
{
    [PreserveSig] int GetCurrentViewMode(out uint mode);
    [PreserveSig] int SetCurrentViewMode(uint mode);
    [PreserveSig] int GetFolder(in Guid iid, out nint folder);
    [PreserveSig] int Item(int index, out nint pidl);
    [PreserveSig] int ItemCount(uint flags, out int count);
    [PreserveSig] int Items(uint flags, in Guid iid, out IShellItemArray items);
}

[ComImport, Guid("FC4801A3-2BA9-11CF-A229-00AA003D7352"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IObjectWithSite
{
    [PreserveSig] int SetSite([MarshalAs(UnmanagedType.IUnknown)] object? site);
    [PreserveSig] int GetSite(in Guid iid, out nint result);
}

[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellServiceProvider
{
    [PreserveSig] int QueryService(in Guid service, in Guid iid, out nint result);
}

[ComImport, Guid("E07010EC-BC17-44C0-97B0-46C7C95B9EDC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IExplorerPaneVisibility
{
    [PreserveSig] int GetPaneState(in Guid pane, out uint state);
}

[ComImport, Guid("000214F1-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICommDlgBrowser
{
    [PreserveSig] int OnDefaultCommand(nint view);
    [PreserveSig] int OnStateChange(nint view, uint change);
    [PreserveSig] int IncludeObject(nint view, nint id);
}

// Use the Shell status area but avoid a second command bar underneath our ribbon.
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed class BrowserSite(Action onSelection, Func<bool> openFolder) : IShellServiceProvider, IExplorerPaneVisibility, ICommDlgBrowser
{
    private static readonly Guid Navigation = new("cb316b22-25f7-42b8-8a09-540d23a43c2f");
    private static readonly Guid Preview = new("893c63d1-45c8-4d17-be19-223be71be365");
    private static readonly Guid Details = new("43abf98b-89b8-472d-b9ce-e69b8229f019");
    private static readonly Guid Commands = new("d9745868-ca5f-4a76-91cd-f5a129fbb076");
    private static readonly Guid Status = new("65fe56ce-5cfe-4bc4-ad8a-7ae3fe7e8f7c");

    public int QueryService(in Guid service, in Guid iid, out nint result)
    {
        result = 0;
        if (service == iid && iid == typeof(IExplorerPaneVisibility).GUID)
            result = Marshal.GetComInterfaceForObject(this, typeof(IExplorerPaneVisibility));
        if (service == iid && iid == typeof(ICommDlgBrowser).GUID)
            result = Marshal.GetComInterfaceForObject(this, typeof(ICommDlgBrowser));
        return result == 0 ? unchecked((int)0x80004002) : 0;
    }

    public int GetPaneState(in Guid pane, out uint state)
    {
        const uint forceOn = 0x20001, forceOff = 0x20002;
        state = pane == Preview || pane == Details || pane == Navigation || pane == Commands ? forceOff :
            pane == Status ? forceOn : 0;
        return 0;
    }

    public int OnDefaultCommand(nint view) => openFolder() ? 0 : 1; // S_FALSE leaves other verbs to the Shell.
    public int IncludeObject(nint view, nint id) => 0;
    public int OnStateChange(nint view, uint change)
    {
        if (change == 2) onSelection(); // CDBOSC_SELCHANGE
        return 0;
    }
}
