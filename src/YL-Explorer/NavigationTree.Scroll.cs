using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class NavigationTree
{
    internal readonly record struct ScrollState(int Count, int Position, int MaxX, int Column);
    private RowObserver? observer;
    internal event Action<ScrollState, bool>? RowsChanged;

    internal void WatchScrolling(bool enabled)
    {
        observer?.ReleaseHandle();
        observer = enabled ? new RowObserver(this) : null;
        ObserveRows();
    }

    private void ObserveRows()
    {
        if (observer != null && observer.Handle == 0 && Rows != 0) observer.AssignHandle(Rows);
    }

    // Shell enumeration and keyboard navigation can change the range without a form layout.
    private sealed class RowObserver(NavigationTree owner) : NativeWindow
    {
        private bool pending;
        private ScrollState previous;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (pending || m.Msg is not (0xF or 0x114 or 0x115 or 0x100 or 0x20A) || Handle == 0 || !owner.IsHandleCreated) return;
            pending = true;
            owner.BeginInvoke(() =>
            {
                pending = false;
                if (Handle == 0 || owner.observer != this) return;
                var current = owner.ScrollMetrics();
                if (current == previous) return;
                bool rangeChanged = current.Count != previous.Count || current.MaxX != previous.MaxX;
                previous = current;
                owner.RowsChanged?.Invoke(current, rangeChanged);
            });
        }
    }

    internal ScrollState ScrollMetrics()
    {
        nint rows = Rows;
        if (rows == 0) return default;
        int style = GetWindowLong(rows, -16);
        int maxX = 0, column = 0;
        if ((style & 0x00100000) != 0)
        {
            var info = new ScrollInfo { Size = Marshal.SizeOf<ScrollInfo>(), Mask = 7 }; // range, page and position
            if (GetScrollInfo(rows, 0, ref info))
            {
                maxX = Math.Max(0, info.Max + 1 - info.Page);
                column = info.Position;
            }
        }
        if ((style & 0x00200000) != 0)
        {
            GetScrollRange(rows, 1, out _, out int last);
            return new(last + 1, GetScrollPos(rows, 1), maxX, column);
        }

        // With no vertical bar there are at most a viewport of expanded items.
        const uint nextItem = 0x110A;
        int count = 0;
        for (nint n = SendMessage(rows, nextItem, 0, 0); n != 0; n = SendMessage(rows, nextItem, 6, n))
            count++;
        return new(count, 0, maxX, column);
    }

    internal void ScrollToColumn(int x)
    {
        nint rows = Rows;
        if (rows != 0 && GetScrollPos(rows, 0) != x)
            SendMessage(rows, 0x114, (x << 16) | 4, 0); // WM_HSCROLL, SB_THUMBPOSITION
    }

    internal bool ScrollWheel(Message wheel, int upRows)
    {
        nint rows = Rows;
        if (rows == 0 || (upRows > 0 && GetScrollPos(rows, 1) < upRows)) return false;
        // Let SysTreeView32 move the viewport in one operation, without walking
        // through the intervening items or forcing an animated first-visible item.
        SendMessage(rows, 0x20A, wheel.WParam, wheel.LParam);
        return true;
    }

    internal void ScrollToRow(int position)
    {
        var rows = Rows;
        if (rows == 0) return;
        int delta = position - GetScrollPos(rows, 1);
        if (delta == 0) return;
        const uint nextItem = 0x110A, select = 0x110B;
        const int firstVisible = 5, nextVisible = 6, previousVisible = 7;
        nint item = SendMessage(rows, nextItem, firstVisible, 0);
        for (int i = 0; i < Math.Abs(delta) && item != 0; i++)
            item = SendMessage(rows, nextItem, delta > 0 ? nextVisible : previousVisible, item);
        if (item != 0) SendMessage(rows, select, firstVisible, item);
    }

    [DllImport("user32.dll")]
    private static extern int GetScrollPos(nint window, int bar);
    [StructLayout(LayoutKind.Sequential)]
    private struct ScrollInfo { internal int Size, Mask, Min, Max, Page, Position, Track; }
    [DllImport("user32.dll")]
    private static extern bool GetScrollInfo(nint window, int bar, ref ScrollInfo info);
    [DllImport("user32.dll")]
    private static extern bool GetScrollRange(nint window, int bar, out int min, out int max);
}
