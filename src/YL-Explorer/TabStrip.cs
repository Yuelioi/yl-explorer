namespace YLExplorer;

internal sealed class TabStrip : Panel
{
    internal static readonly Color Bar = Color.FromArgb(235, 239, 244);
    private static readonly Color Ink = Color.FromArgb(30, 34, 40);
    private Preferences options = Preferences.Default;
    private bool Dark => options.Theme == BarTheme.Dark;
    private Color Inactive => Dark ? Color.FromArgb(24, 33, 48) : Bar;
    private Color ActiveTab => Dark ? Color.FromArgb(77, 93, 118) : Color.White;
    private static readonly Color Hover = Color.FromArgb(245, 248, 251);
    private readonly ToolTip tips = new() { AutoPopDelay = 5000, InitialDelay = 450 };
    private readonly List<TabChip> entries = [];
    private readonly List<(int Index, Button Name, Button? Close)> chips = [];
    private readonly Font symbols = new("Segoe MDL2 Assets", 8.5f);
    private readonly Font closeSymbol = new("Segoe MDL2 Assets", 6.5f);
    private readonly Dictionary<StockIconId, Bitmap> icons = [];
    private readonly Button logo, add, more;
    internal Control NewTabButton => add;
    internal Control ToolsButton => logo;
    private readonly System.Windows.Forms.Timer hoverTimer = new() { Interval = 550 };
    private ContextMenuStrip? popup;
    private int active, firstVisible, hoverTab = -1, indicator = -1;
    private bool arranging;
    private static TabStrip? dragSource;
    private int dragIndex = -1;
    private bool cancelled;
    private const string TabFormat = "YL-Explorer.LiveTab";
    private sealed record TabChip(string Name, string Path, bool Pinned, bool Search)
    {
        public string Hint => System.IO.Path.IsPathFullyQualified(Path) ? Name + Environment.NewLine + Path : Name;
        public StockIconId Icon => Search ? StockIconId.Find :
            Path == ExplorerPane.ThisPc ? StockIconId.DesktopPC : StockIconId.Folder;
    }

    internal event Action<int>? SelectTab, CloseTab, TabMenu;
    internal event Action<int, int>? MoveTab;
    internal event Action<int, ExplorerWindow, int>? TransferTab;
    internal event Action<int, Point>? DetachTab;
    internal event Action<string[]>? OpenDropped;
    internal event Action? NewTab, Tools;

    internal void Apply(Preferences preferences)
    {
        options = preferences;
        BackColor = Dark ? Color.FromArgb(24, 33, 48) : Bar;
        foreach (var button in new[] { logo, add, more })
        {
            button.BackColor = BackColor;
            button.ForeColor = Dark ? Color.White : Ink;
            button.FlatAppearance.MouseOverBackColor = Dark ? ActiveTab : Hover;
        }
        tips.SetToolTip(add, add.AccessibleName = options.WithHint("新建标签", TabAction.New));
        tips.SetToolTip(logo, logo.AccessibleName = options.WithHint("YL-Explorer · 工具与设置", "Alt+M"));
        Arrange();
    }

    internal TabStrip()
    {
        BackColor = Bar;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "标签页";
        logo = Make("", "YL-Explorer · 工具与设置（Alt+M）", () => Tools?.Invoke());
        SetLogo();
        add = Make("\uE710", "新建标签（Ctrl+T）", () => NewTab?.Invoke());
        more = Make("\uE70D", "全部标签", ShowOverflow);
        add.Font = more.Font = symbols;
        BindDrop(this);
        hoverTimer.Tick += (_, _) =>
        {
            hoverTimer.Stop();
            if (hoverTab >= 0 && hoverTab != active) SelectTab?.Invoke(hoverTab);
        };
    }

    private void SetLogo()
    {
        // Read the DPI-specific frame from the EXE, not a resized taskbar icon.
        using var small = Icon.ExtractIcon(Application.ExecutablePath, 0, Px(16));
        var previous = logo.Image;
        logo.Image = small?.ToBitmap();
        previous?.Dispose();
    }

