using System.Runtime.InteropServices;

namespace YLExplorer;

internal enum SelectionChange { All, None, Invert }

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct PropertyKey(Guid Format, uint Id)
{
    internal static PropertyKey Column(uint id) => new(new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC"), id);
    internal static readonly PropertyKey Name = Column(10), Modified = Column(14), Size = Column(12),
        Type = Column(4), Created = Column(15);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct SortColumn(PropertyKey Key, int Direction);

internal sealed partial class ExplorerPane
{
    internal int Count(bool selected)
    {
        var view = View<IFolderView>();
        if (view == null) return 0;
        try { return view.ItemCount(selected ? 1u : 2u, out int count) >= 0 ? count : 0; }
        finally { Marshal.ReleaseComObject(view); }
    }

    internal void WithSelection(Action<IShellItemArray> action)
    {
        WithView(view =>
        {
            Check(view.GetSelection(false, out var data));
            if (data == null) throw new InvalidOperationException("请先选择文件或文件夹。");
            try
            {
                Check(data.GetCount(out uint count));
                if (count == 0) throw new InvalidOperationException("请先选择文件或文件夹。");
                action(data);
            }
            finally { Marshal.ReleaseComObject(data); }
        });
    }

    internal string[] SelectionPaths()
    {
        var paths = new List<string>();
        WithSelection(items =>
        {
            Check(items.GetCount(out uint count));
            for (uint i = 0; i < count; ++i)
            {
                Check(items.GetItemAt(i, out var item));
                try
                {
                    if (item.GetDisplayName(ShellItems.FileSystemPath, out var path) < 0 || string.IsNullOrEmpty(path))
                        throw new InvalidOperationException("请选择磁盘上的文件或文件夹。");
                    paths.Add(path);
                }
                finally { Marshal.ReleaseComObject(item); }
            }
        });
        return paths.ToArray();
    }

    internal string? SelectedFolder(bool fileSystemOnly = false)
    {
        string? result = null;
        if (Count(true) != 1) return null;
        WithSelection(items =>
        {
            if (items.GetItemAt(0, out var item) < 0) return;
            try
            {
                const uint folder = 0x20000000, fileSystem = 0x40000000, stream = 0x00400000, link = 0x10000;
                uint required = fileSystemOnly ? folder | fileSystem : folder;
                uint mask = fileSystemOnly ? required | stream | link : required;
                if (item.GetAttributes(mask, out var attr) >= 0 && (attr & mask) == required &&
                    item.GetDisplayName(fileSystemOnly ? ShellItems.FileSystemPath : ShellItems.ParsingName, out var path) >= 0)
                    result = path;
            }
            finally { Marshal.ReleaseComObject(item); }
        });
        return result;
    }

    private void WithView(Action<IFolderView2> action)
    {
        var view = View<IFolderView2>() ?? throw new InvalidOperationException("请等待文件夹打开后重试。");
        try { action(view); }
        finally { Marshal.ReleaseComObject(view); }
    }

    internal void FocusFiles()
    {
        var shell = View<IShellView>();
        if (shell == null) return;
        try { if (shell.GetWindow(out var handle) >= 0 && handle != 0) SetFocus(handle); }
        finally { Marshal.ReleaseComObject(shell); }
    }

    internal bool TranslateKey(Message input)
    {
        var shell = View<IShellView>();
        if (shell == null) return false;
        try
        {
            var message = new ShellMessage(input.HWnd, (uint)input.Msg, input.WParam, input.LParam,
                GetMessageTime(), Cursor.Position, 0);
            return shell.TranslateAccelerator(in message) == 0;
        }
        finally { Marshal.ReleaseComObject(shell); }
    }

    internal void Reload()
    {
        var shell = View<IShellView>();
        if (shell == null) return;
        try { Check(shell.Refresh()); }
        finally { Marshal.ReleaseComObject(shell); }
    }

    internal void InvokeSelection(string? verb)
    {
        if (Count(true) < 1) throw new InvalidOperationException("请先选择文件或文件夹。");
        InvokeContext(1, verb);
    }

    internal void Rename()
    {
        FocusFiles();
        WithView(view => Check(view.DoRename()));
    }

    internal void ChangeView(int mode, int size = -1) =>
        WithView(view => Check(view.SetViewModeAndIconSize(mode, size)));

    // Content, tiles, details, list, small icons, then progressively larger icons.
    private static readonly (int Mode, int Size)[] ZoomLevels =
    [
        (8, -1), (6, -1), (4, -1), (3, -1), (2, 16),
        (1, 48), (1, 64), (1, 80), (1, 96), (1, 112), (1, 128),
        (1, 160), (1, 192), (1, 224), (1, 256)
    ];
    private int zoomRemainder;

    internal bool ZoomView(int delta)
    {
        zoomRemainder += delta;
        int steps = zoomRemainder / SystemInformation.MouseWheelScrollDelta;
        if (steps == 0) return false;
        zoomRemainder %= SystemInformation.MouseWheelScrollDelta;

        bool changed = false;
        WithView(view =>
        {
            Check(view.GetViewModeAndIconSize(out int mode, out int size));
            // Start at the actual Shell size, including sizes between our presets.
            int index = mode switch
            {
                1 or 5 when steps > 0 => Array.FindLastIndex(ZoomLevels, x => x.Size <= size),
                1 or 5 => Array.FindIndex(ZoomLevels, x => x.Size >= size),
                _ => Array.FindIndex(ZoomLevels, x => x.Mode == mode)
            };
            if (index < 0) return;
            var next = ZoomLevels[Math.Clamp(index + steps, 0, ZoomLevels.Length - 1)];
            if (next.Mode == mode && (mode != 1 || next.Size == size)) return;
            Check(view.SetViewModeAndIconSize(next.Mode, next.Size));
            changed = true;
        });
        return changed;
    }

    internal (int Mode, int Size, bool Checks) ViewOptions()
    {
        var view = View<IFolderView2>();
        if (view == null) return default;
        try
        {
            view.GetViewModeAndIconSize(out var mode, out int size);
            view.GetCurrentFolderFlags(out uint flags);
            return (mode, size, (flags & 0x40000) != 0);
        }
        finally { Marshal.ReleaseComObject(view); }
    }

    internal void ToggleChecks()
    {
        const uint checkSelect = 0x40000;
        WithView(view =>
        {
            Check(view.GetCurrentFolderFlags(out var flags));
            Check(view.SetCurrentFolderFlags(checkSelect, ~flags & checkSelect));
        });
    }

    internal void Sort(PropertyKey key, bool ascending) =>
        WithView(view => Check(view.SetSortColumns(new SortColumn(key, ascending ? 1 : -1), 1)));

    internal void Group(PropertyKey key, bool ascending) =>
        WithView(view => Check(view.SetGroupBy(key, ascending)));

    internal void ChangeSelection(SelectionChange change)
    {
        WithView(view =>
        {
            const uint select = 1, deselectOthers = 4;
            Check(view.ItemCount(2, out int total));
            int selectedCount = 0;
            if (change == SelectionChange.Invert) Check(view.ItemCount(1, out selectedCount));
            if (change == SelectionChange.None || (change == SelectionChange.Invert && selectedCount == total))
            {
                Check(view.SelectItem(-1, deselectOthers));
                return;
            }
            // Read a mixed selection before mutating any rows. The Shell may invalidate
            // a child PIDL while applying selection changes just after leaving search.
            bool[]? selected = null;
            if (selectedCount > 0)
            {
                selected = new bool[total];
                for (int i = 0; i < total; i++)
                {
                    Check(view.Item(i, out var id));
                    try
                    {
                        Check(view.GetSelectionState(id, out uint state));
                        selected[i] = (state & select) != 0;
                    }
                    finally { Marshal.FreeCoTaskMem(id); }
                }
            }
            Check(view.SetRedraw(false));
            try
            {
                for (int i = 0; i < total; ++i)
                    Check(view.SelectItem(i, selected?[i] == true ? 0 : select));
            }
            finally { _ = view.SetRedraw(true); }
        });
        SelectionChanged?.Invoke();
    }

    // For normal folders the shell view expects a child PIDL, not an absolute PIDL.
    internal bool SelectChild(string path)
    {
        if (Results != null || !string.Equals(Path.GetDirectoryName(path), FolderPath, StringComparison.OrdinalIgnoreCase))
            return false;
        var shell = View<IShellView>();
        if (shell == null) return false;
        try
        {
            if (SHParseDisplayName(path, 0, out var id, 0, out _) < 0) return false;
            try
            {
                if (shell.SelectItem(ILFindLastID(id), 0x1 | 0x4 | 0x8 | 0x10 | 0x40) != 0 || Count(true) != 1) return false;
                // The shell may accept a pending selection before it lists a newly created child.
                // Never start inline rename until the actual selection matches.
                bool matched = false;
                WithSelection(items => matched = string.Equals(ShellItems.SingleName(items, ShellItems.ParsingName),
                    path, StringComparison.OrdinalIgnoreCase));
                return matched;
            }
            finally { Marshal.FreeCoTaskMem(id); }
        }
        finally { Marshal.ReleaseComObject(shell); }
    }

    // Background verbs target the folder, regardless of which row has focus.
    internal void InvokeBackground(string verb) => InvokeContext(0, verb);

    private void InvokeContext(uint scope, string? verb)
    {
        var shell = View<IShellView>() ?? throw new InvalidOperationException("请等待文件夹打开后重试。");
        try
        {
            Check(shell.GetItemObject(scope, typeof(IContextMenu).GUID, out var menu));
            nint handle = CreatePopupMenu();
            try
            {
                Check(menu.QueryContextMenu(handle, 0, 1, 0x7fff, 0));
                var info = new InvokeInfo { Size = Marshal.SizeOf<InvokeInfo>(), Owner = Handle, Show = 1 };
                if (verb == null)
                {
                    uint id = GetMenuDefaultItem(handle, false, 0);
                    if (id is 0 or > 0x7fff) throw new InvalidOperationException("没有默认打开方式，请在「共享」中选择打开方式。");
                    info.Verb = (nint)(id - 1); // Ordinal relative to idCmdFirst.
                }
                else info.Verb = Marshal.StringToCoTaskMemAnsi(verb);
                try { Check(menu.InvokeCommand(in info)); }
                finally { if (verb != null) Marshal.FreeCoTaskMem(info.Verb); }
            }
            finally
            {
                DestroyMenu(handle);
                Marshal.ReleaseComObject(menu);
            }
        }
        finally { Marshal.ReleaseComObject(shell); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct ShellMessage(nint Window, uint Message, nint WParam, nint LParam,
        uint Time, Point Point, uint Private);
    [DllImport("user32.dll")] private static extern uint GetMessageTime();
    [DllImport("user32.dll")] private static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern uint GetMenuDefaultItem(nint menu, bool byPosition, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("shell32.dll", ExactSpelling = true)] private static extern nint ILFindLastID(nint id);

    [StructLayout(LayoutKind.Sequential)]
    private struct InvokeInfo
    {
        internal int Size, Mask;
        internal nint Owner, Verb, Parameters, Directory;
        internal int Show, Hotkey;
        internal nint Icon;
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(in InvokeInfo info);
        [PreserveSig] int GetCommandString(nuint command, uint kind, nint reserved, nint name, uint length);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        [PreserveSig] int GetWindow(out nint window);
        void ContextSensitiveHelp(int enter);
        [PreserveSig] int TranslateAccelerator(in ShellMessage message);
        void EnableModeless(int enable);
        void UIActivate(uint state);
        [PreserveSig] int Refresh();
        void CreateViewWindow(nint old, nint settings, nint browser, nint rect, out nint window);
        void DestroyViewWindow();
        void GetCurrentInfo(nint settings);
        void AddPropertySheetPages(uint reserved, nint add, nint data);
        void SaveViewState();
        [PreserveSig] int SelectItem(nint id, uint flags);
        [PreserveSig] int GetItemObject(uint what, in Guid iid, out IContextMenu menu);
    }
}

// COM interop requires all inherited slots in their native order.
[ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFolderView2
{
    [PreserveSig] int GetCurrentViewMode(out uint mode);
    [PreserveSig] int SetCurrentViewMode(uint mode);
    [PreserveSig] int GetFolder(in Guid iid, out nint folder);
    [PreserveSig] int Item(int index, out nint pidl);
    [PreserveSig] int ItemCount(uint flags, out int count);
    [PreserveSig] int Items(uint flags, in Guid iid, out IShellItemArray items);
    [PreserveSig] int GetSelectionMarkedItem(out int i);
    [PreserveSig] int GetFocusedItem(out int i);
    [PreserveSig] int GetItemPosition(nint pidl, out Point point);
    [PreserveSig] int GetSpacing(out Point point);
    [PreserveSig] int GetDefaultSpacing(out Point point);
    [PreserveSig] int GetAutoArrange();
    [PreserveSig] int SelectItem(int i, uint flags);
    [PreserveSig] int SelectAndPositionItems(uint count, nint ids, nint points, uint flags);
    [PreserveSig] int SetGroupBy(in PropertyKey key, bool ascending);
    [PreserveSig] int GetGroupBy(out PropertyKey key, out bool ascending);
    void SetViewProperty(nint id, nint key, nint value);
    void GetViewProperty(nint id, nint key, nint value);
    void SetTileViewProperties(nint id, nint list);
    void SetExtendedTileViewProperties(nint id, nint list);
    void SetText(int type, nint text);
    [PreserveSig] int SetCurrentFolderFlags(uint mask, uint flags);
    [PreserveSig] int GetCurrentFolderFlags(out uint flags);
    [PreserveSig] int GetSortColumnCount(out int count);
    [PreserveSig] int SetSortColumns(in SortColumn column, int count);
    [PreserveSig] int GetSortColumns(out SortColumn column, int count);
    [PreserveSig] int GetItem(int i, in Guid iid, out IShellItem item);
    [PreserveSig] int GetVisibleItem(int start, bool previous, out int index);
    [PreserveSig] int GetSelectedItem(int start, out int index);
    [PreserveSig] int GetSelection(bool includeFolder, out IShellItemArray items);
    [PreserveSig] int GetSelectionState(nint id, out uint flags);
    [PreserveSig] int InvokeVerbOnSelection([MarshalAs(UnmanagedType.LPStr)] string? verb);
    [PreserveSig] int SetViewModeAndIconSize(int mode, int size);
    [PreserveSig] int GetViewModeAndIconSize(out int mode, out int size);
    [PreserveSig] int SetGroupSubsetCount(uint rows);
    [PreserveSig] int GetGroupSubsetCount(out uint rows);
    [PreserveSig] int SetRedraw(bool redraw);
    [PreserveSig] int IsMoveInSameFolder();
    [PreserveSig] int DoRename();
}
