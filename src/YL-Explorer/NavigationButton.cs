namespace YLExplorer;

// Small glyphs and compact text should not shrink the clickable area of a command.
internal sealed class NavigationButton : Button
{
    internal static Color Ink => AppTheme.Dark ? AppTheme.Ink : Color.FromArgb(77, 87, 99);
    internal static Color Border => AppTheme.Dark ? AppTheme.Line : Color.FromArgb(205, 210, 217);
    internal static Color Hover => AppTheme.Hover;
    private static Color Pressed => AppTheme.Dark ? AppTheme.Selection : Color.FromArgb(204, 226, 248);
    private bool hot;
    private readonly float glyphPoints;
    private readonly FontStyle glyphStyle;
    private Font? glyph;
    private int glyphDpi;

    internal static Bitmap FolderImage(int size)
    {
        using var icon = SystemIcons.GetStockIcon(StockIconId.Folder, size);
        return icon.ToBitmap();
    }

    internal NavigationButton(string text, string hint, float glyphPoints = 0, FontStyle glyphStyle = FontStyle.Bold)
    {
        DoubleBuffered = true;
        UseMnemonic = false;
        Text = text;
        AccessibleName = hint;
        AccessibleRole = AccessibleRole.PushButton;
        this.glyphPoints = glyphPoints;
        this.glyphStyle = glyphStyle;
        ForeColor = Ink;
        BackColor = AppTheme.Paper;
        Cursor = Cursors.Default;
        Margin = Padding.Empty;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

    private Font DisplayFont()
    {
        if (glyphPoints == 0) return Parent?.Font ?? Font;
        // This button may have been hidden on the previous monitor. Resolve the icon
        // against the current bar's DPI, including the first time the button appears.
        int dpi = Parent?.DeviceDpi ?? DeviceDpi;
        if (glyph == null || glyphDpi != dpi)
        {
            glyph?.Dispose();
            glyph = new Font("Segoe MDL2 Assets", glyphPoints * dpi / 72f, glyphStyle, GraphicsUnit.Pixel);
            glyphDpi = dpi;
        }
        return glyph;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) glyph?.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        bool active = hot && Enabled;
        e.Graphics.Clear(active ? (Capture ? Pressed : Hover) : BackColor);
        if (Image != null)
        {
            int size = Math.Min(LogicalToDeviceUnits(16), Math.Min(Width, Height));
            e.Graphics.DrawImage(Image, (Width - size) / 2, (Height - size) / 2, size, size);
        }
        else
        {
            var color = Enabled ? (active ? AppTheme.Accent : ForeColor) : AppTheme.Dark ? Color.Gray : Color.FromArgb(185, 192, 201);
            TextRenderer.DrawText(e.Graphics, Text, DisplayFont(), ClientRectangle, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -1, -1));
    }
}
