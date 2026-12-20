namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private readonly NavigationButton foldTabs = new(FluentIcons.PanelLeftContract16, "收起标签栏");
    private readonly NavigationButton searchTabs = new(FluentIcons.TabDesktopSearch16, "搜索已打开的标签");

    private void InitializeTabTools()
    {
        header.Controls.AddRange([foldTabs, searchTabs]);
        foldTabs.Click += (_, _) => ToggleTabRail();
        searchTabs.Click += (_, _) => ShowTabFinder();
        strip.SearchRequested += ShowTabFinder;
        tips.SetToolTip(foldTabs, foldTabs.AccessibleName);
        tips.SetToolTip(searchTabs, searchTabs.AccessibleName);
    }

    private void ShowTabFinder() => new TabFinder(this).Show(this);

    private void PlaceTabTools(int width, int unit)
    {
        foldTabs.Visible = width > 0;
        searchTabs.Visible = width > 0;
        if (width == 0) return;
        var hint = tabLayout.IconsOnly ? "展开标签栏" : "收起标签栏";
        if (foldTabs.AccessibleName != hint)
        {
            foldTabs.Text = tabLayout.IconsOnly ? FluentIcons.PanelLeftExpand16 : FluentIcons.PanelLeftContract16;
            tips.SetToolTip(foldTabs, foldTabs.AccessibleName = hint);
        }
        int pad = ScalePx(3), height = Math.Max(1, header.Height - pad * 2);
        int inset = width < 2 * (unit + pad) ? 0 : pad;
        int size = Math.Min(unit, width / 2);
        foldTabs.SetBounds(inset, pad, size, height);
        searchTabs.SetBounds(width - inset - size, pad, size, height);
    }

    private sealed class TabFinder : Form
    {
        private readonly ExplorerWindow window;
        private readonly NavigationInput query = new()
        {
            AccessibleName = "搜索已打开的标签", PlaceholderText = "输入标签名或文件夹路径"
        };
        private readonly ListBox results = new()
        {
            AccessibleName = "匹配的标签", BorderStyle = BorderStyle.None, IntegralHeight = false,
            DrawMode = DrawMode.OwnerDrawFixed, TabStop = false, DisplayMember = nameof(Match.Title)
        };
        private readonly Label empty = new() { Text = "没有匹配的标签", TextAlign = ContentAlignment.MiddleCenter };
        internal sealed record Match(FolderTab Tab)
        {
            public string Title => Tab.Name;
            public string Context
            {
                get
                {
                    string path = Tab.Location;
                    if (!Path.IsPathFullyQualified(path)) return "系统文件夹";
                    // The title already names the leaf. Keep the parent visible for same-name tabs.
                    string folder = Path.TrimEndingDirectorySeparator(path);
                    return string.Equals(Path.GetFileName(folder), Title, StringComparison.OrdinalIgnoreCase)
                        ? Path.GetDirectoryName(folder) ?? path : path;
                }
            }
        }

        public TabFinder(ExplorerWindow owner)
        {
            window = owner;
            Font = window.Font;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = AppTheme.Line;
            query.BackColor = results.BackColor = empty.BackColor = AppTheme.Paper;
            query.ForeColor = results.ForeColor = AppTheme.Ink;
            empty.ForeColor = AppTheme.Muted;
            Controls.AddRange([results, empty]);
            int P(int n) => window.ScalePx(n);
            var origin = window.tabLayout.OnLeft
                ? window.header.PointToScreen(new Point(P(4), window.header.Height))
                : window.strip.PointToScreen(new Point(window.strip.Width - P(366), window.strip.Height));
            var area = Screen.FromPoint(origin).WorkingArea;
            int width = Math.Min(P(366), area.Width);
            int inputHeight = Math.Max(P(34), query.LineHeight + P(12));
            var input = new Panel { BackColor = AppTheme.Paper, Bounds = new(1, 1, width - 2, inputHeight) };
            var label = new Label
            {
                Text = "搜索标签", ForeColor = AppTheme.Accent, TextAlign = ContentAlignment.MiddleLeft,
                Bounds = new Rectangle(P(8), 0, P(63), inputHeight)
            };
            label.Click += (_, _) => query.Focus();
            input.Controls.AddRange([label, query]);
            Controls.Add(input);
            query.Place(label.Right, input.Width - P(10), inputHeight);
            results.ItemHeight = 2 * Font.Height + P(8);
            results.DrawItem += DrawResult;
            results.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left && results.IndexFromPoint(e.Location) >= 0) Choose();
            };
            results.HandleCreated += (_, _) => AppTheme.StyleExplorerControl(results);
            query.TextChanged += (_, _) => Filter();
            Shown += (_, _) => query.Focus();
            Deactivate += (_, _) => Close();
            Filter();

            void Filter()
            {
                string term = query.Text.Trim();
                results.BeginUpdate();
                try
                {
                    results.Items.Clear();
                    foreach (var tab in window.tabs)
                        if (tab.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                            tab.Location.Contains(term, StringComparison.OrdinalIgnoreCase))
                            results.Items.Add(new Match(tab));
                    if (results.Items.Count > 0)
                        results.SelectedIndex = term.Length == 0 ? Math.Max(0, window.selected) : 0;
                }
                finally { results.EndUpdate(); }
                int chrome = input.Bottom + 2;
                int limit = window.Options.TabSearchRows;
                int bottom = Math.Min(area.Bottom, window.PointToScreen(new Point(0, window.ClientSize.Height)).Y);
                int rows = VisibleRows(results.Items.Count, limit, bottom - origin.Y - chrome, results.ItemHeight);
                int height = Math.Min(area.Height, chrome + rows * results.ItemHeight);
                Bounds = new Rectangle(Math.Clamp(origin.X, area.Left, area.Right - width),
                    Math.Max(area.Top, Math.Min(origin.Y, area.Bottom - height)), width, height);
                empty.Bounds = results.Bounds = new Rectangle(1, input.Bottom + 1, width - 2, Math.Max(1, height - chrome));
                empty.Visible = results.Items.Count == 0;
                results.Visible = results.Items.Count > 0;
            }
        }

        internal static int VisibleRows(int count, int limit, int space, int itemHeight)
        {
            int available = Math.Max(1, space / itemHeight);
            return Math.Clamp(count, 1, limit == 0 ? available : Math.Min(limit, available));
        }

        private void DrawResult(object? sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || results.Items[e.Index] is not Match match) return;
            var bounds = e.Bounds;
            bool selected = e.State.HasFlag(DrawItemState.Selected);
            using var brush = new SolidBrush(selected ? AppTheme.Selection : AppTheme.Paper);
            e.Graphics.FillRectangle(brush, bounds);
            bounds.Inflate(-window.ScalePx(10), -window.ScalePx(4));
            var line = bounds with { Height = Font.Height };
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics, match.Title, Font, line, AppTheme.Ink, flags | TextFormatFlags.EndEllipsis);
            line.Y += Font.Height;
            var path = match.Context;
            if (TextRenderer.MeasureText(e.Graphics, path, Font, Size.Empty, flags).Width > line.Width)
            {
                string? parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(parent))
                {
                    string root = Path.GetPathRoot(path) ?? "";
                    int from = Path.GetDirectoryName(parent)?.Length ?? parent.Length;
                    if (from > root.Length) path = root + "…" + path[from..];
                }
            }
            TextRenderer.DrawText(e.Graphics, path, Font, line, AppTheme.Muted, flags | TextFormatFlags.EndEllipsis);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            if (keyData == Keys.Enter) { Choose(); return true; }
            if (keyData is Keys.Down or Keys.Up && results.Items.Count > 0)
            {
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (keyData == Keys.Down ? 1 : -1),
                    0, results.Items.Count - 1);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void Choose()
        {
            if (results.SelectedItem is not Match match) return;
            Close();
            int index = window.tabs.IndexOf(match.Tab);
            if (index >= 0 && !window.closing) window.Select(index);
        }
    }
}
