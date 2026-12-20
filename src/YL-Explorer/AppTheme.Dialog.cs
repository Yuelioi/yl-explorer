using System.Drawing.Drawing2D;

namespace YLExplorer;

internal static partial class AppTheme
{
    internal static Color Canvas => Dark ? Color.FromArgb(24, 26, 30) : Color.FromArgb(245, 247, 250);
    internal static Color Edge => Dark ? Color.FromArgb(54, 57, 63) : Color.FromArgb(228, 232, 238);
    internal static Color Primary => Dark ? Accent : Color.FromArgb(15, 100, 205);
    internal static Color OnPrimary => Dark ? Color.FromArgb(17, 35, 52) : Color.White;

    // Each row paints only its own slice, so a long group can scroll without a group-sized bitmap.
    internal sealed class DialogCard : Panel
    {
        private readonly bool first;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal bool Last { get; set; } = true;

        internal DialogCard(bool first = true)
        {
            this.first = first;
            BackColor = AppTheme.Paper;
            ResizeRedraw = DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int r = LogicalToDeviceUnits(16);
            var bounds = Rectangle.FromLTRB(0, first ? 0 : -r, Width - 1, Last ? Height - 1 : Height + r);
            using var paper = new SolidBrush(BackColor);
            using var edge = new Pen(Edge);
            g.Clear(Canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillRoundedRectangle(paper, bounds, new Size(r, r));
            g.DrawRoundedRectangle(edge, bounds, new Size(r, r));
            int inset = LogicalToDeviceUnits(18);
            if (!first) g.DrawLine(edge, inset, 0, Width - inset, 0);
            base.OnPaint(e);
        }
    }

    internal sealed class CommandButton : Button
    {
        private readonly bool primary;
        private bool hot;

        internal CommandButton(bool primary = false)
        {
            this.primary = primary;
            ForeColor = primary ? OnPrimary : Ink;
            UseMnemonic = false;
            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            int r = LogicalToDeviceUnits(10);
            var g = e.Graphics;
            g.Clear(Parent!.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            var color = !Enabled ? AppTheme.Surface : primary ? Primary :
                hot && Capture ? AppTheme.Selection : hot ? AppTheme.Hover : AppTheme.Paper;
            if (primary && Enabled && hot) color = ControlPaint.Dark(color, Capture ? .15f : 0f);
            using var background = new SolidBrush(color);
            using var border = new Pen(primary && Enabled ? color : AppTheme.Line);
            g.FillRoundedRectangle(background, rect, new Size(r, r));
            g.DrawRoundedRectangle(border, rect, new Size(r, r));
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? ForeColor : Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(rect, -3, -3), ForeColor, color);
        }
    }
}