    internal bool IsWindowSpace(Point point) => point.X >= add.Right && (!more.Visible || point.X < more.Left);

    protected override void WndProc(ref Message m)
    {
        // Let the top-level window own native moving/resizing. Keep tab targets as
        // client controls so their drag-and-drop and context menus stay independent.
        const int hitTest = 0x84, transparent = -1;
        if (m.Msg == hitTest && IsHandleCreated)
        {
            var pt = PointToClient(new Point(unchecked((int)m.LParam)));
            if (pt.Y < logo.Top || IsWindowSpace(pt))
            {
                m.Result = transparent;
                return;
            }
        }
        base.WndProc(ref m);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ClearIcons();
        SetLogo();
        Arrange();
    }

    // Stock icons don't touch the filesystem or reconnect sleeping network drives.
    private Bitmap IconFor(StockIconId id)
    {
        if (!icons.TryGetValue(id, out var image))
        {
            using var icon = SystemIcons.GetStockIcon(id, Px(16));
            icons.Add(id, image = icon.ToBitmap());
        }
        return image;
    }

    private void ClearIcons()
    {
        foreach (var image in icons.Values) image.Dispose();
        icons.Clear();
    }

    internal void RefreshTabs(IEnumerable<(string Name, string Path, bool Pinned, bool Search)> items, int selected)
    {
        entries.Clear();
        entries.AddRange(items.Select(x => new TabChip(x.Name, x.Path, x.Pinned, x.Search)));
        active = selected;
        Arrange();
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        if (more != null) Arrange();
    }

