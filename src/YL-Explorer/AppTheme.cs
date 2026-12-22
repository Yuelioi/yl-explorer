using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace YLExplorer;

internal static partial class AppTheme
{
    // Values passed to SetPreferredAppMode. High contrast must relinquish any
    // forced process theme even when the previous palette was already light.
    internal enum Mode { System = 0, Dark = 2, Light = 3 }
    internal static Mode Current { get; private set; }
    internal static bool Dark => Current == Mode.Dark;
    internal static void StyleExplorerControl(Control control)
    {
        if (control.IsHandleCreated)
            SetWindowTheme(control.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(nint window, string appName, string? subId);

    // The theme picker also draws these solid colors when the app is light.
    internal static class DarkPalette
    {
        internal static readonly Color TabBar = Color.FromArgb(0x0A, 0x0A, 0x0A);
        internal static readonly Color Canvas = Color.FromArgb(0x1C, 0x1C, 0x1C);
        internal static readonly Color Paper = Color.FromArgb(0x20, 0x20, 0x20);
        internal static readonly Color Hover = Color.FromArgb(0x2C, 0x2C, 0x2C);
        internal static readonly Color Selection = Color.FromArgb(0x33, 0x33, 0x33);
        internal static readonly Color Accent = Color.FromArgb(122, 192, 255);
    }

    internal static Color Paper => Dark ? DarkPalette.Paper : Color.White;
    internal static Color Surface => Dark ? DarkPalette.Canvas : Color.FromArgb(247, 248, 250);
    internal static Color Ink => Dark ? Color.WhiteSmoke : Color.FromArgb(31, 39, 50);
    internal static Color Muted => Dark ? Color.FromArgb(200, 200, 200) : Color.FromArgb(83, 99, 120);
    internal static Color Line => Dark ? Color.FromArgb(77, 77, 77) : Color.FromArgb(218, 223, 230);
    internal static Color Accent => Dark ? DarkPalette.Accent : Color.FromArgb(0, 101, 181);
    internal static Color Selection => Dark ? DarkPalette.Selection : Color.FromArgb(230, 241, 255);
    internal static Color NavigationSelection => Dark ? DarkPalette.Selection : Color.FromArgb(217, 217, 217);
    internal static Color Hover => Dark ? DarkPalette.Hover : Color.FromArgb(234, 242, 252);

    internal static int NavigationRowHeight(Control control)
    {
        // The native tree uses even pixel heights. Keep all three lists on the same grid.
        int height = Math.Max(control.LogicalToDeviceUnits(24), control.Font.Height + control.LogicalToDeviceUnits(4));
        return (height + 1) & ~1;
    }

    internal static Mode Resolve(BarTheme theme)
    {
        if (SystemInformation.HighContrast) return Mode.System;
        bool dark = theme == BarTheme.Dark || (theme == BarTheme.System &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", null) is 0);
        return dark ? Mode.Dark : Mode.Light;
    }

    // The Shell reads the process preference when it constructs a DirectUI view.
    // Ordinal 135 had a different signature before Windows 10 1903.
    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#133")]
    private static extern bool AllowDarkModeForWindow(nint hwnd, bool allow);
    [DllImport("uxtheme.dll", EntryPoint = "#136")]
    private static extern void FlushMenuThemes();
    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint parent, Visit visit, nint context);
    private delegate bool Visit(nint hwnd, nint context);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, uint message, nint wParam, string lParam);

    internal static void Configure(BarTheme theme)
    {
        Current = Resolve(theme);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
        {
            SetPreferredAppMode((int)Current);
            FlushMenuThemes();
        }
        ToolStripManager.Renderer = Dark ? new DarkMenu() :
            new ToolStripProfessionalRenderer();
    }

    internal static void RefreshShell(Control host)
    {
        if (!host.IsHandleCreated) return;
        // Views created in ForceLight mode have no per-window dark opt-in.
        // Set it before notifying DirectUI so existing lists update in place.
        if (Dark && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            EnumChildWindows(host.Handle, (window, _) =>
            {
                AllowDarkModeForWindow(window, true);
                return true;
            }, 0);
        EnumChildWindows(host.Handle, (window, _) =>
        {
            SendMessage(window, 0x001A, 0, "ImmersiveColorSet");
            SendMessage(window, 0x031A, 0, 0); // WM_THEMECHANGED
            return true;
        }, 0);
    }

    private sealed class DarkMenu() : ToolStripProfessionalRenderer(new MenuColors())
    {
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Ink : Color.Gray;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Muted;
            base.OnRenderArrow(e);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    internal static void StyleCaption(Form form)
    {
        if (!Dark || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362)) return;
        int enabled = 1;
        int immersiveDark = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) ? 20 : 19;
        DwmSetWindowAttribute(form.Handle, immersiveDark, ref enabled, sizeof(int));
    }

    internal sealed class DialogButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled || !Dark)
            {
                base.OnPaint(e);
                return;
            }
            // A disabled flat button ignores ForeColor and uses a system text colour.
            e.Graphics.Clear(Surface);
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Line, ButtonBorderStyle.Solid);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.FromArgb(165, 165, 165),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    internal static void StyleDetails(ListView view, bool card = false)
    {
        if (!Dark && !card) return;
        if (Dark) view.HandleCreated += (_, _) => StyleExplorerControl(view);
        view.OwnerDraw = true;
        // The native header paints the space beyond its last column white, even with owner draw.
        int FreeWidth()
        {
            int width = view.ClientSize.Width;
            for (int i = 0; i < view.Columns.Count - 1; i++) width -= view.Columns[i].Width;
            return width;
        }
        view.ColumnWidthChanging += (_, e) =>
        {
            if (e.ColumnIndex != view.Columns.Count - 1 || e.NewWidth >= FreeWidth()) return;
            e.NewWidth = FreeWidth();
            e.Cancel = true;
        };
        view.ColumnWidthChanged += (_, _) =>
        {
            var last = view.Columns[view.Columns.Count - 1];
            int width = FreeWidth();
            if (last.Width < width) last.Width = width;
        };
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.PreserveGraphicsClipping;
        void DrawCell(Graphics g, Rectangle bounds, string? label, Color fill, int imageIndex = -1, bool muted = false)
        {
            using var background = new SolidBrush(fill);
            g.FillRectangle(background, bounds);
            int inset = view.LogicalToDeviceUnits(6);
            bounds.Inflate(-inset, 0);
            if (imageIndex >= 0 && view.SmallImageList is { } images && bounds.Width >= images.ImageSize.Width)
            {
                images.Draw(g, bounds.Left, bounds.Top + (bounds.Height - images.ImageSize.Height) / 2, imageIndex);
                int offset = images.ImageSize.Width + inset;
                bounds.X += offset;
                bounds.Width -= offset;
            }
            if (bounds.Width > 0) TextRenderer.DrawText(g, label, view.Font, bounds, muted ? Muted : Ink, flags);
        }
        view.DrawColumnHeader += (_, e) =>
        {
            DrawCell(e.Graphics, e.Bounds, e.Header?.Text, card ? Paper : Surface, muted: card);
            if (card)
            {
                using var edge = new Pen(Edge);
                e.Graphics.DrawLine(edge, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                return;
            }
            if (e.ColumnIndex == 0) return;
            using var line = new Pen(Line);
            e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Top, e.Bounds.Left, e.Bounds.Bottom - 1);
        };
        view.DrawSubItem += (_, e) =>
        {
            if (e.Item is not { } item) return;
            var fill = item.Selected ? (view.Focused || card ? Selection : Hover) : item.BackColor;
            DrawCell(e.Graphics, e.Bounds, e.SubItem?.Text, fill, e.ColumnIndex == 0 ? item.ImageIndex : -1,
                card && e.ColumnIndex != 0 && !item.Selected);
        };
    }

    internal static void StyleDialog(Form form)
    {
        if (!Dark) return;
        StyleCaption(form);
        form.BackColor = Paper;
        form.ForeColor = Ink;
        void Apply(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is TextBoxBase or ListView or TreeView or ComboBox)
                {
                    c.BackColor = Surface;
                    c.ForeColor = Ink;
                    if (c is ComboBox box) box.FlatStyle = FlatStyle.Flat;
                }
                if (c is Button b)
                {
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.BorderColor = Line;
                    b.FlatAppearance.MouseOverBackColor = Hover;
                    b.BackColor = Surface;
                    b.ForeColor = Ink;
                }
                if (c.BackColor == SystemColors.Control) c.BackColor = Paper;
                if (c.HasChildren) Apply(c);
            }
        }
        Apply(form);
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Surface;
        public override Color MenuBorder => Line;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Selection;
        public override Color MenuItemPressedGradientMiddle => Selection;
        public override Color MenuItemPressedGradientEnd => Selection;
        public override Color MenuItemBorder => Hover;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Surface;
        public override Color CheckBackground => Selection;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Selection;
    }
}
