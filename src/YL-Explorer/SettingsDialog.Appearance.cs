using System.Drawing.Drawing2D;

namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private void Themes()
    {
        var strip = new TableLayoutPanel { Bounds = new(Gap - 5, y, Body - 2 * Gap + 10, 112),
            Anchor = Across, AccessibleName = "应用主题" };
        stack.Controls.Add(strip);
        y += strip.Height;
        AddOptions(strip, ["浅色", "深色", "跟随系统"], (int)options.Theme,
            i => options = options with { Theme = (BarTheme)i }, previews: true);
    }

    private RadioButton[] OptionsRow(string label, string[] choices, int selected, Action<int> changed)
    {
        var row = Row();
        int width = choices.Length switch { 5 => 400, 4 => 360, _ => 266 };
        Caption(row, label, 18, 1, row.Width - width - 52, row.Height - 2).Anchor = Across;
        var strip = new TableLayoutPanel { Bounds = new(row.Width - width - 16, 10, width, 34),
            Anchor = AnchorStyles.Top | AnchorStyles.Right, AccessibleName = label };
        row.Controls.Add(strip);
        return AddOptions(strip, choices, selected, changed, previews: false);
    }

    private static RadioButton[] AddOptions(TableLayoutPanel strip, string[] choices, int selected, Action<int> changed, bool previews)
    {
        var buttons = new RadioButton[choices.Length];
        strip.ColumnCount = choices.Length;
        strip.RowCount = 1;
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / choices.Length));
            var choice = new OptionButton(previews ? (BarTheme)i : null) { Dock = DockStyle.Fill,
                Text = choices[i], Checked = i == selected, Margin = new Padding(previews ? 5 : 2, 1, previews ? 5 : 2, 1) };
            choice.CheckedChanged += (_, _) => { if (choice.Checked) changed(index); };
            strip.Controls.Add(choice);
            buttons[i] = choice;
        }
        return buttons;
    }

    private sealed class OptionButton : RadioButton
    {
        private readonly BarTheme? preview;
        private bool hot;

        internal OptionButton(BarTheme? preview)
        {
            this.preview = preview;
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
            int r = P(preview.HasValue ? 16 : 10);
            int inset = preview.HasValue ? P(1) : 0;
            var box = Rectangle.Inflate(new Rectangle(0, 0, Width - 1, Height - 1), -inset, -inset);
            using var fill = new SolidBrush(Checked ? AppTheme.Selection : hot ? AppTheme.Hover : AppTheme.Paper);
            using var border = new Pen(Checked ? Primary : hot ? Muted : AppTheme.Line, Checked && preview.HasValue ? P(2) : 1);
            g.FillRoundedRectangle(fill, box, new Size(r, r));
            g.DrawRoundedRectangle(border, box, new Size(r, r));
            var label = ClientRectangle;
            if (preview is BarTheme theme)
            {
                var sample = new Rectangle(P(9), P(9), Width - P(18), Height - P(44));
                DrawSample(g, sample, theme);
                label = Rectangle.FromLTRB(0, sample.Bottom, Width, Height);
            }
            TextRenderer.DrawText(g, Text, Font, label, Checked ? Primary : Ink, TextFormatFlags.VerticalCenter |
                TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(box, -3, -3));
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
                using var sheet = new SolidBrush(dark ? Color.FromArgb(31, 34, 43) : Color.White);
                using var bar = new SolidBrush(dark ? Color.FromArgb(59, 64, 79) : Color.FromArgb(227, 235, 248));
                using var accent = new SolidBrush(dark ? Color.FromArgb(138, 195, 255) : Color.FromArgb(59, 130, 225));
                g.FillRectangle(sky, bounds);
                int x = bounds.Left + bounds.Width / 7, top = bounds.Top + P(13), w = Width - 2 * x;
                g.FillRoundedRectangle(sheet, new Rectangle(x, top, w, bounds.Height), new Size(P(9), P(9)));
                g.FillRectangle(bar, x, top + P(13), w / 3, bounds.Height);
                g.FillEllipse(accent, x + P(6), top + P(5), P(4), P(4));
                g.FillRectangle(bar, x + P(14), top + P(5), w / 4, P(4));
                for (int i = 0; i < 3; i++)
                {
                    int line = top + P(19 + i * 11);
                    g.FillRectangle(i == 0 ? accent : sheet, x + P(6), line, w / 3 - P(12), P(5));
                    g.FillRectangle(bar, x + w / 3 + P(7), line, w / 2 - P(8 * i), P(5));
                }
            }
        }
    }
}