    private int Px(int value) => (int)Math.Round(value * DeviceDpi / 96d);
    private void Arrange()
    {
        if (arranging || IsDisposed || Width < 10) return;
        arranging = true;
        SuspendLayout();
        try
        {
            int top = FindForm()?.WindowState == FormWindowState.Maximized ? 0 : Px(4);
            int height = Math.Max(Px(18), Height - top);
            logo.Bounds = new Rectangle(0, top, Px(30), height);
            int room = Math.Max(1, Width - logo.Width - Px(84));
            int minWidth = Px(100);
            int slots = Math.Max(1, (room - Px(32)) / minWidth);
            bool overflow = entries.Count * minWidth > room;
            if (overflow) room -= Px(32);
            int count = overflow ? Math.Min(slots, entries.Count) : entries.Count;
            // Keep the clicked tab under the pointer. Scroll only if the new selection
            // falls outside the visible range, including after a resize or a close.
            int start = firstVisible = count == 0 ? 0 : Math.Clamp(firstVisible,
                Math.Max(0, active - count + 1), Math.Min(active, entries.Count - count));
            int width = Math.Min(Px(options.TabWidth), Math.Max(1, room / Math.Max(count, 1)));
            int left = logo.Right;
            bool rebuild = chips.Count != count || (count > 0 && chips[0].Index != start) ||
                chips.Any(c => (c.Close == null) != entries[c.Index].Pinned);
            if (rebuild)
            {
                foreach (var chip in chips) { Remove(chip.Name); if (chip.Close != null) Remove(chip.Close); }
                chips.Clear();
            }
            for (int i = start; i < start + count; ++i)
            {
                int index = i;
                var item = entries[index];
                if (rebuild)
                {
                    var name = Make("", "", () => SelectTab?.Invoke(index), new TabLabel(symbols));
                    Point press = Point.Empty;
                    name.MouseDown += (_, e) =>
                    {
                        press = e.Location;
                        if ((e.Button == MouseButtons.Middle && options.MiddleClose) ||
                            (e.Button == MouseButtons.Left && e.Clicks == 2 && options.DoubleClose))
                            BeginInvoke(() => CloseTab?.Invoke(index));
                        if (e.Button == MouseButtons.Right) TabMenu?.Invoke(index);
                    };
                    name.MouseMove += (_, e) =>
                    {
                        if (e.Button != MouseButtons.Left || !name.Capture || dragSource != null) return;
                        if (Math.Abs(e.X - press.X) >= SystemInformation.DragSize.Width ||
                            Math.Abs(e.Y - press.Y) >= SystemInformation.DragSize.Height)
                            StartDrag(index);
                    };
                    Button? close = null;
                    if (!item.Pinned)
                    {
                        close = Make("\uE8BB", "", () => CloseTab?.Invoke(index));
                        close.Font = closeSymbol;
                        close.FlatAppearance.MouseOverBackColor = Color.FromArgb(248, 213, 212);
                    }
                    chips.Add((index, name, close));
                }
                var chip = chips[i - start];
                var bg = i == active ? ActiveTab : Inactive;
                int closeWidth = chip.Close == null ? 0 : Px(22);
                int inset = Px(7), y = top > 0 ? top + 1 : 0;
                int labelWidth = Math.Max(1, width - closeWidth - 2 * inset);
                chip.Name.Bounds = new Rectangle(left + inset, y, labelWidth, Height - y - 1);
                chip.Name.BackColor = bg;
                chip.Name.ForeColor = Dark ? Color.White : i == active ? Ink : Color.FromArgb(65, 74, 86);
                chip.Name.FlatAppearance.MouseOverBackColor = i == active ? bg : Dark ? Color.FromArgb(49, 61, 79) : Hover;
                chip.Name.Image = item.Pinned ? null : IconFor(item.Icon);
                chip.Name.Text = item.Name;
                chip.Name.AccessibleName = (item.Pinned ? "固定标签 " : "标签 ") + item.Name;
                chip.Name.AccessibleDescription = Path.IsPathFullyQualified(item.Path) ? item.Path : null;
                tips.SetToolTip(chip.Name, item.Hint);
                if (chip.Close != null)
                {
                    chip.Close.BackColor = bg;
                    chip.Close.ForeColor = Dark ? Color.WhiteSmoke : Color.FromArgb(98, 106, 117);
                    chip.Close.FlatAppearance.MouseOverBackColor = Dark ? Color.FromArgb(180, 50, 56) : Color.FromArgb(248, 213, 212);
                    chip.Close.Bounds = new Rectangle(chip.Name.Right, y, closeWidth, chip.Name.Height);
                    chip.Close.AccessibleName = "关闭 " + item.Name;
                    tips.SetToolTip(chip.Close, chip.Close.AccessibleName);
                }
                left += width;
            }
            add.Bounds = new Rectangle(left + Px(4), top, Px(30), height - 1);
            more.Visible = overflow;
            more.Bounds = new Rectangle(Width - Px(32), top, Px(30), height - 1);
            Invalidate();
        }
        finally { ResumeLayout(); arranging = false; }
    }

    private void Remove(Button button)
    {
        tips.SetToolTip(button, null);
        button.Dispose();
    }

    private class StripButton : Button
    {
        // The native file view can take focus while WinForms still considers the
        // last clicked button the form default. Keep only real keyboard focus cues.
        public override void NotifyDefault(bool value) { }
    }

    // WinForms' automatic ellipsis can wrap an image and its caption onto different
    // lines. Keep the icon anchored and give the text exactly the remaining space.
    private sealed class TabLabel : StripButton
    {
        private readonly Font pin;
        internal TabLabel(Font pin)
        {
            this.pin = pin;
            SetStyle(ControlStyles.StandardDoubleClick, true);
        }
        private bool hot;
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(hot ? FlatAppearance.MouseOverBackColor : BackColor);
            int x = LogicalToDeviceUnits(3);
            int side = LogicalToDeviceUnits(16);
            if (Image != null) e.Graphics.DrawImage(Image, x, (Height - side) / 2, side, side);
            else TextRenderer.DrawText(e.Graphics, "\uE718", pin, new Rectangle(x, 0, side, Height),
                ForeColor, TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            x += side + LogicalToDeviceUnits(4);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(x, 0, Math.Max(1, Width - x), Height),
                ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
        }
    }

