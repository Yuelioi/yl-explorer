namespace YLExplorer;

// A command is only a link to a local program. Saving it never executes the program.
internal sealed class ToolEditor : Form
{
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        AppTheme.StyleDialog(this);
    }

    private readonly TextBox program = new() { AccessibleName = "程序路径", PlaceholderText = "选择应用程序（.exe）" };
    private readonly TextBox label = new() { AccessibleName = "工具名称", MaxLength = Extensions.MaxName };
    private readonly RadioButton folder = new() { Text = "当前文件夹", AutoSize = true, Checked = true };
    private readonly RadioButton selection = new() { Text = "选中的文件或文件夹", AutoSize = true };
    private readonly Label message = new() { AutoEllipsis = true, UseMnemonic = false };
    private readonly string root;
    internal string ToolName => label.Text.Trim();

    internal ToolEditor(string directory)
    {
        root = directory;
        Text = "添加外部工具";
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MaximizeBox = MinimizeBox = ShowIcon = false;
        ClientSize = new Size(484, 255);
        BackColor = Color.White;

        void Caption(string text, int y) => Controls.Add(new Label
        {
            Text = text, Location = new Point(18, y), Size = new Size(75, 26), TextAlign = ContentAlignment.MiddleLeft
        });
        Caption("程序", 16);
        Caption("工具名称", 56);
        Caption("传给程序", 96);
        program.SetBounds(98, 18, 282, 25);
        label.SetBounds(98, 58, 366, 25);
        folder.Location = new Point(98, 99);
        selection.Location = new Point(219, 99);
        message.SetBounds(98, 131, 366, 60);
        folder.CheckedChanged += (_, _) => Explain();
        program.TextChanged += (_, _) => Explain();
        program.Validated += (_, _) =>
        {
            if (ToolName.Length == 0 && program.TextLength > 0)
                label.Text = Path.GetFileNameWithoutExtension(program.Text.Trim().Trim('"'));
        };
        label.TextChanged += (_, _) => Explain();
        Explain();

        var browse = new Button { Text = "浏览…", Bounds = new Rectangle(388, 15, 76, 28) };
        var save = new Button { Text = "添加", Bounds = new Rectangle(302, 12, 78, 29) };
        var cancel = new Button { Text = "取消", Bounds = new Rectangle(388, 12, 76, 29), DialogResult = DialogResult.Cancel };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = SystemColors.Control };
        footer.Controls.AddRange([save, cancel]);
        Controls.AddRange([program, browse, label, folder, selection, message, footer]);
        AcceptButton = save;
        CancelButton = cancel;
        browse.Click += (_, _) => Browse();
        save.Click += (_, _) => Save();
        ResumeLayout(true);
    }

    private void Explain()
    {
        message.ForeColor = AppTheme.Muted;
        message.Text = (folder.Checked ? "每次传入当前文件夹的完整路径。" :
            "每个选中项目单独传入一个路径，可一次选择多个。") +
            "\n添加时不会运行程序。每次打开前会请你确认。";
    }

    private void Browse()
    {
        using var choose = new OpenFileDialog
        {
            Title = "选择应用程序", Filter = "应用程序 (*.exe)|*.exe",
            CheckFileExists = true, RestoreDirectory = true
        };
        if (choose.ShowDialog(this) != DialogResult.OK) return;
        string previous = Path.GetFileNameWithoutExtension(program.Text);
        program.Text = choose.FileName;
        if (ToolName.Length == 0 || ToolName == previous) label.Text = Path.GetFileNameWithoutExtension(choose.FileName);
        label.Focus();
        label.SelectAll();
    }

    private void Save()
    {
        try
        {
            Extensions.Add(root, new Extensions.Command(ToolName, program.Text.Trim().Trim('"'), selection.Checked));
            DialogResult = DialogResult.OK;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException)
        {
            message.ForeColor = Color.Firebrick;
            message.Text = e is IOException or UnauthorizedAccessException
                ? "无法保存配置。请检查配置目录的写入权限和同名文件，再试一次。" : e.Message;
        }
    }
}
