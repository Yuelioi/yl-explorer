namespace YLExplorer;

internal sealed partial class BookmarkBar
{
    private readonly System.Windows.Forms.Timer expandGroup = new() { Interval = 420 };
    private ToolStripItem? hoverTarget;

    private void DragFromBar(Favorite entry)
    {
        // The source menu can disappear as soon as a different group opens.
        // Keep the drag attached to the bar for its entire lifetime.
        ShowItemToolTips = false;
        try { DragBookmark(this, entry); }
        finally
        {
            HoverGroup(null);
            Mark(null);
            if (popup?.Tag is Favorite) popup.Close();
            if (!IsDisposed) ShowItemToolTips = true;
        }
    }

    private void HoverGroup(ToolStripItem? item)
    {
        if (hoverTarget == item) return;
        expandGroup.Stop();
        hoverTarget = item;
        if (item != null) expandGroup.Start();
    }

    private void ExpandHoveredGroup()
    {
        expandGroup.Stop();
        if (dragging == null || hoverTarget is not { IsDisposed: false, Visible: true, Tag: Favorite group } item ||
            !group.IsGroup || Tree.CheckDestination(dragging, group) != null ||
            item.GetCurrentParent() is not { } owner || !item.Bounds.Contains(owner.PointToClient(Cursor.Position))) return;

        if (item is ToolStripButton button)
            ShowGroup(button, group, owner.PointToScreen(new Point(button.Bounds.Left, button.Bounds.Bottom)));
        else if (item is ToolStripMenuItem nested)
        {
            foreach (var sibling in owner.Items.OfType<ToolStripMenuItem>())
                if (sibling != nested && sibling.HasDropDownItems && sibling.DropDown.Visible) sibling.HideDropDown();
            nested.ShowDropDown();
        }
    }

    // Folder centers take children. Above and below a row are insertion slots
    // in the containing group, including the first and last positions.
    private static (Favorite Parent, int? Slot) MenuTarget(Favorite group, int index, int y, int height)
    {
        var child = group.Children![index];
        if (child.IsGroup && y >= height / 4 && y < 3 * height / 4) return (child, null);
        return (group, y < height / 2 ? index : index + 1);
    }

    // ToolStrip routes mouse moves to the item under the pointer, which may
    // already be in a different submenu by the time the drag threshold is met.
    private void ArmMenuDrag(Favorite entry, ContextMenuStrip menu)
    {
        var origin = Cursor.Position;
        var watch = new System.Windows.Forms.Timer { Interval = 15 };
        watch.Tick += (_, _) =>
        {
            if (MouseButtons != MouseButtons.Left || !menu.Visible || dragging != null)
            {
                watch.Dispose();
                return;
            }
            var point = Cursor.Position;
            var size = SystemInformation.DragSize;
            if (Math.Abs(point.X - origin.X) < size.Width && Math.Abs(point.Y - origin.Y) < size.Height) return;
            watch.Dispose();
            DragFromBar(entry);
        };
        watch.Start();
    }

    private void EnableGroupDrag(ToolStripDropDown list, Favorite group)
    {
        Rectangle indicator = Rectangle.Empty;
        list.AllowDrop = true;

        void Indicate(Rectangle bounds, ToolStripItem? expand)
        {
            HoverGroup(expand);
            if (indicator == bounds) return;
            indicator = bounds;
            list.Invalidate();
        }

        void Drag(DragEventArgs e, bool drop)
        {
            var point = list.PointToClient(new Point(e.X, e.Y));
            var item = list.GetItemAt(point);
            e.Effect = DragDropEffects.None;
            int index = item == null ? -1 : list.Items.IndexOf(item);
            var children = group.Children!;
            bool empty = children.Count == 0 && index == 0;
            if (dragging == null || item == null || index < 0 ||
                (!empty && (index >= children.Count || children[index] != item.Tag)))
            {
                Indicate(Rectangle.Empty, null);
                return;
            }
            var bounds = item.Bounds;
            var (target, slot) = empty ? (group, (int?)0) :
                MenuTarget(group, index, point.Y - bounds.Top, bounds.Height);
            e.Effect = Effect(e, target);
            if (drop || e.Effect == DragDropEffects.None)
            {
                Indicate(Rectangle.Empty, null);
                if (drop && e.Effect == DragDropEffects.Move) DropBookmark(e, target, slot);
                return;
            }
            if (slot == null || empty)
                Indicate(Rectangle.Inflate(bounds, -2, -1), slot == null ? item : null);
            else
            {
                int y = slot == index ? bounds.Top : bounds.Bottom;
                Indicate(new Rectangle(bounds.Left + 2, y - 1, bounds.Width - 4, 2), null);
            }
        }
        list.DragEnter += Over;
        list.DragOver += Over;
        void Over(object? sender, DragEventArgs e) => Drag(e, false);
        list.DragLeave += (_, _) => Indicate(Rectangle.Empty, null);
        list.DragDrop += (_, e) => Drag(e, true);
        list.Paint += (_, e) =>
        {
            if (indicator.IsEmpty) return;
            using var pen = new Pen(SystemInformation.HighContrast ? SystemColors.Highlight : AppTheme.Accent);
            if (indicator.Height == 2) e.Graphics.FillRectangle(pen.Brush, indicator);
            else e.Graphics.DrawRectangle(pen, indicator);
        };
    }
}
