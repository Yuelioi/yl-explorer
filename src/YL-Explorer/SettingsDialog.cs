using System.Drawing.Drawing2D;

namespace YLExplorer;

internal enum SettingsPage { General, Integration, Tabs, Appearance, Navigation, Shortcuts, Extensions, About }

internal sealed partial class SettingsDialog : Form
{
    private static readonly (string Title, string Symbol)[] Sections =
    [
        ("常规", "\uE713"), ("系统集成", "\uE7F8"), ("标签页", "\uE78B"), ("外观", "\uE790"),
        ("导航与鼠标", "\uE962"), ("快捷键", "\uE765"), ("扩展", "\uE74C"), ("关于", "\uE946")
    ];
    private static Color Accent => AppTheme.Accent;
    private static Color Ink => AppTheme.Ink;
    private static Color Muted => AppTheme.Muted;
    private static Color Canvas => AppTheme.Dark ? Color.FromArgb(24, 26, 30) : Color.FromArgb(244, 247, 251);
    private static readonly Color Primary = Color.FromArgb(16, 93, 197);
    private readonly Font bold = new("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
    private readonly Font titleFont = new("Microsoft YaHei UI", 16f, FontStyle.Bold);
    private readonly Font glyph = new("Segoe MDL2 Assets", 13f);
    private readonly Icon? badge = Icon.ExtractIcon(Application.ExecutablePath, 0, 32);
    private readonly ListBox navigation = new()
    {
        DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 43, IntegralHeight = false,
        BorderStyle = BorderStyle.None, AccessibleName = "设置分类", BackColor = AppTheme.Paper
    };
    private readonly Panel[] pages = new Panel[Sections.Length];
    private readonly Label heading, footer;
    private readonly Action<Preferences, WindowOptions> save;
    private readonly string directory;
    private readonly ShellIntegration integration;
    private readonly ToolTip tips = new();
    private readonly CancellationTokenSource lifetime = new();
    private Preferences options;
    private WindowOptions view;
    private Panel stack = null!;
    private int y;
    private const int Width96 = 842, Height96 = 576, Rail = 188, Gap = 26, Body = Width96 - Rail;
    private const AnchorStyles Across = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
    private const AnchorStyles Stretch = Across | AnchorStyles.Bottom;
    internal bool OpenCommands { get; private set; }
    internal bool GuideRequested { get; private set; }

    internal SettingsDialog(Preferences options, WindowOptions view, string directory,
        Action<Preferences, WindowOptions> save, SettingsPage first = SettingsPage.General,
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
            side.Controls.Add(new PictureBox { Bounds = new(17, 21, 30, 30), Image = badge.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom });
        Caption(side, "月离文件管理器", 56, 16, 130, 40, bold);
        navigation.SetBounds(10, 76, Rail - 20, Height96 - 92);
        navigation.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
        navigation.Items.AddRange(Sections.Select(item => item.Title).ToArray());
        navigation.DrawItem += DrawNav;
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
            Controls.Add(stack);
            y = 0;
            switch ((SettingsPage)i)
            {
                case SettingsPage.General: GeneralPage(); break;
                case SettingsPage.Integration: IntegrationPage(); break;
                case SettingsPage.Tabs: TabPage(); break;
                case SettingsPage.Appearance: AppearancePage(); break;
                case SettingsPage.Navigation: NavigationPage(); break;
                case SettingsPage.Shortcuts: ShortcutsPage(); break;
                case SettingsPage.Extensions: ExtensionsPage(); break;
                case SettingsPage.About: AboutPage(); break;
            }
        }

        var guide = ActionButton(this, "新手引导", Width96 - Gap - 104, 20, 104, () =>
        {
            bool changed = this.options != options || this.view != view ||
                (home.SelectedIndex == 4 && customPath.Text.Trim().Trim('"') != originalHome);
            if (changed && (MessageBox.Show(this, "保存当前更改并开始新手引导？", "新手引导",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK || !Commit())) return;
            GuideRequested = true;
            DialogResult = DialogResult.OK;
        });
        var actions = new Panel { Bounds = new(Rail, Height96 - 64, Body, 64), BackColor = AppTheme.Paper };
        footer = Caption(actions, "", Gap, 4, Body - 243, 56, color: Muted);
        footer.Anchor = Across;
        var cancel = ActionButton(actions, "取消", Body - 114, 15, 88, () => DialogResult = DialogResult.Cancel);
        var ok = ActionButton(actions, "保存", Body - 212, 15, 88, () => Commit(), true);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(actions);
        AcceptButton = ok;
        CancelButton = cancel;
        navigation.SelectedIndex = (int)first;
        // Anchor distances cached before a monitor change can push the action
        // row outside the window. Derive page bounds from the current client area.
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
        ClientSizeChanged += (_, _) => ArrangePages();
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
        if (selected)
        {
            using var palette = new SolidBrush(AppTheme.Selection);
            using var accent = new SolidBrush(Accent);
            e.Graphics.FillRectangle(palette, 0, rect.Top + P(2), rect.Width, rect.Height - P(4));
            e.Graphics.FillRectangle(accent, 0, rect.Top + P(11), P(3), rect.Height - P(22));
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
            SettingsPage.Integration => "Quicker 开关保存后生效。Windows 集成确认后立即生效。",
            SettingsPage.Extensions => "外部工具的更改立即生效。",
            SettingsPage.Appearance => "标签栏位置、书签栏、功能区和右侧窗格仅调整当前窗口。",
            SettingsPage.Navigation => "侧栏项目在所有窗口生效。显示导航窗格仅影响当前窗口。",
            SettingsPage.Shortcuts => "关闭后，点主窗口左上角的应用图标可进入设置。",
            _ => ""
        };
        if (index == (int)SettingsPage.Integration) RefreshIntegration();
        if (index == (int)SettingsPage.Extensions) RefreshTools();
    }

    private Panel Row(int height = 54, int before = 1)
    {
        if (y > 0) y += before;
        var row = new Panel { Bounds = new(Gap, y, Body - 2 * Gap, height), Anchor = Across, BackColor = AppTheme.Paper };
        stack.Controls.Add(row);
        y += height;
        return row;
    }

    private void Group(string name)
    {
        if (y > 0) y += 13;
        Caption(stack, name, Gap, y, Body - 2 * Gap, 32, bold, Muted).Anchor = Across;
        y += 32;
    }

    private Label Caption(Control owner, string text, int x, int top, int width, int height,
        Font? font = null, Color? color = null)
    {
        var label = new Label { Text = text, Bounds = new(x, top, width, height), UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft, Font = font ?? Font, ForeColor = color ?? Ink };
        owner.Controls.Add(label);
        return label;
    }

    private Button ActionButton(Control owner, string label, int x, int top, int width, Action? action, bool primary = false)
    {
        var b = new AppTheme.DialogButton { Text = label, Bounds = new(x, top, width, 33), AccessibleName = label,
            Anchor = AnchorStyles.Right | AnchorStyles.Top, FlatStyle = FlatStyle.Flat, UseMnemonic = false,
            ForeColor = primary ? Color.White : Ink, BackColor = primary ? Primary : AppTheme.Paper };
        b.FlatAppearance.BorderColor = primary ? Primary : AppTheme.Line;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(10, 75, 163) : Canvas;
        b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(8, 59, 132) : AppTheme.Selection;
        if (primary) b.EnabledChanged += (_, _) =>
        {
            b.BackColor = b.Enabled ? Primary : Canvas;
            b.FlatAppearance.BorderColor = b.Enabled ? Primary : Color.FromArgb(195, 205, 220);
        };
        if (action != null) b.Click += (_, _) => action();
        owner.Controls.Add(b);
        return b;
    }

    private CheckBox Toggle(string name, bool initial, Action<bool> changed, string? explanation = null)
    {
        int h = explanation == null ? 49 : 70;
        var row = Row(h);
        var check = new SettingSwitch { Text = name, AccessibleName = name, Checked = initial, AccessibleDescription = explanation,
            Bounds = new(18, 0, row.Width - 36, h), Detail = explanation, Anchor = Across };
        check.CheckedChanged += (_, _) => changed(check.Checked);
        row.Controls.Add(check);
        return check;
    }

    private sealed class SettingSwitch : CheckBox
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal string? Detail { get; init; }
        internal SettingSwitch()
        {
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
            int top = (Height - P(22)) / 2, left = Width - P(42);
            var track = new Rectangle(left, top, P(41), P(22));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var shape = new GraphicsPath();
            shape.AddArc(track.Left, track.Top, track.Height, track.Height, 90, 180);
            shape.AddArc(track.Right - track.Height, track.Top, track.Height, track.Height, -90, 180);
            shape.CloseFigure();
            using var fill = new SolidBrush(!Enabled ? AppTheme.Line : Checked ? Primary : Color.FromArgb(138, 150, 166));
            g.FillPath(fill, shape);
            g.FillEllipse(Brushes.White, Checked ? track.Right - P(19) : track.Left + P(3), top + P(3), P(16), P(16));
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, left - P(10), Height - (Detail == null ? 0 : P(22))), Enabled ? Ink : Muted, flags);
            if (Detail != null)
                TextRenderer.DrawText(g, Detail, Font, new Rectangle(0, P(23), left - P(10), Height - P(23)), Muted, flags);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(0, P(4), Width, Height - P(8)));
        }
    }

    private ComboBox Choice(string name, string[] labels, int selected, Action<int> changed)
    {
        var row = Row();
        Caption(row, name, 18, 0, row.Width - 286, row.Height).Anchor = Across;
        var combo = new ComboBox { AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            BackColor = Canvas, ForeColor = Ink,
            Bounds = new(row.Width - 240, 14, 222, 28), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        combo.Items.AddRange(labels);
        combo.SelectedIndex = selected;
        combo.SelectedIndexChanged += (_, _) => changed(combo.SelectedIndex);
        row.Controls.Add(combo);
        return combo;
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
        if (disposing) { bold.Dispose(); titleFont.Dispose(); glyph.Dispose(); badge?.Dispose(); }
    }
}
