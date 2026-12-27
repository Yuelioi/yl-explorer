using System.Runtime.InteropServices;

namespace YLExplorer;

// The native file view can take focus while WinForms still considers the last
// title bar button the form default. Keep only real keyboard focus cues.
internal class TitleBarButton : Button
{
    public override void NotifyDefault(bool value) { }
}

internal sealed partial class ExplorerWindow
{
    private readonly TitleBarButton minimize = new(), maximize = new(), closeWindow = new();
    private readonly Font captionFont = new("Segoe MDL2 Assets", 8f);
    private bool restoringFrame;
    private bool firstFramePainted;
    private FormWindowState lastVisibleState;
    private TabLayout tabLayout = new();
    private static readonly Color CaptionHover = Color.FromArgb(200, 207, 215);
    private const int HitClient = 1, HitCaption = 2, HitMaxButton = 9;

    // The tab strip, ribbon and address controls have separate HWNDs. Present
    // their initial paints together so the unpainted white rectangles never show.
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            const int WS_EX_COMPOSITED = 0x02000000;
            if (!firstFramePainted) parameters.ExStyle |= WS_EX_COMPOSITED;
            return parameters;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        // Flush pending paint messages only. Don't keep compositing the
        // entire window when the native file list scrolls.
        Update();
        firstFramePainted = true;
        UpdateStyles();
        base.OnShown(e);
    }

    private void InitializeFrame()
    {
        void Add(Button button, string text, string name, Action invoke)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = CaptionHover;
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(179, 189, 201);
            button.TabStop = false;
            button.Font = captionFont;
            button.Text = text;
            button.AccessibleName = name;
            button.Click += (_, _) => invoke();
            tips.SetToolTip(button, name);
            Controls.Add(button);
        }

        Add(minimize, "\uE921", "最小化", MinimizeWindow);
        Add(maximize, "\uE922", "最大化", () => WindowState = WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal : FormWindowState.Maximized);
        Add(closeWindow, "\uE8BB", "关闭窗口", CloseFromCaption);
        closeWindow.FlatAppearance.MouseOverBackColor = Color.FromArgb(232, 17, 35);
        closeWindow.FlatAppearance.MouseDownBackColor = Color.FromArgb(190, 14, 28);
        closeWindow.MouseEnter += (_, _) => closeWindow.ForeColor = Color.White;
        closeWindow.MouseLeave += (_, _) => closeWindow.ForeColor = minimize.ForeColor;
        ArrangeFrame();
    }

    private void SetTabLayout(TabLayout value)
    {
        value = value with { Width = Math.Clamp(value.Width, 124, 340) };
        if (tabLayout == value) return;
        tabLayout = value;
        ArrangeFrame();
        guide?.PositionAtTarget();
        if (started) QueueSave();
    }

    private void ArrangeFrame()
    {
        // Windows can send a final size change while the caption controls are being torn down.
        if (closing || Disposing || IsDisposed || maximize?.Parent == null || WindowState == FormWindowState.Minimized) return;
        lastVisibleState = WindowState;
        bool full = WindowState == FormWindowState.Maximized;
        int height = ScalePx(full ? 28 : 31), button = ScalePx(46);
        int rail = tabLayout.OnLeft ? Math.Min(ScalePx(tabLayout.IconsOnly ? 48 : tabLayout.Width),
            Math.Max(ScalePx(48), ClientSize.Width - ScalePx(502))) : 0;
        Padding = new Padding(0, height, 0, 0);
        railColumn.Width = rail;
        strip.SetRail(tabLayout.OnLeft, tabLayout.IconsOnly);
        PlaceBars();
        strip.Bounds = new Rectangle(0, 0, Math.Max(1, ClientSize.Width - 3 * button), height);
        minimize.Bounds = new Rectangle(strip.Right, 0, button, height);
        maximize.Bounds = new Rectangle(minimize.Right, 0, button, height);
        closeWindow.Bounds = new Rectangle(maximize.Right, 0, button, height);
        string action = full ? "向下还原" : "最大化";
        if (maximize.AccessibleName != action)
        {
            maximize.Text = full ? "\uE923" : "\uE922";
            maximize.AccessibleName = action;
            tips.SetToolTip(maximize, action);
        }
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        ArrangeFrame();
    }

    // When restoring, Windows has set the correct bounds. WinForms then converts the
    // restored client size to a window size again, including the caption we removed.
    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        if (restoringFrame && WindowState == FormWindowState.Normal && width == Width &&
            height == SizeFromClientSize(ClientSize).Height) height = Height;
        base.SetBoundsCore(x, y, width, height, specified);
    }

    private int FrameHit(Point pt)
    {
        const int top = 12, topLeft = 13, topRight = 14;
        if (WindowState != FormWindowState.Maximized && pt.Y < ScalePx(4))
            return pt.X < ScalePx(8) ? topLeft : pt.X >= ClientSize.Width - ScalePx(8) ? topRight : top;
        if (maximize.Bounds.Contains(pt)) return HitMaxButton;
        return strip.Bounds.Contains(pt) && strip.IsWindowSpace(pt) ? HitCaption : HitClient;
    }

    protected override void WndProc(ref Message m)
    {
        // Taskbar and system menu use SC_MINIMIZE instead of our caption button.
        if (m.Msg == 0x0112 && ((long)m.WParam & 0xfff0) == 0xf020 && CanHideToTray && Options.MinimizeToTray)
        {
            Hide();
            return;
        }
        // ShowWindow(SW_MINIMIZE) can bypass SC_MINIMIZE. Wait for the state
        // change to finish before hiding and resetting the hidden window.
        if (m.Msg == 0x0005 && m.WParam == 1 && CanHideToTray && Options.MinimizeToTray)
        {
            BeginInvoke(() =>
            {
                if (!CanHideToTray || !Options.MinimizeToTray || WindowState != FormWindowState.Minimized) return;
                Hide();
                WindowState = lastVisibleState;
            });
        }
        if (m.Msg == 0x001A && started && !closing && IsHandleCreated) // WM_SETTINGCHANGE
        {
            BeginInvoke(() =>
            {
                if (!closing && AppTheme.Resolve(Options.Theme) != AppTheme.Current)
                    foreach (var w in session?.Windows ?? [this]) w.SetPreferences(Options);
            });
        }
        const int ncCalcSize = 0x83, ncHitTest = 0x84, positionChanged = 0x47;
        if (m.Msg == ncCalcSize && m.WParam != 0)
        {
            // Retain the system's left, right and bottom resize margins. When maximized
            // the top must also exclude the invisible part of the frame beyond the screen.
            var rect = Marshal.PtrToStructure<FrameRect>(m.LParam);
            base.WndProc(ref m);
            var client = Marshal.PtrToStructure<FrameRect>(m.LParam);
            client.Top = rect.Top + (IsZoomed(m.HWnd) ? client.Left - rect.Left : 0);
            Marshal.StructureToPtr(client, m.LParam, false);
            m.Result = 0;
            return;
        }
        if (m.Msg == ncHitTest && IsHandleCreated)
        {
            var pt = PointToClient(new Point(unchecked((int)m.LParam)));
            if (pt.Y >= 0 && pt.Y < Padding.Top && pt.X >= 0 && pt.X < ClientSize.Width)
            {
                m.Result = FrameHit(pt);
                return;
            }
        }
        if (m.Msg == positionChanged && !restoringFrame)
        {
            restoringFrame = true;
            try { base.WndProc(ref m); }
            finally { restoringFrame = false; }
            return;
        }
        base.WndProc(ref m);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameRect { internal int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint hwnd);
}
