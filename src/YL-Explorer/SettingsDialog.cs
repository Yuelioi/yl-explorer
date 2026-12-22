using System.Drawing.Drawing2D;

namespace YLExplorer;

internal enum SettingsPage { General, Tabs, Bookmarks, Shortcuts, Navigation, Integration, Extensions, About }

internal sealed partial class SettingsDialog : Form
{
    private static readonly (string Title, string Symbol)[] Sections =
    [
        ("常规", FluentIcons.Settings20), ("标签页", FluentIcons.TabDesktopMultiple20), ("收藏夹", FluentIcons.Star16),
        ("快捷键", FluentIcons.Keyboard20), ("导航", FluentIcons.FolderMultiple20), ("系统集成", FluentIcons.Desktop20),
        ("扩展", FluentIcons.PuzzlePiece20), ("关于", FluentIcons.Info20)
    ];
    private static Color Accent => AppTheme.Accent;
    private static Color Ink => AppTheme.Ink;
    private static Color Muted => AppTheme.Muted;
    private static Color Canvas => AppTheme.Canvas;
    private static Color Edge => AppTheme.Edge;
    private static Color Primary => AppTheme.Primary;
    private static Color OnPrimary => AppTheme.OnPrimary;
    private readonly Font bold = new("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
    private readonly Font titleFont = new("Microsoft YaHei UI", 17f, FontStyle.Bold);
    private readonly Font brandFont = new("Segoe UI", 12f, FontStyle.Bold);
    private readonly Font detailFont = new("Microsoft YaHei UI", 9f);
    private readonly Font glyph = FluentIcons.Create(15);
    private readonly Icon? badge = Icon.ExtractIcon(Application.ExecutablePath, 0, 32);
    private readonly ListBox navigation = new()
    {
        DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 43, IntegralHeight = false,
        BorderStyle = BorderStyle.None, AccessibleName = "设置分类", BackColor = AppTheme.Paper
    };
    private readonly Panel[] pages = new Panel[Sections.Length];
    private readonly Label heading, footer;
    private readonly Action<Preferences, WindowOptions, string?> save;
    private readonly string directory;
    private readonly ShellIntegration integration;
    private readonly ToolTip tips = new();
    private readonly CancellationTokenSource lifetime = new();
    private Preferences options;
    private WindowOptions view;
    private Panel stack = null!;
    private int y, hotCategory = -1;
    private AppTheme.DialogCard? lastRow;
    private const int Width96 = 868, Height96 = 624, Rail = 192, Gap = 26, Body = Width96 - Rail;
    private const AnchorStyles Across = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
    private const AnchorStyles Stretch = Across | AnchorStyles.Bottom;
    internal bool OpenCommands { get; private set; }
    internal bool GuideRequested { get; private set; }
    internal bool ManageBookmarks { get; private set; }

    internal SettingsDialog(Preferences options, WindowOptions view, string directory,
        Action<Preferences, WindowOptions, string?> save, Action<bool> saveQuicker, SettingsPage first = SettingsPage.General,
        ShellIntegration? integration = null)
    {
        this.options = options;
        originalHome = options.Home;
        this.view = view;
        this.directory = directory;
        this.save = save;
        this.integration = integration ?? new ShellIntegration();
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(Width96, Height96);
        MinimumSize = new Size(800, 446);
        Font = new Font("Microsoft YaHei UI", 9.5f);
        HandleCreated += (_, _) => AppTheme.StyleCaption(this);
        Text = "设置 · YL-Explorer";
        Icon = badge;
        BackColor = Canvas;
        ForeColor = Ink;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;

        var side = new Panel { Bounds = new(0, 0, Rail, Height96), BackColor = AppTheme.Paper };
        if (badge != null)
            side.Controls.Add(new PictureBox { Bounds = new(22, 23, 32, 32), Image = badge.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom });
        Caption(side, "YL-Explorer", 63, 15, 125, 25, brandFont);
        Caption(side, "月离文件管理器", 64, 39, 125, 21, detailFont, Muted);
        side.Paint += (_, e) =>
        {
            using var rule = new Pen(Edge);
            e.Graphics.DrawLine(rule, side.Width - 1, 0, side.Width - 1, side.Height);
        };
        navigation.SetBounds(10, 76, Rail - 20, Height96 - 92);
        navigation.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
        navigation.Items.AddRange(Sections.Select(item => item.Title).ToArray());
        navigation.DrawItem += DrawNav;
        void Highlight(int index)
        {
            if (index == hotCategory) return;
            int old = hotCategory;
            hotCategory = index;
            if (old >= 0) navigation.Invalidate(navigation.GetItemRectangle(old));
            if (index >= 0) navigation.Invalidate(navigation.GetItemRectangle(index));
        }
        navigation.MouseMove += (_, e) => Highlight(navigation.IndexFromPoint(e.Location));
        navigation.MouseLeave += (_, _) => Highlight(-1);
        navigation.SelectedIndexChanged += (_, _) => ShowPage();
        side.Controls.Add(navigation);
        Controls.Add(side);

        heading = Caption(this, "", Rail + Gap, 15, Body - 2 * Gap, 43, titleFont);
        for (int i = 0; i < pages.Length; i++)
        {
            stack = pages[i] = new Panel
            {
                Bounds = new(Rail, 68, Body, Height96 - 132), Visible = false,
                AccessibleName = Sections[i].Title, AutoScroll = true, AutoScrollMargin = new Size(0, 14)
            };
            if (AppTheme.Dark)
                stack.HandleCreated += (sender, _) => AppTheme.StyleExplorerControl((Panel)sender!);
            Controls.Add(stack);
            y = 0;
            lastRow = null;
            switch ((SettingsPage)i)
            {
                case SettingsPage.General: GeneralPage(); break;
                case SettingsPage.Tabs: TabPage(); break;
                case SettingsPage.Bookmarks:
                    BookmarksPage(() => ManageBookmarks = FinishSettings("保存当前更改并打开书签管理器？"));
                    break;
                case SettingsPage.Shortcuts: ShortcutsPage(); break;
                case SettingsPage.Navigation: NavigationPage(); break;
                case SettingsPage.Integration: IntegrationPage(saveQuicker); break;
                case SettingsPage.Extensions: ExtensionsPage(); break;
                case SettingsPage.About: AboutPage(); break;
            }
        }

        bool FinishSettings(string prompt)
        {
            bool changed = newDirectory != null || this.options != (options with { QuickerEnabled = this.options.QuickerEnabled }) || this.view != view ||
                (customHome.Checked && customPath.Text.Trim().Trim('"') != originalHome);
            if (changed)
                return MessageBox.Show(this, prompt, "设置", MessageBoxButtons.OKCancel, MessageBoxIcon.Question)
                    == DialogResult.OK && Commit();
            DialogResult = DialogResult.OK;
            return true;
        }
        var guide = ActionButton(this, "新手引导", Width96 - Gap - 104, 20, 104, () =>
        {
            GuideRequested = FinishSettings("保存当前更改并开始新手引导？");
        });
        var actions = new Panel { Bounds = new(Rail, Height96 - 64, Body, 64), BackColor = AppTheme.Paper };
        actions.Paint += (_, e) =>
        {
            using var rule = new Pen(Edge);
            e.Graphics.DrawLine(rule, 0, 0, actions.Width, 0);
        };
        footer = Caption(actions, "", Gap, 4, Body - 243, 56, detailFont, Muted);
        footer.Anchor = Across;
        var cancel = ActionButton(actions, "取消", Body - 114, 15, 88, () => DialogResult = DialogResult.Cancel);
        var ok = ActionButton(actions, "保存", Body - 212, 15, 88, () => Commit(), true);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(actions);
        AcceptButton = ok;
        CancelButton = cancel;
        navigation.SelectedIndex = (int)first;
        // ClientSizeChanged can fire midway through DPI scaling. Let WinForms finish
        // scaling the children before resizing their parents, or anchors apply twice.
        void ArrangePages()
        {
            if (IsDisposed || Disposing || WindowState == FormWindowState.Minimized) return;
            int P(int n) => LogicalToDeviceUnits(n);
            int rail = P(Rail), body = Math.Max(1, ClientSize.Width - rail), bottom = ClientSize.Height - P(64);
            side.SetBounds(0, 0, rail, ClientSize.Height);
            navigation.SetBounds(P(10), P(76), rail - P(20), Math.Max(1, ClientSize.Height - P(92)));
            int itemHeight = Math.Clamp(navigation.Height / Sections.Length, P(33), P(43));
            if (navigation.ItemHeight != itemHeight) navigation.ItemHeight = itemHeight;
            guide.SetBounds(ClientSize.Width - P(Gap + 104), P(20), P(104), P(33));
            heading.SetBounds(rail + P(Gap), P(15), Math.Max(1, body - P(2 * Gap + 116)), P(43));
            foreach (var page in pages)
                page.SetBounds(rail, P(68), body, Math.Max(1, bottom - P(68)));
            actions.SetBounds(rail, bottom, body, P(64));
        }
        Load += (_, _) => ArrangePages();
        Layout += (_, _) => ArrangePages();
        DpiChanged += (_, _) => BeginInvoke(ArrangePages);
        Shown += (_, _) => navigation.Focus();
        ResumeLayout(true);
    }

    private void DrawNav(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        var rect = e.Bounds;
        int P(int n) => LogicalToDeviceUnits(n);
        using var paper = new SolidBrush(AppTheme.Paper);
        e.Graphics.FillRectangle(paper, rect);
        if (selected || e.Index == hotCategory)
        {
            using var palette = new SolidBrush(selected ? AppTheme.Selection : AppTheme.Surface);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillRoundedRectangle(palette, Rectangle.Inflate(rect, -1, -P(2)), new Size(P(14), P(14)));
            if (selected)
            {
                using var accent = new SolidBrush(Primary);
                e.Graphics.FillRoundedRectangle(accent, new Rectangle(P(2), rect.Top + (rect.Height - P(18)) / 2,
                    P(3), P(18)), new Size(P(1), P(1)));
            }
        }
        var (name, icon) = Sections[e.Index];
        var color = selected ? Accent : Ink;
        const TextFormatFlags align = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(e.Graphics, icon, glyph, new Rectangle(P(14), rect.Top, P(30), rect.Height), color, align);
        TextRenderer.DrawText(e.Graphics, name, selected ? bold : Font,
            new Rectangle(P(46), rect.Top, rect.Width - P(46), rect.Height), color, align);
        if (navigation.Focused && e.State.HasFlag(DrawItemState.Focus) && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(rect, -2, -3));
    }

    private void ShowPage()
    {
        int index = navigation.SelectedIndex;
        if (index < 0) return;
        navigation.Invalidate();
        heading.Text = Sections[index].Title;
        for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == index;
        footer.Text = (SettingsPage)index switch
        {
            SettingsPage.Integration => "仅「增强文件夹接管」需保存，其他开关立即生效。",
            SettingsPage.Extensions => "外部工具的更改立即生效。",
            SettingsPage.Tabs => "标签栏位置仅影响当前窗口，其他设置在所有窗口生效。",
            SettingsPage.Bookmarks => "书签栏的显示和位置仅影响当前窗口，所有窗口共用一份书签。",
            SettingsPage.General => "主题和托盘设置对所有窗口生效，功能区和右侧窗格仅影响当前窗口。",
            SettingsPage.Navigation => "侧栏项目在所有窗口生效。显示导航窗格仅影响当前窗口。",
            SettingsPage.Shortcuts => "关闭快捷键后，点主窗口左上角的应用图标可进入设置。",
            _ => ""
        };
        if (index == (int)SettingsPage.Integration) RefreshIntegration();
        if (index == (int)SettingsPage.Extensions) RefreshTools();
    }

    private Panel Row(int height = 54, int before = 0)
    {
        if (y > 0) y += before;
        if (before > 0) lastRow = null;
        var row = new AppTheme.DialogCard(lastRow == null) { Bounds = new(Gap, y, Body - 2 * Gap, height), Anchor = Across };
        if (lastRow != null) lastRow.Last = false;
        lastRow = row;
        stack.Controls.Add(row);
        y += height;
        return row;
    }

    private void Group(string name)
    {
        lastRow = null;
        if (y > 0) y += 13;
        Caption(stack, name, Gap, y, Body - 2 * Gap, 32, bold).Anchor = Across;
        y += 32;
    }

    private Label Caption(Control owner, string text, int x, int top, int width, int height,
        Font? font = null, Color? color = null)
    {
        if (owner is AppTheme.DialogCard && top == 0) { top++; height -= 2; }
        var label = new Label { Text = text, Bounds = new(x, top, width, height), UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft, Font = font ?? (color == Muted ? detailFont : Font), ForeColor = color ?? Ink };
        owner.Controls.Add(label);
        return label;
    }

    private Button ActionButton(Control owner, string label, int x, int top, int width, Action? action, bool primary = false)
    {
        var b = new AppTheme.CommandButton(primary) { Text = label, Bounds = new(x, top, width, 33), AccessibleName = label,
            Anchor = AnchorStyles.Right | AnchorStyles.Top };
        if (action != null) b.Click += (_, _) => action();
        owner.Controls.Add(b);
        return b;
    }

    private CheckBox Toggle(string name, bool initial, Action<bool> changed, string? explanation = null)
    {
        var check = SwitchRow(name, explanation);
        check.Checked = initial;
        check.CheckedChanged += (_, _) => changed(check.Checked);
        return check;
    }

    private SettingSwitch SwitchRow(string name, string? explanation)
    {
        int h = explanation == null ? 49 : 70;
        var row = Row(h);
        var check = new SettingSwitch(detailFont) { Text = name, AccessibleName = name, AccessibleDescription = explanation,
            Bounds = new(18, 1, row.Width - 36, h - 2), Detail = explanation, Anchor = Across };
        row.Controls.Add(check);
        return check;
    }

    private sealed class SettingSwitch : CheckBox
    {
        private readonly Font detail;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal string? Detail { get; set; }
        internal SettingSwitch(Font detail)
        {
            this.detail = detail;
            AutoSize = false;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int P(int n) => LogicalToDeviceUnits(n);
            var g = e.Graphics;
            g.Clear(BackColor);
            int top = (Height - P(20)) / 2, left = Width - P(42);
            var track = new Rectangle(left, top, P(40), P(20));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var radius = new Size(track.Height, track.Height);
            bool on = CheckState == CheckState.Checked;
            using var fill = new SolidBrush(!Enabled ? Edge : on ? Primary : AppTheme.Surface);
            using var outline = new Pen(!Enabled ? AppTheme.Line : on ? Primary : Muted);
            using var thumb = new SolidBrush(on && Enabled ? OnPrimary : Muted);
            g.FillRoundedRectangle(fill, track, radius);
            g.DrawRoundedRectangle(outline, track, radius);
            int x = on ? track.Right - P(16) : left + P(4);
            g.FillEllipse(thumb, x, top + P(4), P(12), P(12));
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, left - P(10), Height - (Detail == null ? 0 : P(22))), Enabled ? Ink : Muted, flags);
            if (Detail != null)
                TextRenderer.DrawText(g, Detail, detail, new Rectangle(0, P(23), left - P(10), Height - P(23)), Muted, flags);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(0, P(4), Width, Height - P(8)));
        }
    }

    protected override void Dispose(bool disposing)
    {
        // Closing the owner can dispose this dialog before ShowDialog returns to its using scope.
        if (disposing && (IsDisposed || Disposing)) return;
        if (disposing)
        {
            lifetime.Cancel();
            lifetime.Dispose();
            tips.Dispose();
            foreach (var picture in Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<PictureBox>()))
                picture.Image?.Dispose();
        }
        base.Dispose(disposing);
        if (disposing) { bold.Dispose(); titleFont.Dispose(); detailFont.Dispose(); brandFont.Dispose(); glyph.Dispose(); badge?.Dispose(); }
    }
}