    private Button Make(string text, string help, Action click, Button? control = null)
    {
        var button = control ?? new StripButton();
        button.FlatStyle = FlatStyle.Flat;
        button.ForeColor = Ink;
        button.BackColor = Bar;
        button.Text = text;
        button.UseMnemonic = false;
        button.AccessibleName = help;
        button.AccessibleRole = AccessibleRole.PushButton;
        button.TabStop = false;
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Hover;
        button.Click += (_, _) => { if (dragSource == null) BeginInvoke(click); };
        Controls.Add(button);
        tips.SetToolTip(button, help);
        BindDrop(button);
        return button;
    }

    internal static Favorite? DraggedBookmark(IDataObject? data)
    {
        if (dragSource is not { } source || data?.GetDataPresent(TabFormat) != true ||
            (uint)source.dragIndex >= source.entries.Count) return null;
        var tab = source.entries[source.dragIndex];
        if (!Workspace.ValidLocation(tab.Path)) return null;
        string name = tab.Search ? Path.GetFileName(Path.TrimEndingDirectorySeparator(tab.Path)) : tab.Name;
        return new Favorite(tab.Path, Favorite.Shorten(string.IsNullOrWhiteSpace(name) ? tab.Path : name));
    }

    private void StartDrag(int index)
    {
        dragSource = this;
        dragIndex = index;
        cancelled = false;
        try
        {
            var effect = DoDragDrop(new DataObject(TabFormat, "move"), DragDropEffects.Move | DragDropEffects.Link);
            var end = Cursor.Position;
            if (effect == DragDropEffects.None && !cancelled && entries.Count > 1 && !IsDisposed &&
                !Rectangle.Inflate(RectangleToScreen(ClientRectangle), 0, Px(20)).Contains(end))
                BeginInvoke(() => DetachTab?.Invoke(index, end));
        }
        finally { dragSource = null; dragIndex = -1; if (!IsDisposed) ResetDrag(); }
    }

    protected override void OnQueryContinueDrag(QueryContinueDragEventArgs e)
    {
        base.OnQueryContinueDrag(e);
        if (e.EscapePressed || e.Action == DragAction.Cancel) cancelled = true;
    }

    private int IndexAt(int screenX)
    {
        int x = PointToClient(new Point(screenX, 0)).X;
        foreach (var chip in chips) if (x < (chip.Close ?? chip.Name).Right) return chip.Index;
        return entries.Count;
    }

    private void BindDrop(Control target)
    {
        target.AllowDrop = true;
        target.DragEnter += DragAt;
        target.DragOver += DragAt;
        target.DragLeave += (_, _) => ResetDrag();
        target.DragDrop += (_, e) =>
        {
            ResetDrag();
            if (e.Effect == DragDropEffects.None) return;
            if (dragSource is { } source && e.Data?.GetDataPresent(TabFormat) == true)
            {
                int from = source.dragIndex, to = IndexAt(e.X);
                if (source == this)
                    BeginInvoke(() => MoveTab?.Invoke(from, Math.Min(to, entries.Count - 1)));
                else if (FindForm() is ExplorerWindow window)
                    source.BeginInvoke(() => source.TransferTab?.Invoke(from, window, to));
            }
            else if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
                BeginInvoke(() => OpenDropped?.Invoke(paths));
        };
    }

    private void DragAt(object? sender, DragEventArgs e)
    {
        e.Effect = DragDropEffects.None;
        int index = IndexAt(e.X);
        if (dragSource != null && e.Data?.GetDataPresent(TabFormat) == true)
        {
            e.Effect = e.AllowedEffect & DragDropEffects.Move;
            if (indicator != index) { indicator = index; Invalidate(); }
        }
        else if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            e.Effect = (e.AllowedEffect & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffect & DragDropEffects.Copy;
            if (hoverTab == index) return;
            hoverTimer.Stop();
            hoverTab = index < entries.Count ? index : -1;
            if (hoverTab >= 0 && hoverTab != active) hoverTimer.Start();
        }
    }

