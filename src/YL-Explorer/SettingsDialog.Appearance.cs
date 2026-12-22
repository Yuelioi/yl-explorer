using System.Drawing.Drawing2D;

namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private enum Preview { None, Theme, Bookmarks, Tabs }

    private void Themes() => PreviewOptions("应用主题", ["浅色", "深色", "跟随系统"], (int)options.Theme,
        i => options = options with { Theme = (BarTheme)i }, Preview.Theme);

    private void PreviewOptions(string label, string[] choices, int selected, Action<int> changed, Preview preview)
    {
        var strip = new TableLayoutPanel { Bounds = new(Gap - 5, y, Body - 2 * Gap + 10, 112),
            Anchor = Across, AccessibleName = label };
        stack.Controls.Add(strip);
        y += strip.Height;
        AddOptions(strip, choices, selected, changed, preview);
    }

    private RadioButton[] OptionsRow(string label, string[] choices, int selected, Action<int> changed)
    {
        var row = Row();
        int width = choices.Length switch { 5 => 400, 4 => 360, _ => 266 };
        Caption(row, label, 18, 1, row.Width - width - 52, row.Height - 2).Anchor = Across;
        var strip = new TableLayoutPanel { Bounds = new(row.Width - width - 16, 10, width, 34),
            Anchor = AnchorStyles.Top | AnchorStyles.Right, AccessibleName = label };
        row.Controls.Add(strip);
        return AddOptions(strip, choices, selected, changed, Preview.None);
    }

    private static RadioButton[] AddOptions(TableLayoutPanel strip, string[] choices, int selected, Action<int> changed, Preview preview)
    {
        var buttons = new RadioButton[choices.Length];
        strip.ColumnCount = choices.Length;
        strip.RowCount = 1;
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / choices.Length));
            int gap = preview == Preview.None ? 2 : 5;
            var choice = new OptionButton(preview, i) { Dock = DockStyle.Fill,
                Text = choices[i], Checked = i == selected, Margin = new Padding(gap, 1, gap, 1) };
            choice.CheckedChanged += (_, _) => { if (choice.Checked) changed(index); };
            strip.Controls.Add(choice);
            buttons[i] = choice;
        }
        return buttons;
    }

    private sealed class OptionButton : RadioButton
    {
        private readonly Preview preview;
        private readonly int index;
        private bool hot;

        internal OptionButton(Preview preview, int index)
        {
            this.preview = preview;
            this.index = index;
            AutoSize = false;
            DoubleBuffered = ResizeRedraw = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            int P(int n) => LogicalToDeviceUnits(n);
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool sampleVisible = preview != Preview.None;
            int r = P(sampleVisible ? 16 : 10);
            int inset = sampleVisible ? P(1) : 0;
            var box = Rectangle.Inflate(new Rectangle(0, 0, Width - 1, Height - 1), -inset, -inset);
            using var fill = new SolidBrush(Checked ? AppTheme.Selection : hot ? AppTheme.Hover : AppTheme.Paper);
            using var border = new Pen(Checked ? Primary : hot ? Muted : AppTheme.Line, Checked && sampleVisible ? P(2) : 1);
            g.FillRoundedRectangle(fill, box, new Size(r, r));
            g.DrawRoundedRectangle(border, box, new Size(r, r));
            var label = ClientRectangle;
            if (sampleVisible)
            {
                var sample = new Rectangle(P(9), P(9), Width - P(18), Height - P(44));
                if (preview == Preview.Theme) DrawSample(g, sample, (BarTheme)index);
                else DrawLayout(g, sample);
                label = Rectangle.FromLTRB(0, sample.Bottom, Width, Height);
            }
            TextRenderer.DrawText(g, Text, Font, label, Checked ? Primary : Ink, TextFormatFlags.VerticalCenter |
                TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(box, -3, -3));
        }

        private void DrawLayout(Graphics g, Rectangle bounds)
        {
            int P(int n) => LogicalToDeviceUnits(n);
            using var frame = new SolidBrush(AppTheme.Line);
            using var paper = new SolidBrush(AppTheme.Paper);
            using var bar = new SolidBrush(Accent);
            var corner = new Size(P(8), P(8));
            g.FillRoundedRectangle(frame, bounds, corner);
            int x = bounds.Left + P(5), top = bounds.Top + P(10), width = bounds.Width - P(10);
            int side = width / 3;
            g.FillRoundedRectangle(paper, new Rectangle(x, top, width, bounds.Bottom - top - P(4)), corner);
            bool tabs = preview == Preview.Tabs;
            if (tabs && index == 0)
            {
                int slot = width / 5;
                for (int i = 0; i < 4; i++)
                    g.FillRoundedRectangle(bar, new Rectangle(x + P(3) + i * slot, bounds.Top + P(2),
                        slot - P(4), P(8)), new Size(P(3), P(3)));
            }
            else if (tabs)
            {
                int rail = width / 4;
                for (int i = 0; i < 4; i++)
                    g.FillRoundedRectangle(bar, new Rectangle(x + P(4), top + P(5 + i * 12),
                        rail - P(8), P(8)), new Size(P(3), P(3)));
                x += rail;
                width -= rail;
                side = width / 3;
                g.FillRectangle(frame, x, top, P(1), bounds.Bottom - top - P(4));
            }
            else if (index == 0)
            {
                for (int i = 0; i < 4; i++)
                    g.FillRectangle(bar, x + P(5) + i * width / 4, top + P(4), width / 4 - P(10), P(5));
                top += P(12);
            }
            g.FillRectangle(frame, x + side, top, P(1), bounds.Bottom - top - P(4));
            for (int i = 0; i < (!tabs && index == 0 ? 3 : 4); i++)
            {
                int line = top + P(6 + i * 12);
                g.FillRectangle(!tabs && index == 1 && i < 2 ? bar : frame, x + P(5), line, side - P(11), P(5));
                g.FillRectangle(frame, x + side + P(7), line, (width - side) * (i % 2 == 0 ? 6 : 4) / 10, P(5));
            }
        }

        private void DrawSample(Graphics g, Rectangle bounds, BarTheme theme)
        {
            int P(int n) => LogicalToDeviceUnits(n);
            using var clip = new GraphicsPath();
            clip.AddRoundedRectangle(bounds, new Size(P(10), P(10)));
            var state = g.Save();
            g.SetClip(clip, CombineMode.Intersect);
            if (theme != BarTheme.Dark) DrawWindow(false);
            if (theme == BarTheme.System)
                g.SetClip(new Rectangle(Width / 2, 0, Width, Height), CombineMode.Intersect);
            if (theme != BarTheme.Light) DrawWindow(true);
            g.Restore(state);

            void DrawWindow(bool dark)
            {
                using var sky = new LinearGradientBrush(bounds, dark ? Color.FromArgb(33, 49, 99) : Color.FromArgb(147, 208, 255),
                    dark ? Color.FromArgb(100, 80, 176) : Color.FromArgb(194, 194, 255), 32f);
                using var sheet = new SolidBrush(dark ? AppTheme.DarkPalette.Paper : Color.White);
                using var bar = new SolidBrush(dark ? AppTheme.DarkPalette.TabBar : Color.FromArgb(227, 235, 248));
                using var lineBrush = new SolidBrush(dark ? AppTheme.DarkPalette.Selection : bar.Color);
                using var accent = new SolidBrush(dark ? AppTheme.DarkPalette.Accent : Color.FromArgb(59, 130, 225));
                g.FillRectangle(sky, bounds);
                int x = bounds.Left + bounds.Width / 7, top = bounds.Top + P(13), w = Width - 2 * x;
                g.FillRoundedRectangle(sheet, new Rectangle(x, top, w, bounds.Height), new Size(P(9), P(9)));
                g.FillRectangle(bar, x, top + P(13), w / 3, bounds.Height);
                g.FillEllipse(accent, x + P(6), top + P(5), P(4), P(4));
                g.FillRectangle(lineBrush, x + P(14), top + P(5), w / 4, P(4));
                for (int i = 0; i < 3; i++)
                {
                    int line = top + P(19 + i * 11);
                    g.FillRectangle(i == 0 ? accent : sheet, x + P(6), line, w / 3 - P(12), P(5));
                    g.FillRectangle(lineBrush, x + w / 3 + P(7), line, w / 2 - P(8 * i), P(5));
                }
            }
        }
    }
}
