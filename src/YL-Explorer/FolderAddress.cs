namespace YLExplorer;

internal sealed record Crumb(string Label, string Path);

// A plain edit control retains normal paste, selection, IME and Shell autocompletion.
// The breadcrumb buttons live above it while the path is not being edited.
internal sealed class FolderAddress : Panel
{
    private readonly List<Crumb> crumbs = [];
    private readonly ToolTip tips = new();
    private readonly Panel trail = new() { BackColor = Color.White, Cursor = Cursors.IBeam };
    private readonly NavigationInput editor;
    private readonly Button[] actions;
    private Bitmap folder;
    private ContextMenuStrip? menu;
    private string location = "", label = "";
    private bool editing, rendering, deferTrail;
    private (int First, int Height, int Width, int Dpi)? shown;
    private int[]? widths;

    internal event Action<string, bool>? Browse;
    internal event Action? CopyPath;

    internal FolderAddress(NavigationInput editor, params Button[] actions)
    {
        this.editor = editor;
        this.actions = actions;
        Dock = DockStyle.Fill;
        Margin = new Padding(4, 0, 0, 0);
        AccessibleName = "路径";
        BackColor = Color.White;
        DoubleBuffered = true;
        folder = NavigationButton.FolderImage(Px(16));
        editor.Dock = DockStyle.None;
        editor.AutoCompleteSource = AutoCompleteSource.FileSystemDirectories;
        editor.AutoCompleteMode = AutoCompleteMode.Suggest;
        editor.Visible = false;
        editor.LostFocus += (_, _) => { if (editing) EndEdit(); };
        trail.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Edit();
            if (e.Button == MouseButtons.Right) ShowOptions(Cursor.Position);
        };
        trail.Resize += (_, _) => Render();
        foreach (var action in actions) action.Dock = DockStyle.None;
        Controls.AddRange([trail, editor]);
        Controls.AddRange(actions);
    }

    internal void ApplyTheme()
    {
        trail.BackColor = editor.BackColor = BackColor = AppTheme.Paper;
        editor.ForeColor = AppTheme.Ink;
        // Changing the palette doesn't change the buttons or their targets.
        foreach (Control item in trail.Controls)
        {
            item.BackColor = AppTheme.Paper;
            item.ForeColor = item.Tag is true ? AppTheme.Muted : AppTheme.Ink;
        }
        Invalidate();
    }

    internal void SetPath(string path, string displayName)
    {
        // Volume labels can arrive after navigation. Only virtual locations
        // use their display name to build the trail or the editable address.
        if (location == path && (label == displayName || Path.IsPathFullyQualified(path)))
        {
            EndEdit();
            return;
        }
        location = path;
        label = displayName;
        crumbs.Clear();
        crumbs.AddRange(Parts(path, displayName));
        shown = null;
        widths = null;
        EndEdit();
        Render();
    }

    internal static IEnumerable<Crumb> Parts(string path, string displayName)
    {
        if (path.Length == 0) yield break;
        if (!Path.IsPathFullyQualified(path))
        {
            yield return new Crumb(displayName, path);
            yield break;
        }
        string root = Path.GetPathRoot(path)!;
        if (!root.StartsWith(@"\\", StringComparison.Ordinal)) yield return new Crumb("此电脑", ExplorerPane.ThisPc);
        string current = root;
        yield return new Crumb(root.TrimEnd('\\'), root);
        foreach (string part in path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            yield return new Crumb(part, current);
        }
    }

    internal void Edit()
    {
        editing = true;
        trail.Hide();
        editor.Show();
        editor.BringToFront();
        PerformLayout();
        editor.Focus();
        editor.SelectAll();
        Invalidate();
    }

    internal void EndEdit()
    {
        editing = false;
        editor.Text = location.StartsWith("::{", StringComparison.Ordinal) ? label : location;
        editor.Hide();
        trail.Show();
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Render();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (actions == null || editor == null || Disposing || IsDisposed) return;
        int right = Width - 1, side = Px(24), height = Math.Max(1, Height - 2);
        for (int i = actions.Length - 1; i >= 0; i--)
        {
            right -= side;
            actions[i].Bounds = new Rectangle(right, 1, side, height);
        }
        trail.Bounds = new Rectangle(1, 1, Math.Max(1, right - 1), height);
        editor.Place(Px(6), right - Px(4), Height);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        shown = null;
        widths = null;
        if (IsHandleCreated) Render();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        menu?.Dispose();
        menu = null;
        using var previous = folder;
        folder = NavigationButton.FolderImage(Px(16));
        shown = null;
        widths = null;
        PerformLayout();
        Render();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, editing ? SystemColors.Highlight :
            NavigationButton.Border, ButtonBorderStyle.Solid);
    }

    private int Px(int value) => (int)Math.Round(value * DeviceDpi / 96d);

    private bool shortcutsEnabled = true;

    internal void ApplyShortcuts(bool enabled)
    {
        if (shortcutsEnabled == enabled) return;
        shortcutsEnabled = enabled;
        shown = null;
        Render();
    }

    internal void DeferTrail(bool defer)
    {
        deferTrail = defer;
        if (!defer) Render();
    }

    private void Render()
    {
        if (deferTrail || rendering || !IsHandleCreated || IsDisposed || Disposing ||
            trail.Width < 2 || trail.Height < 2) return;
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        widths ??= crumbs.Select(c => Math.Clamp(TextRenderer.MeasureText(c.Label, Font,
            Size.Empty, flags).Width + Px(6), Px(16), Px(196))).ToArray();
        int icon = Px(21), arrow = Px(13), overflow = Px(19), space = trail.Width - icon - Px(12);
        int first = 0, total = widths.Sum() + arrow * crumbs.Count;
        while (first + 1 < crumbs.Count && total + (first > 0 ? overflow : 0) > space)
            total -= widths[first++] + arrow;
        // A resize that still fits the same trail must not destroy buttons under the pointer.
        int fitted = Math.Min(total, space - (first > 0 ? overflow : 0));
        var placement = (first, trail.Height, fitted, DeviceDpi);
        if (shown == placement) return;
        rendering = true;
        trail.SuspendLayout();
        try
        {
            while (trail.Controls.Count > 0)
            {
                var old = trail.Controls[0];
                tips.SetToolTip(old, null);
                old.Dispose();
            }
            shown = placement;
            if (crumbs.Count == 0) return;
            int x = 0;
            Button Add(string text, string tip, int width, Action<Button, bool> run, bool arrowButton = false)
            {
                var button = new NavigationButton(text, tip, arrowButton ? 9 : 0)
                {
                    Bounds = new Rectangle(x, 0, width, trail.Height),
                    Tag = arrowButton,
                    ForeColor = arrowButton ? AppTheme.Muted : AppTheme.Ink
                };
                button.Click += (_, _) => run(button, ModifierKeys.HasFlag(Keys.Control));
                button.MouseUp += (_, e) =>
                {
                    if (e.Button == MouseButtons.Middle) run(button, true);
                    if (e.Button == MouseButtons.Right) ShowOptions(Cursor.Position);
                };
                tips.SetToolTip(button, tip);
                trail.Controls.Add(button);
                x += width;
                return button;
            }
            var startIcon = Add("", shortcutsEnabled ? "编辑地址（Ctrl+L）" : "编辑地址", icon, (_, _) => Edit());
            startIcon.Image = folder;
            if (first > 0)
                Add(FluentIcons.ChevronDoubleRight16, "显示上级文件夹", overflow, (b, _) => Parents(b, first), true);
            for (int i = first; i < crumbs.Count; i++)
            {
                var part = crumbs[i];
                int width = Math.Clamp(widths[i], 1, Math.Max(1, trail.Width - x - arrow - Px(12)));
                Add(part.Label, part.Path, width, (_, newTab) => Browse?.Invoke(part.Path, newTab));
                if (part.Path == ExplorerPane.ThisPc || Path.IsPathFullyQualified(part.Path))
                    Add(FluentIcons.ChevronRight12, "展开 " + part.Label, arrow, (b, _) => Children(b, part), true);
            }
        }
        finally { trail.ResumeLayout(); rendering = false; }
    }

    private ContextMenuStrip NewMenu()
    {
        menu?.Dispose();
        return menu = new ContextMenuStrip { ShowItemToolTips = true, Font = Font };
    }

    private void ShowOptions(Point point)
    {
        var popup = NewMenu();
        popup.Items.Add("复制地址", null, (_, _) => CopyPath?.Invoke());
        popup.Items.Add("编辑地址", null, (_, _) => Edit());
        popup.Show(point);
    }

    private ToolStripMenuItem Entry(Crumb part)
    {
        var item = new ToolStripMenuItem(part.Label.Replace("&", "&&"), folder)
        { ToolTipText = part.Path, AccessibleName = part.Label };
        item.Click += (_, _) => Browse?.Invoke(part.Path, ModifierKeys.HasFlag(Keys.Control));
        item.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Middle) return;
            menu?.Close();
            Browse?.Invoke(part.Path, true);
        };
        return item;
    }

    private void Parents(Button anchor, int first)
    {
        var popup = NewMenu();
        for (int i = first - 1; i >= 0; --i) popup.Items.Add(Entry(crumbs[i]));
        popup.Show(anchor, 0, anchor.Height);
    }

    // Enumerate only when the user opens the existing This PC breadcrumb.
    // No volume labels or remote drives are queried while switching tabs.
    internal ContextMenuStrip DriveMenu()
    {
        var popup = NewMenu();
        string? root = Path.GetPathRoot(location);
        try
        {
            foreach (string path in Directory.GetLogicalDrives())
            {
                var item = Entry(new Crumb(path.TrimEnd('\\'), path));
                item.Tag = path;
                item.Checked = string.Equals(root, path, StringComparison.OrdinalIgnoreCase);
                if (item.Checked) item.Image = null;
                popup.Items.Add(item);
            }
        }
        catch (IOException) { popup.Items.Add("无法读取磁盘列表，请重新打开菜单。").Enabled = false; }
        return popup;
    }

    private async void Children(Button anchor, Crumb parent)
    {
        if (parent.Path == ExplorerPane.ThisPc)
        {
            DriveMenu().Show(anchor, 0, anchor.Height);
            return;
        }
        var popup = NewMenu();
        popup.Items.Add("正在读取…").Enabled = false;
        popup.Show(anchor, 0, anchor.Height);
        try
        {
            // Don't let an unavailable share or a directory with many thousands of children block the UI.
            var children = await Task.Run(() => Directory.EnumerateDirectories(parent.Path).Take(151)
                    .Select(d => new Crumb(Path.GetFileName(d), d)).OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase).ToArray());
            if (popup.IsDisposed || !popup.Visible || anchor.IsDisposed || IsDisposed) return;
            popup.SuspendLayout();
            popup.Items.Clear();
            foreach (var child in children.Take(150)) popup.Items.Add(Entry(child));
            if (children.Length > 150) popup.Items.Add(Entry(parent with { Label = "打开此文件夹查看全部" }));
            if (children.Length == 0) popup.Items.Add("没有子文件夹").Enabled = false;
            popup.ResumeLayout();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (!popup.IsDisposed && popup.Visible && popup.Items.Count > 0) popup.Items[0].Text = "无法读取子文件夹，请检查连接和权限。";
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { menu?.Dispose(); tips.Dispose(); folder.Dispose(); }
        base.Dispose(disposing);
    }
}
