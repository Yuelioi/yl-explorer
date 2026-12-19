namespace YLExplorer;

internal sealed class FolderSearchBox : Panel
{
    private readonly NavigationInput input = new() { AccessibleName = "搜索文件名", MaxLength = 255 };
    private readonly Button clear, submit;
    private readonly ToolTip tips = new();
    private bool results, syncing;

    internal event Action<string, bool>? Requested;
    internal event Action<string>? Edited;
    internal event Action? Dismissed;
    internal string Query => input.Text;
    internal int InputHeight => input.LineHeight;

    internal FolderSearchBox()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.White;
        Margin = new Padding(8, 0, 6, 0);
        DoubleBuffered = true;
        AccessibleName = "搜索";
        submit = IconButton(FluentIcons.Search16, "搜索当前文件夹及其子文件夹（Enter）", Run);
        clear = IconButton(FluentIcons.Dismiss12, "清除搜索（Esc）", Clear);
        clear.Visible = false;
        Controls.Add(input);
        input.TextChanged += (_, _) =>
        {
            clear.Visible = input.TextLength > 0 || results;
            if (!syncing) Edited?.Invoke(input.Text);
        };
        input.GotFocus += (_, _) => Invalidate();
        input.LostFocus += (_, _) => Invalidate();
        input.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Run(e.Control && shortcutsEnabled); }
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Clear(); }
        };
        ApplyShortcuts(true);
    }

    private bool shortcutsEnabled;

    internal void ApplyTheme()
    {
        BackColor = input.BackColor = clear.BackColor = submit.BackColor = AppTheme.Paper;
        input.ForeColor = clear.ForeColor = submit.ForeColor = AppTheme.Ink;
        Invalidate();
    }

    internal void ApplyShortcuts(bool enabled)
    {
        shortcutsEnabled = enabled;
        tips.SetToolTip(input, "按文件名搜索，支持 * 和 ?。" + (enabled ? "按 Ctrl+Enter 在新标签中搜索。" : ""));
    }

    private void Run() => Run(ModifierKeys.HasFlag(Keys.Control));

    private void Run(bool newTab)
    {
        if (string.IsNullOrWhiteSpace(Query)) { Clear(); return; }
        Requested?.Invoke(Query.Trim(), newTab);
    }

    private void Clear()
    {
        input.Clear();
        Dismissed?.Invoke();
    }

    internal void SetScope(string name, string? query, string? draft)
    {
        input.PlaceholderText = "搜索 " + name;
        results = query != null;
        syncing = true;
        try { input.Text = draft ?? query ?? ""; }
        finally { syncing = false; }
        clear.Visible = results || input.TextLength > 0;
    }

    internal void Edit() { input.Focus(); input.SelectAll(); }

    private Button IconButton(string glyph, string name, Action click)
    {
        var button = new NavigationButton(glyph, name);
        button.Click += (_, _) => click();
        button.VisibleChanged += (_, _) => PerformLayout();
        tips.SetToolTip(button, name);
        Controls.Add(button);
        return button;
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (clear == null) return;
        int side = LogicalToDeviceUnits(23);
        int height = Math.Max(1, Height - 2);
        submit.Bounds = new Rectangle(Width - side - 1, 1, side, height);
        clear.Bounds = new Rectangle(submit.Left - side, 1, side, height);
        input.Place(side / 3, (clear.Visible ? clear.Left : submit.Left) - 2, Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, input.Focused ? SystemColors.Highlight :
            NavigationButton.Border, ButtonBorderStyle.Solid);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
    }
}
