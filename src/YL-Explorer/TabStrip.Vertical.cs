namespace YLExplorer;

internal sealed partial class TabStrip
{
    // The caption stays in place for native window dragging and the tools menu.
    // Both layouts share the tab list, buttons, menus and drag session.
    private sealed class RailPanel : Panel
    {
        internal RailPanel() { DoubleBuffered = ResizeRedraw = true; }
    }

    internal Panel Rail { get; } = new RailPanel { Dock = DockStyle.Fill, Visible = false, AccessibleName = "竖向标签栏" };
    private readonly Panel grip = new() { Cursor = Cursors.VSplit, TabStop = false };
    private readonly Panel railIndicator = new() { Visible = false, Enabled = false, TabStop = false };
    private int RailInset => Px(5);
    private readonly VScrollBar railScroll = new() { AccessibleName = "滚动标签列表", Visible = false, TabStop = false };
    private bool vertical, iconsOnly;
    private Control TabHost => vertical ? Rail : this;
    internal event Action<int>? ResizeRail;

    private void InitializeRail()
    {
        BindDrop(Rail);
        Rail.Controls.AddRange([grip, railScroll, railIndicator]);
        railScroll.HandleCreated += (_, _) => AppTheme.StyleExplorerControl(railScroll);
        railScroll.Scroll += (_, e) =>
        {
            firstVisible = e.NewValue;
            Arrange(reveal: false);
        };
        Rail.Paint += PaintRail;
        Rail.SizeChanged += (_, _) => { if (vertical) Arrange(); };
        Rail.MouseMove += UpdateRailHover;
        Rail.MouseLeave += UpdateRailHover;
        grip.Paint += (_, e) =>
        {
            using var line = new Pen(AppTheme.Line);
            e.Graphics.DrawLine(line, grip.Width - 1, 0, grip.Width - 1, grip.Height);
        };
        int? distance = null;
        grip.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || iconsOnly) return;
            distance = grip.Width - e.X;
            grip.Capture = true;
        };
        grip.MouseMove += (_, e) =>
        {
            if (!grip.Capture || iconsOnly || distance is not int fromEdge) return;
            int width = grip.Left + e.X + fromEdge;
            ResizeRail?.Invoke((int)Math.Round(width * 96d / DeviceDpi));
        };
        grip.MouseUp += (_, _) => grip.Capture = false;
        grip.MouseCaptureChanged += (_, _) => { if (!grip.Capture) distance = null; };
    }

    private void UpdateRailHover(object? sender, EventArgs e)
    {
        if (!vertical || iconsOnly || arranging || Rail.IsDisposed) return;
        var point = Rail.PointToClient(Cursor.Position);
        foreach (var chip in chips)
            if (chip.Close is { IsDisposed: false } close)
                close.Visible = chip.Name.Bounds.Contains(point) || close.Bounds.Contains(point);
    }

    internal void SetRail(bool onLeft, bool collapsed)
    {
        if (vertical == onLeft && (!onLeft || iconsOnly == collapsed)) return;
        vertical = onLeft;
        iconsOnly = vertical && collapsed;
        if (add.Parent != TabHost) TabHost.Controls.Add(add);
        if (!vertical) add.BackColor = BackColor;
        Arrange();
        Rail.Visible = vertical;
    }

    private int ArrangeRail(int row, int count)
    {
        Rail.BackColor = grip.BackColor = AppTheme.Paper;
        grip.SetBounds(Rail.Width - Px(6), 0, Px(6), Rail.Height);
        grip.Cursor = iconsOnly ? Cursors.Default : Cursors.VSplit;
        bool scroll = !iconsOnly && entries.Count > count;
        if (scroll)
        {
            railScroll.SetBounds(grip.Left - SystemInformation.VerticalScrollBarWidth, 0,
                SystemInformation.VerticalScrollBarWidth, RailInset + count * row);
            railScroll.Maximum = entries.Count - 1;
            railScroll.LargeChange = count;
            railScroll.Value = firstVisible;
        }
        railScroll.Visible = scroll;
        add.SetBounds(Px(6), RailInset + count * row, Rail.Width - Px(16), row);
        add.BackColor = AppTheme.Surface;
        Rail.Invalidate();
        return scroll ? railScroll.Left : grip.Left;
    }

    private void DrawCaption(Graphics graphics)
    {
        if ((uint)active >= entries.Count) return;
        int left = logo.Right + Px(6);
        var bounds = new Rectangle(left, logo.Top, Math.Max(0, more.Left - left - Px(12)), logo.Height);
        TextRenderer.DrawText(graphics, entries[active].Name, Font, bounds, AppTheme.Ink,
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void PaintRail(object? sender, PaintEventArgs e)
    {
        using var selection = new SolidBrush(AppTheme.NavigationSelection);
        using var accent = new SolidBrush(AppTheme.Accent);
        foreach (var chip in chips)
        {
            if (chip.Index != active) continue;
            var r = chip.Name.Bounds;
            e.Graphics.FillRectangle(selection, Px(4), r.Top, (chip.Close ?? chip.Name).Right, r.Height);
            e.Graphics.FillRectangle(accent, Px(4), r.Top + Px(4), Px(3), r.Height - Px(8));
        }
    }

    // Contiguous rows cover the rail, so draw the insertion line above the buttons.
    private void ShowRailIndicator(int index)
    {
        int y = chips.FirstOrDefault(c => c.Index == index).Name?.Top ?? add.Top;
        int right = railScroll.Visible ? railScroll.Left : grip.Left;
        railIndicator.SetBounds(Px(4), y - Px(1), right - Px(4), Px(2));
        railIndicator.BackColor = AppTheme.Accent;
        railIndicator.BringToFront();
        railIndicator.Visible = true;
    }

    internal bool HandleWheel(int delta, Point cursor)
    {
        if (!TabHost.RectangleToScreen(TabHost.ClientRectangle).Contains(cursor)) return false;
        int direction = delta > 0 ? -1 : 1;
        if (options.WheelSwitch) Cycle(direction);
        else if (vertical && entries.Count > chips.Count)
        {
            firstVisible += direction;
            Arrange(reveal: false);
        }
        else return false;
        return true;
    }
}
