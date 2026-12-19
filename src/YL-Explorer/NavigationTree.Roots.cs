using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class NavigationTree
{
    private const uint FolderFlags = 0x20 | 0x1000; // SHCONTF_FOLDERS | SHCONTF_NAVIGATION_ENUM
    private NavigationItem hiddenItems;

    internal bool Configure(NavigationItem hidden, bool expand)
    {
        bool rebuild = hiddenItems != hidden;
        bool expansionChanged = expandComputer != expand;
        hiddenItems = hidden;
        expandComputer = expand;
        if (tree == null) return false;
        if (!rebuild)
        {
            if (expansionChanged) ExpandComputer(expand);
            return false;
        }

        // Drop queued callbacks for the old selection before replacing the roots.
        changeId++;
        synchronizedNode = null;
        _ = tree.TreeUnadvise(cookie);
        tree.RemoveAllRoots();
        AddRoots();
        RowsChanged?.Invoke(ScrollMetrics(), true);
        return true;
    }

    private void AddRoots()
    {
        const uint hiddenRoot = 1, expanded = 2;
        void Add(string name, uint style, IShellItemFilter? filter)
        {
            Marshal.ThrowExceptionForHR(ShellItems.SHCreateItemFromParsingName(name, 0, typeof(IShellItem).GUID, out var item));
            try { tree!.AppendRoot(item, FolderFlags, style, filter); }
            finally { Marshal.ReleaseComObject(item); }
        }

        if (!hiddenItems.HasFlag(NavigationItem.QuickAccess)) Add(QuickAccess, expanded, null);
        var excluded = hiddenItems & ~NavigationItem.QuickAccess;
        Add("shell:Desktop", hiddenRoot | expanded, excluded == 0 ? null : new RootFilter(excluded));
        ExpandComputer(expandComputer);
        tree!.TreeAdvise(new TreeEvents(this), out cookie);
        initialSelection = changeId + 1;
    }

    [ComImport, Guid("2659B475-EEB8-48B7-8F07-B378810F48CF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemFilter
    {
        [PreserveSig] int IncludeItem(IShellItem item);
        [PreserveSig] int GetEnumFlagsForItem(IShellItem item, out uint flags);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class RootFilter(NavigationItem excluded) : IShellItemFilter
    {
        // Desktop merges the user's (possibly redirected) desktop with the public desktop.
        private readonly string[] desktops = excluded.HasFlag(NavigationItem.DesktopFolders)
            ? [Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify),
               Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolderOption.DoNotVerify)]
            : [];

        // The filter also runs when expanding drives. Only direct children of
        // the hidden Desktop root represent top-level navigation entries.
        public int IncludeItem(IShellItem item)
        {
            if (SHGetIDListFromObject(item, out var id) < 0) return 0;
            try { if (ILFindLastID(id) != id) return 0; }
            finally { Marshal.FreeCoTaskMem(id); }

            if (desktops.Length != 0 && item.GetDisplayName(ShellItems.FileSystemPath, out var path) >= 0 &&
                Path.GetDirectoryName(path) is { Length: > 0 } parent && desktops.Contains(parent, StringComparer.OrdinalIgnoreCase))
                return 1;

            const uint parentRelativeParsing = 0x80018001;
            if (item.GetDisplayName(parentRelativeParsing, out var name) < 0) return 0;
            var entry = name.ToUpperInvariant() switch
            {
                ExplorerPane.ThisPc => NavigationItem.Computer,
                "::{59031A47-3F72-44A7-89C5-5595FE6B30EE}" => NavigationItem.User,
                "::{031E4825-7B94-4DC3-B131-E946B44C8DD5}" => NavigationItem.Libraries,
                "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}" => NavigationItem.Network,
                "::{26EE0668-A00A-44D7-9371-BEB064C98683}" => NavigationItem.ControlPanel,
                "::{B2B4A4D1-2754-4140-A2EB-9A76D9D7CDC6}" => NavigationItem.Linux,
                "::{645FF040-5081-101B-9F08-00AA002F954E}" => NavigationItem.RecycleBin,
                "::{018D5C66-4533-4307-9B53-224DE2ED1FE6}" => NavigationItem.OneDrive,
                // Synced accounts have individually assigned namespace IDs.
                _ when excluded.HasFlag(NavigationItem.OneDrive) && item.GetDisplayName(0, out var caption) >= 0 &&
                    (caption == "OneDrive" || caption.StartsWith("OneDrive - ", StringComparison.Ordinal)) => NavigationItem.OneDrive,
                _ => NavigationItem.None
            };
            return (excluded & entry) != 0 ? 1 : 0;
        }

        public int GetEnumFlagsForItem(IShellItem item, out uint flags)
        {
            flags = FolderFlags;
            return 0;
        }

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out nint id);
        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern nint ILFindLastID(nint id);
    }
}
