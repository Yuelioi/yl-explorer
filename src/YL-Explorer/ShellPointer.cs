using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private int pointerRequest;
    private nint previousList;
    private Point previousPoint;
    private uint previousClick;

    private bool DoubleClickInList(nint list, nint coordinates)
    {
        var point = new Point((short)(long)coordinates, (short)((long)coordinates >> 16));
        var now = GetMessageTime();
        var box = SystemInformation.DoubleClickSize;
        // DirectUI delivers two independent clicks. Match their releases using Windows' timing and distance.
        bool match = previousList == list && unchecked(now - previousClick) <= SystemInformation.DoubleClickTime &&
            Math.Abs(previousPoint.X - point.X) <= box.Width / 2 && Math.Abs(previousPoint.Y - point.Y) <= box.Height / 2;
        previousList = match ? 0 : list;
        previousPoint = point;
        previousClick = now;
        return match;
    }

    // Query only the native list under the pointer, without simulating a left click. This
    // keeps the user's selection intact and never invokes a file's default action.
    private async void FilePointer(ExplorerPane pane, nint target, nint coordinates, bool middle)
    {
        Point screen = new((short)(long)coordinates, (short)((long)coordinates >> 16));
        if (!ClientToScreen(target, ref screen)) return;
        var location = pane.FolderPath;
        var query = pane.Results;
        int request = ++pointerRequest;
        try
        {
            var hit = await Task.Run(() => ShellPointer.Read(target, screen));
            if (hit == null || closing || pane.IsDisposed || request != pointerRequest || Active != pane ||
                location != pane.FolderPath || query != pane.Results) return;
            if (middle && hit.Index >= 0 && pane.FolderAt(hit.Index, hit.Name) is { } path) OpenTab(path, false);
            if (!middle && hit.Index == -1) History(ExplorerPane.ParentFolder);
        }
        catch (COMException) { /* The Shell view changed during hit testing. */ }
    }

    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref Point point);
    [DllImport("user32.dll")] private static extern uint GetMessageTime();
}

internal sealed partial class ExplorerPane
{
    internal string? FolderAt(int index, string name)
    {
        string? result = null;
        if (index < 0 || index >= Count(false)) return null;
        WithView(view =>
        {
            if (view.GetItem(index, typeof(IShellItem).GUID, out var item) < 0 || item == null) return;
            try
            {
                const uint folder = 0x20000000;
                if (item.GetAttributes(folder, out var attributes) >= 0 && (attributes & folder) != 0 &&
                    item.GetDisplayName(0, out var display) >= 0 && display == name &&
                    item.GetDisplayName(ShellItems.ParsingName, out var path) >= 0) result = path;
            }
            finally { Marshal.ReleaseComObject(item); }
        });
        return result;
    }
}

internal static class ShellPointer
{
    internal sealed record Hit(int Index, string Name);
    private static readonly Guid Automation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");

    // UI Automation must run outside the owning STA. A column header, scroll bar or
    // unknown element never counts as empty space.
    internal static Hit? Read(nint target, Point screen)
    {
        if (WindowFromPoint(screen) != target) return null;
        var ui = (IAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(Automation, true)!)!;
        IElement? element = null;
        IWalker? walker = null;
        try
        {
            ui.ElementFromPoint(screen, out element);
            ui.ControlViewWalker(out walker);
            for (int i = 0; i < 4 && element != null; ++i)
            {
                if (Property(element, 30002) is not int pid || pid != Environment.ProcessId) return null;
                object role = Property(element, 30003);
                if (role is 50008 && i == 0 && Property(element, 30012) is "UIItemsView") return new Hit(-1, "");
                if (role is 50007 && Property(element, 30012) is "UIItem" &&
                    Property(element, 30011) is string id && int.TryParse(id, out int index) && index >= 0 &&
                    Property(element, 30005) is string name)
                    return new Hit(index, name);
                if (role is not (50004 or 50020 or 50006 or 50002)) return null;
                walker.GetParentElement(element, out var parent);
                Marshal.ReleaseComObject(element);
                element = parent;
            }
            return null;
        }
        finally
        {
            if (element != null) Marshal.ReleaseComObject(element);
            if (walker != null) Marshal.ReleaseComObject(walker);
            Marshal.ReleaseComObject(ui);
        }
    }

    private static object Property(IElement element, int property)
    {
        element.GetCurrentPropertyValue(property, out object value);
        return value;
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point screen);

    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAutomation
    {
        void _VtblGap1_4();
        void ElementFromPoint(Point point, out IElement element);
        void _VtblGap2_6();
        void ControlViewWalker(out IWalker walker);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void _VtblGap1_7();
        void GetCurrentPropertyValue(int property, [MarshalAs(UnmanagedType.Struct)] out object value);
    }

    [ComImport, Guid("4042C624-389C-4AFC-A630-9DF854A541FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWalker
    {
        void GetParentElement(IElement element, out IElement parent);
    }
}