    private void ResetDrag()
    {
        hoverTimer.Stop();
        indicator = hoverTab = -1;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var line = new Pen(Dark ? Color.FromArgb(85, 99, 116) : Color.FromArgb(200, 207, 216));
        using var activeFill = new SolidBrush(ActiveTab);
        using var activeEdge = new Pen(ActiveTab);
        g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        for (int i = 0; i < chips.Count; ++i)
        {
            var tab = chips[i];
            int top = tab.Name.Top - 1, bottom = Height - 1;
            int x1 = tab.Name.Left - Px(6), x2 = (tab.Close ?? tab.Name).Right + Px(6);
            if (tab.Index != active)
            {
                if (i + 1 == chips.Count || chips[i + 1].Index != active)
                    g.DrawLine(line, x2, top + Px(6), x2, bottom - Px(6));
                continue;
            }
            int radius = Px(6);
            using var outline = new System.Drawing.Drawing2D.GraphicsPath();
            outline.AddLine(x1, bottom, x1, top + radius);
            outline.AddArc(x1, top, 2 * radius, 2 * radius, 180, 90);
            outline.AddArc(x2 - 2 * radius, top, 2 * radius, 2 * radius, 270, 90);
            outline.AddLine(x2, top + radius, x2, bottom);
            g.FillPath(activeFill, outline);
            g.DrawPath(line, outline);
            g.DrawLine(activeEdge, x1 + 1, bottom, x2 - 1, bottom);
        }
        if (indicator < 0) return;
        var chip = chips.FirstOrDefault(c => c.Index == indicator).Name;
        e.Graphics.FillRectangle(SystemBrushes.Highlight, chip?.Left ?? add.Left, 0, chip?.Width ?? add.Width, Px(3));
    }

    internal void Cycle(int delta)
    {
        if (entries.Count < 2) return;
        SelectTab?.Invoke((active + delta + entries.Count) % entries.Count);
    }

    private void ShowOverflow()
    {
        popup?.Dispose();
        popup = OverflowMenu();
        popup.Show(more, new Point(more.Width, more.Height), ToolStripDropDownDirection.BelowLeft);
    }

    internal ContextMenuStrip OverflowMenu()
    {
        var menu = new ContextMenuStrip { ShowItemToolTips = true, Font = Font };
        var byName = entries.ToLookup(t => t.Name, StringComparer.CurrentCultureIgnoreCase);
        for (int i = 0; i < entries.Count; i++)
        {
            int index = i;
            var tab = entries[i];
            string title = (tab.Pinned ? "固定 · " : "") + ShortLabel(tab.Name, false);
            if (byName[tab.Name].Count() > 1 && Path.IsPathFullyQualified(tab.Path))
            {
                string? Context(TabChip t) => t.Search ? t.Path :
                    Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(t.Path));
                if (Context(tab) is { } parent)
                {
                    string leaf = Path.GetFileName(parent);
                    bool unique = leaf.Length > 0 && byName[tab.Name].Count(other =>
                        string.Equals(Path.GetFileName(Context(other)), leaf, StringComparison.OrdinalIgnoreCase)) == 1;
                    title += "    —    " + ShortLabel(unique ? leaf : parent, true);
                }
            }
            var item = new ToolStripMenuItem(title.Replace("&", "&&"))
            {
                Checked = i == active, ToolTipText = tab.Hint,
                ShortcutKeyDisplayString = !options.ShortcutsEnabled ? "" : i < 8 ? $"Ctrl+{i + 1}" : i == entries.Count - 1 ? "Ctrl+9" : ""
            };
            item.Click += (_, _) => SelectTab?.Invoke(index);
            menu.Items.Add(item);
        }
        return menu;

        static string ShortLabel(string value, bool keepEnd)
        {
            var text = new System.Globalization.StringInfo(value);
            if (text.LengthInTextElements <= 24) return value;
            return keepEnd ? "…" + text.SubstringByTextElements(text.LengthInTextElements - 23) :
                text.SubstringByTextElements(0, 23) + "…";
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { hoverTimer.Dispose(); tips.Dispose(); popup?.Dispose(); ClearIcons(); logo.Image?.Dispose(); symbols.Dispose(); closeSymbol.Dispose(); }
        base.Dispose(disposing);
    }
}
