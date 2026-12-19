using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class BookmarkBar
{
    // The root and all bookmark groups use native tree rows, including the expander hit area.
    internal sealed class Sidebar : TreeView
    {
        private readonly BookmarkBar bar;
        private readonly ImageList icons = new() { ColorDepth = ColorDepth.Depth32Bit };
        private readonly System.Windows.Forms.Timer scroll = new() { Interval = 100 };
        private TreeNode? pressedNode;
        private bool rebuilding;
        private bool collapsed;

        internal event Action? RowsChanged;
        internal event Action<int>? ScrollBy;
        internal TreeNode RootNode => Nodes[0];
        internal bool Collapsed => collapsed;
        internal int RowCount { get; private set; }
        internal int ContentWidth { get; private set; }

        internal Sidebar(BookmarkBar bar, bool collapsed)
        {
            this.bar = bar;
            this.collapsed = collapsed;
            AccessibleName = "侧栏书签";
            BorderStyle = BorderStyle.None;
            ShowLines = false;
            ShowRootLines = FullRowSelect = ShowNodeToolTips = AllowDrop = true;
            Scrollable = false;
            HideSelection = true;
            HandleCreated += (_, _) => StyleList();
            MouseDown += (_, e) => pressedNode = HitTest(e.Location).Node;
            MouseUp += MouseReleased;
            KeyDown += OnListKey;
            ItemDrag += (_, e) =>
            {
                pressedNode = null;
                if (e.Button == MouseButtons.Left && e.Item is TreeNode { Tag: Favorite entry } && entry != bar.Root)
                    DragBookmark(this, entry);
            };
            DragEnter += DragOverList;
            DragOver += DragOverList;
            DragLeave += (_, _) => ClearDrop();
            DragDrop += DropOnList;
            scroll.Tick += (_, _) =>
            {
                if (Parent == null) return;
                int y = Parent.PointToClient(Cursor.Position).Y;
                if (y < ItemHeight / 2) ScrollBy?.Invoke(-1);
                if (y > Parent.ClientSize.Height - ItemHeight / 2) ScrollBy?.Invoke(1);
            };
            AfterExpand += (_, _) => MeasureRows();
            AfterCollapse += (_, _) => MeasureRows();
            bar.Refreshed += Reload;
            Reload();
        }

        private void MeasureRows()
        {
            if (rebuilding || Nodes.Count == 0) return;
            int width = 0, count = 0;
            void Measure(TreeNode node)
            {
                count++;
                width = Math.Max(width, node.Bounds.Right);
                if (node.IsExpanded)
                    foreach (TreeNode child in node.Nodes) Measure(child);
            }
            Measure(RootNode);
            RowCount = count;
            ContentWidth = width + LogicalToDeviceUnits(6);
            if (RootNode.Nodes.Count != 0) collapsed = !RootNode.IsExpanded;
            RowsChanged?.Invoke();
        }

        private void StyleList()
        {
            AppTheme.StyleExplorerControl(this);
            BackColor = AppTheme.Paper;
            ForeColor = AppTheme.Ink;
        }

        private static Bitmap Star(int side)
        {
            var image = new Bitmap(side, side);
            using var g = Graphics.FromImage(image);
            using var font = new Font("Segoe MDL2 Assets", side * 0.91f, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb(239, 168, 23));
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString("\uE735", font, brush, new RectangleF(0, 0, side, side), format);
            return image;
        }

        private void Reload()
        {
            rebuilding = true;
            BeginUpdate();
            try
            {
                Font = bar.Font;
                StyleList();
                var size = bar.ImageScalingSize;
                if (icons.Images.Count == 0 || icons.ImageSize != size)
                {
                    ImageList = null;
                    icons.Images.Clear();
                    icons.ImageSize = size;
                    icons.Images.Add(bar.folder);
                    icons.Images.Add(bar.groupIcon);
                    using var star = Star(size.Width);
                    icons.Images.Add(star);
                    _ = icons.Handle;
                    ImageList = icons;
                }
                ItemHeight = Math.Max(bar.LogicalToDeviceUnits(24), Font.Height + bar.LogicalToDeviceUnits(4));
                Indent = bar.LogicalToDeviceUnits(19);
                var expanded = new HashSet<Favorite>();
                void Remember(TreeNodeCollection nodes)
                {
                    foreach (TreeNode n in nodes)
                    {
                        if (n.IsExpanded) expanded.Add((Favorite)n.Tag!);
                        Remember(n.Nodes);
                    }
                }
                Remember(Nodes);
                object? selected = SelectedNode?.Tag;
                pressedNode = null;
                TreeNode? selection = null;
                Nodes.Clear();
                void Add(TreeNodeCollection nodes, Favorite item)
                {
                    bool root = item == bar.Root;
                    int icon = root ? 2 : item.IsGroup ? 1 : 0;
                    var n = nodes.Add("", root ? "书签" : item.Name, icon, icon);
                    n.Tag = item;
                    n.ToolTipText = root ? "拖入标签页或文件夹添加书签，右键新建分组" : Tooltip(item);
                    if (item == selected) selection = n;
                    if (item.Children == null) return;
                    foreach (var child in item.Children) Add(n.Nodes, child);
                    if (root ? !collapsed : expanded.Contains(item)) n.Expand();
                }
                Add(Nodes, bar.Root);
                if (selection != null && !collapsed) SelectedNode = selection;
            }
            finally { EndUpdate(); rebuilding = false; }
            MeasureRows();
        }

        private void MouseReleased(object? sender, MouseEventArgs e)
        {
            var hit = HitTest(e.Location);
            TreeNode? pressed = pressedNode;
            pressedNode = null;
            if (hit.Node != pressed || !ClientRectangle.Contains(e.Location)) return;
            if (hit.Node?.Tag is not Favorite entry)
            {
                if (e.Button == MouseButtons.Right) bar.ShowBarCommands(this, e.Location);
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                SelectedNode = hit.Node;
                if (entry == bar.Root) bar.ShowBarCommands(this, e.Location);
                else bar.ShowActions(entry, PointToScreen(e.Location));
            }
            else if (e.Button == MouseButtons.Middle && entry != bar.Root) bar.Open(entry, true);
            else if (e.Button == MouseButtons.Left && !hit.Location.HasFlag(TreeViewHitTestLocations.PlusMinus))
                Activate(hit.Node);
        }

        internal void Activate(TreeNode node)
        {
            if (node.Tag is not Favorite entry) return;
            if (entry == bar.Root && node.Nodes.Count == 0) bar.ShowBarCommands(this, new Point(node.Bounds.Left, node.Bounds.Bottom));
            else if (entry.IsGroup)
            {
                if (node.IsExpanded) node.Collapse(ignoreChildren: true);
                else node.Expand();
            }
            else bar.Open(entry);
        }

        private void OnListKey(object? sender, KeyEventArgs e)
        {
            if (SelectedNode is not { Tag: Favorite item } node) return;
            switch (e.KeyData)
            {
                case Keys.Enter: Activate(node); break;
                case Keys.Control | Keys.Enter when item != bar.Root: bar.Open(item, true); break;
                case Keys.Apps:
                case Keys.Shift | Keys.F10:
                    var at = new Point(node.Bounds.Left, node.Bounds.Bottom);
                    if (item == bar.Root) bar.ShowBarCommands(this, at);
                    else bar.ShowActions(item, PointToScreen(at));
                    break;
                default: return;
            }
            e.SuppressKeyPress = true;
        }

        private (Favorite Parent, int? Slot, TreeNode? Anchor, bool After) Target(Point p)
        {
            var n = GetNodeAt(p);
            if (n?.Tag is not Favorite item) return (bar.Root, null, null, false);
            if (item == bar.Root) return (bar.Root, null, n, false);
            int y = p.Y - n.Bounds.Top;
            if (item.IsGroup && y >= ItemHeight / 4 && y < 3 * ItemHeight / 4)
                return (item, null, n, false);
            bool after = y >= ItemHeight / 2;
            return (n.Parent?.Tag as Favorite ?? bar.Root, n.Index + (after ? 1 : 0), n, after);
        }

        private void DragOverList(object? sender, DragEventArgs e)
        {
            var hit = Target(PointToClient(new Point(e.X, e.Y)));
            e.Effect = bar.Effect(e, hit.Parent);
            if (e.Effect == DragDropEffects.None) { ClearDrop(); return; }
            scroll.Enabled = Visible;
            MarkDrop(hit.Anchor, hit.Slot == null, hit.After);
        }

        private void DropOnList(object? sender, DragEventArgs e)
        {
            var hit = Target(PointToClient(new Point(e.X, e.Y)));
            ClearDrop();
            bar.DropBookmark(e, hit.Parent, hit.Slot);
        }

        private void ClearDrop()
        {
            scroll.Stop();
            MarkDrop(null, false, false);
        }

        private void MarkDrop(TreeNode? node, bool into, bool after)
        {
            if (!IsHandleCreated) return;
            const uint selectItem = 0x110B, insertMark = 0x111A;
            const int dropHighlight = 8;
            nint target = node?.Handle ?? 0;
            SendMessage(Handle, selectItem, dropHighlight, into ? target : 0);
            SendMessage(Handle, insertMark, after ? 1 : 0, into ? 0 : target);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                bar.Refreshed -= Reload;
                scroll.Dispose();
                icons.Dispose();
            }
            base.Dispose(disposing);
        }

        [DllImport("user32.dll")]
        private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    }
}
