using System.Drawing.Drawing2D;

namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private GuideBubble? guide;

    internal void StartGuide()
    {
        if (closing || IsDisposed) return;
        if (guide == null)
        {
            guide = new GuideBubble(this);
            Controls.Add(guide);
        }
        guide.BringToFront();
        guide.ShowStep(0);
    }

    private void EndGuide()
    {
        var current = guide;
        guide = null;
        current?.Dispose();
        Active?.FocusFiles();
    }

    // A child of the frame stays above the native Shell view without a separate top-level window.
    private sealed class GuideBubble : Panel
    {
        private readonly ExplorerWindow window;
        private readonly Label title, body, counter;
        private readonly Button skip, previous, next;
        private readonly Font heading = new("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
        private readonly Font symbol = FluentIcons.Create(15);
        private static readonly Color Accent = Color.FromArgb(16, 93, 197);
        private static Color Ink => AppTheme.Ink;
        private int tip;
        internal int Step { get; private set; }

        internal GuideBubble(ExplorerWindow window)
        {
            this.window = window;
            AccessibleRole = AccessibleRole.Grouping;
            DoubleBuffered = true;
            BackColor = AppTheme.Paper;
            ForeColor = Ink;
            title = new Label { Font = heading, TextAlign = ContentAlignment.MiddleLeft };
            body = new Label { ForeColor = AppTheme.Muted, UseMnemonic = false };
            counter = new Label { ForeColor = AppTheme.Accent, TextAlign = ContentAlignment.MiddleRight };
            Controls.AddRange([title, body, counter]);
            next = ActionButton("下一步", Advance);
            next.BackColor = Accent;
            next.ForeColor = Color.White;
            previous = ActionButton("上一步", () => ShowStep(Step - 1));
            skip = ActionButton("跳过", window.EndGuide);
            skip.ForeColor = AppTheme.Muted;
            window.ClientSizeChanged += Reposition;
            window.strip.NewTabButton.LocationChanged += Reposition;
            window.primaryBar.Star.LocationChanged += Reposition;
            window.bookmarks.LocationChanged += Reposition;
        }

        private Button ActionButton(string text, Action run)
        {
            var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                BackColor = AppTheme.Paper, ForeColor = Ink, UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) => run();
            Controls.Add(button);
            return button;
        }

        internal void Advance()
        {
            if (Step == 2) window.EndGuide();
            else ShowStep(Step + 1);
        }

        internal void ShowStep(int step)
        {
            Step = step;
            previous.Visible = step > 0;
            next.Text = step == 2 ? "完成" : "下一步";
            counter.Text = $"{step + 1} / 3";
            PositionAtTarget();
            next.Focus();
        }

        private void Reposition(object? sender, EventArgs e) => PositionAtTarget();

        internal void PositionAtTarget()
        {
            if (Parent == null || window.closing || window.Disposing || IsDisposed ||
                window.WindowState == FormWindowState.Minimized) return;

            var strip = window.strip;
            (Control target, string name, string help) = Step switch
            {
                0 when window.tabLayout.OnLeft => (strip.ToolsButton, "在左侧切换文件夹",
                    "点击左侧的 ＋ 新建标签，拖动标签调整顺序。点击左上角应用图标，取消勾选「竖向标签栏」可切回顶部。"),
                0 => (strip.NewTabButton, "用标签页切换文件夹",
                    "点 ＋ 新建标签页，拖动标签页调整顺序。误关时，右键点击任一标签页，选择「恢复关闭的标签」。"),
                1 when window.sidebar is { Visible: true, Top: >= 0 } side => (side, "把常用文件夹放在一起",
                    "把标签页或文件夹拖到左侧的「书签」。右键点击「书签」新建分组，再把标签拖到分组上。"),
                1 when window.sidebar is { Visible: true } => (window.star, "收藏常用文件夹",
                    "点击星标收藏当前文件夹。把左侧导航滚到顶部，就能看到「书签」。"),
                1 when window.SideBookmarks => (window.star, "收藏常用文件夹",
                    "点击星标收藏当前文件夹。拉宽窗口或退出双栏，就能在左侧查看书签。"),
                1 when window.bookmarks.Visible => (window.bookmarks, "把常用文件夹放在一起",
                    "把标签页拖到书签栏就能收藏。右键点击书签栏空白处新建分组，再把标签页拖到分组上，等它高亮后松手。"),
                1 => (window.star, "收藏常用文件夹",
                    "点击星标收藏当前文件夹。点击左上角应用图标，勾选「书签栏」，就能新建分组并拖入标签页。"),
                _ => (strip.ToolsButton, "按自己的习惯设置",
                    "点击左上角图标进入「设置」。在「快捷键」里可以修改或停用组合键，在「系统集成」里可以设置 Win+E 的打开方式。")
            };
            title.Text = name;
            body.Text = help;
            AccessibleName = $"新手引导，第 {Step + 1} 步，{name}";
            AccessibleDescription = help;

            int P(int n) => window.ScalePx(n);
            int width = Math.Min(P(354), window.ClientSize.Width - P(12));
            if (width < P(280)) return;
            int content = width - P(36);
            int lines = TextRenderer.MeasureText(help, Font, new Size(content, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            int row = P(70) + Math.Max(3 * Font.Height, lines) + P(10);
            int height = row + P(46);
            Point anchor = window.PointToClient(target.PointToScreen(new Point(
                target == window.bookmarks || target == window.sidebar ? P(70) : target.Width / 2,
                target == window.sidebar ? window.sidebar.ItemHeight : target.Height)));
            int left = Math.Clamp(anchor.X - width / 2, P(4), window.ClientSize.Width - width - P(4));
            int top = Math.Min(anchor.Y, window.ClientSize.Height - height - P(4));
            int arrow = Math.Clamp(anchor.X - left, P(12), width - P(12));
            bool reshape = tip != arrow || Width != width || Height != height;
            tip = arrow;
            SetBounds(left, Math.Max(0, top), width, height);
            title.SetBounds(P(58), P(26), width - P(127), P(30));
            counter.SetBounds(width - P(66), P(26), P(48), P(30));
            body.SetBounds(P(18), P(66), content, row - P(68));
            skip.SetBounds(P(8), row, P(50), P(31));
            previous.SetBounds(width - P(174), row, P(68), P(31));
            next.SetBounds(width - P(98), row, P(80), P(31));
            if (reshape)
            {
                using var outline = Outline();
                Region = new Region(outline);
            }
            Invalidate();
        }

        private GraphicsPath Outline()
        {
            int d = window.ScalePx(16), y = window.ScalePx(9);
            int right = Width - 1, bottom = Height - 1;
            var path = new GraphicsPath();
            path.AddArc(0, y, d, d, 180, 90);
            path.AddLine(Math.Max(d / 2, tip - y), y, tip, 0);
            path.AddLine(tip, 0, tip + y, y);
            path.AddArc(right - d, y, d, d, 270, 90);
            path.AddArc(right - d, bottom - d, d, d, 0, 90);
            path.AddArc(0, bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int P(int n) => window.ScalePx(n);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var outline = Outline();
            using var border = new Pen(Color.FromArgb(159, 186, 220), P(2));
            g.DrawPath(border, outline);
            var icon = new Rectangle(P(18), P(25), P(32), P(32));
            using var tint = new SolidBrush(Color.FromArgb(230, 241, 255));
            g.FillRoundedRectangle(tint, icon, new Size(P(7), P(7)));
            TextRenderer.DrawText(g, Step switch { 0 => FluentIcons.TabDesktopMultiple20, 1 => FluentIcons.Star16, _ => FluentIcons.Settings20 },
                symbol, icon, Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                window.ClientSizeChanged -= Reposition;
                window.strip.NewTabButton.LocationChanged -= Reposition;
                window.primaryBar.Star.LocationChanged -= Reposition;
                window.bookmarks.LocationChanged -= Reposition;
                heading.Dispose();
                symbol.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
