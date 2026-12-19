using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class NavigationTree : Panel
{
    private static readonly Guid TreeClass = new("AE054212-3535-4430-83ED-D501AA6680E6");
    private const string QuickAccess = "shell:" + Preferences.QuickAccess;
    private bool expandComputer = true;
    private INameSpaceTreeControl? tree;
    private uint cookie;
    private nint window;
    private bool syncing;
    private string? synchronizedNode;
    private int changeId, initialSelection;

    internal event Action<string, bool>? Browse;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        tree = (INameSpaceTreeControl)Activator.CreateInstance(Type.GetTypeFromCLSID(TreeClass, true)!)!;
        var bounds = TreeBounds();
        const uint expandos = 0x41, fullRow = 8, springExpand = 0x10, keepSelection = 0x80,
            horizontalScroll = 0x20, tabStop = 0x20000, fadeArrows = 0x200000;
        // NSTCS_AUTOHSCROLL replaces the native horizontal scrollbar with hover panning.
        tree.Initialize(Handle, in bounds, expandos | fullRow | springExpand | keepSelection | horizontalScroll | tabStop | fadeArrows);
        ((IOleWindow)tree).GetWindow(out window);
        ApplyTheme();
        SetRowHeight();
        AddRoots();
        ObserveRows();
    }

    private void ExpandComputer(bool expand)
    {
        if (tree == null || hiddenItems.HasFlag(NavigationItem.Computer)) return;
        const uint expanded = 2;
        Marshal.ThrowExceptionForHR(ShellItems.SHCreateItemFromParsingName(ExplorerPane.ThisPc, 0, typeof(IShellItem).GUID, out var pc));
        try { _ = tree.SetItemState(pc, expanded, expand ? expanded : 0); }
        finally { Marshal.ReleaseComObject(pc); }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PositionTree();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        PositionTree();
        SetRowHeight();
    }

    // Inset the whole native control so the expander's hit area moves with its glyph.
    private Rect TreeBounds() => new(Math.Min(ClientSize.Width, LogicalToDeviceUnits(7)),
        Math.Min(ClientSize.Height, LogicalToDeviceUnits(5)), ClientSize.Width, ClientSize.Height);

    private void PositionTree()
    {
        if (window == 0) return;
        var b = TreeBounds();
        MoveWindow(window, b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top, true);
    }

    private nint Rows => window == 0 ? 0 : FindWindowEx(window, 0, "SysTreeView32", null);

    internal bool TryScrollHorizontally(Message wheel)
    {
        const int shift = 0x0004, control = 0x0008, style = -16, horizontal = 0x00100000;
        if ((wheel.WParam & (shift | control)) != shift || !Visible || window == 0 ||
            !RectangleToScreen(ClientRectangle).Contains(new Point(unchecked((int)wheel.LParam)))) return false;

        // Without a horizontal range the native tree treats WM_MOUSEHWHEEL as a vertical scroll.
        nint rows = Rows;
        if (rows == 0 || (GetWindowLong(rows, style) & horizontal) == 0) return false;
        const uint horizontalWheel = 0x020E;
        int delta = (short)(wheel.WParam >> 16);
        SendMessage(rows, horizontalWheel, -delta << 16, wheel.LParam);
        return true;
    }

    internal void ApplyTheme()
    {
        BackColor = AppTheme.Paper;
        if (tree == null || window == 0) return;
        tree.SetTheme(AppTheme.Dark ? "DarkMode_Explorer" : "Explorer");
        var rows = Rows;
        if (rows == 0) return;
        SendMessage(rows, 0x111D, 0, AppTheme.Dark ? ColorTranslator.ToWin32(AppTheme.Paper) : -1); // TVM_SETBKCOLOR
        SendMessage(rows, 0x111E, 0, AppTheme.Dark ? ColorTranslator.ToWin32(AppTheme.Ink) : -1); // TVM_SETTEXTCOLOR
    }

    private void SetRowHeight()
    {
        const uint setItemHeight = 0x111B; // TVM_SETITEMHEIGHT
        nint rows = Rows;
        if (rows != 0) SendMessage(rows, setItemHeight, Math.Max(LogicalToDeviceUnits(24), Font.Height + LogicalToDeviceUnits(4)), 0);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        observer?.ReleaseHandle();
        changeId++;
        synchronizedNode = null;
        window = 0;
        if (tree != null)
        {
            _ = tree.TreeUnadvise(cookie);
            Marshal.FinalReleaseComObject(tree);
            tree = null;
        }
        base.OnHandleDestroyed(e);
    }

    internal void Follow(string location)
    {
        if (tree == null) return;
        changeId++;
        // The file view may have taken focus since the user clicked a tree item.
        // Avoid resolving and selecting the same path again.
        if (string.Equals(SelectedLocation(), location, StringComparison.OrdinalIgnoreCase))
        {
            synchronizedNode = location;
            return;
        }
        if (ShellItems.SHCreateItemFromParsingName(ShellItems.ParseLocation(location), 0, typeof(IShellItem).GUID, out var item) < 0) return;
        try
        {
            syncing = true;
            const uint selectedWithoutExpanding = 0x10;
            _ = tree.SetItemState(item, selectedWithoutExpanding, selectedWithoutExpanding);
            // Shell may select the nearest visible ancestor and report it after SetItemState
            // returns. Its highlight is not a request to leave the folder in the new tab.
            synchronizedNode = SelectedLocation();
        }
        finally { syncing = false; Marshal.ReleaseComObject(item); }
    }

    internal string? SelectedLocation()
    {
        if (tree == null || tree.GetSelectedItems(out var items) < 0 || items == null) return null;
        try { return ShellItems.SingleName(items, ShellItems.ParsingName); }
        finally { Marshal.ReleaseComObject(items); }
    }

    private void SelectLocation(IShellItemArray items)
    {
        if (tree == null || !IsHandleCreated) return;
        // The Shell scrolls to the restored drive asynchronously. Only on first open,
        // leave the pinned locations in view without changing the selected folder.
        if (initialSelection == changeId && !ContainsFocus && !hiddenItems.HasFlag(NavigationItem.QuickAccess))
        {
            int initial = changeId;
            initialSelection = -1;
            BeginInvoke(() =>
            {
                if (tree == null || initial != changeId || ContainsFocus) return;
                if (ShellItems.SHCreateItemFromParsingName(QuickAccess, 0, typeof(IShellItem).GUID, out var quick) < 0) return;
                try { _ = tree.EnsureItemVisible(quick); }
                finally { Marshal.ReleaseComObject(quick); }
            });
        }
        if (syncing || !ContainsFocus) return;
        string? location = ShellItems.SingleName(items, ShellItems.ParsingName);
        if (string.IsNullOrEmpty(location) ||
            string.Equals(location, synchronizedNode, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(location, SelectedLocation(), StringComparison.OrdinalIgnoreCase)) return;
        synchronizedNode = null;
        Request(location, (ModifierKeys & Keys.Control) != 0);
    }

    private void Request(string location, bool newTab)
    {
        int request = ++changeId;
        BeginInvoke(() => { if (request == changeId) Browse?.Invoke(location, newTab); });
    }

    [DllImport("user32.dll")]
    private static extern bool MoveWindow(nint window, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string className, string? title);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Rect(int Left, int Top, int Right, int Bottom);

    [ComImport, Guid("00000114-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleWindow { void GetWindow(out nint hwnd); }

    [ComImport, Guid("028212A3-B627-47E9-8856-C14265554E4F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INameSpaceTreeControl
    {
        void Initialize(nint parent, in Rect bounds, uint style);
        void TreeAdvise([MarshalAs(UnmanagedType.IUnknown)] object events, out uint cookie);
        [PreserveSig] int TreeUnadvise(uint cookie);
        void AppendRoot(IShellItem item, uint flags, uint style, IShellItemFilter? filter);
        void InsertRoot(int index, IShellItem item, uint flags, uint style, nint filter);
        void RemoveRoot(IShellItem item);
        void RemoveAllRoots();
        void GetRootItems(out IShellItemArray items);
        [PreserveSig] int SetItemState(IShellItem item, uint mask, uint flags);
        [PreserveSig] int GetItemState(IShellItem item, uint mask, out uint flags);
        [PreserveSig] int GetSelectedItems(out IShellItemArray items);
        void GetItemCustomState(IShellItem item, out int state);
        void SetItemCustomState(IShellItem item, int state);
        [PreserveSig] int EnsureItemVisible(IShellItem item);
        void SetTheme([MarshalAs(UnmanagedType.LPWStr)] string theme);
    }

    [ComImport, Guid("93D77985-B3D8-4484-8318-672CDDA002CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITreeEvents
    {
        [PreserveSig] int OnItemClick(IShellItem item, uint hit, uint click);
        [PreserveSig] int OnPropertyItemCommit(nint item);
        [PreserveSig] int OnItemStateChanging(nint item, uint mask, uint state);
        [PreserveSig] int OnItemStateChanged(nint item, uint mask, uint state);
        [PreserveSig] int OnSelectionChanged(IShellItemArray items);
        [PreserveSig] int OnKeyboardInput(uint msg, nint wParam, nint lParam);
        [PreserveSig] int OnBeforeExpand(nint item);
        [PreserveSig] int OnAfterExpand(nint item);
        [PreserveSig] int OnBeginLabelEdit(nint item);
        [PreserveSig] int OnEndLabelEdit(nint item);
        [PreserveSig] int OnGetToolTip(nint item, nint text, int size);
        [PreserveSig] int OnBeforeItemDelete(nint item);
        [PreserveSig] int OnItemAdded(nint item, int root);
        [PreserveSig] int OnItemDeleted(nint item, int root);
        [PreserveSig] int OnBeforeContextMenu(nint item, in Guid iid, out nint result);
        [PreserveSig] int OnAfterContextMenu(nint item, nint menu, in Guid iid, out nint result);
        [PreserveSig] int OnBeforeStateImageChange(nint item);
        [PreserveSig] int OnGetDefaultIconIndex(nint item, out int normal, out int open);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class TreeEvents(NavigationTree owner) : ITreeEvents
    {
        private const int NotImplemented = unchecked((int)0x80004001);
        public int OnSelectionChanged(IShellItemArray items) { owner.SelectLocation(items); return 0; }
        public int OnItemClick(IShellItem item, uint hit, uint click)
        {
            uint button = click & 3;
            if (button is 1 or 2 && (hit & 0x66) != 0 &&
                item.GetDisplayName(ShellItems.ParsingName, out string location) >= 0)
                owner.Request(location, button == 2 || (ModifierKeys & Keys.Control) != 0);
            return 1;
        }
        public int OnPropertyItemCommit(nint item) => NotImplemented;
        public int OnItemStateChanging(nint item, uint mask, uint state) => 0;
        public int OnItemStateChanged(nint item, uint mask, uint state) => 0;
        public int OnKeyboardInput(uint msg, nint wParam, nint lParam) => 1;
        public int OnBeforeExpand(nint item) => 0;
        public int OnAfterExpand(nint item) => 0;
        public int OnBeginLabelEdit(nint item) => 0;
        public int OnEndLabelEdit(nint item) => 0;
        public int OnGetToolTip(nint item, nint text, int size) => NotImplemented;
        public int OnBeforeItemDelete(nint item) => 0;
        public int OnItemAdded(nint item, int root) => 0;
        public int OnItemDeleted(nint item, int root) => 0;
        public int OnBeforeContextMenu(nint item, in Guid iid, out nint result) { result = 0; return NotImplemented; }
        public int OnAfterContextMenu(nint item, nint menu, in Guid iid, out nint result) { result = 0; return NotImplemented; }
        public int OnBeforeStateImageChange(nint item) => 0;
        public int OnGetDefaultIconIndex(nint item, out int normal, out int open) { normal = open = -1; return NotImplemented; }
    }
}
