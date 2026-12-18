using System.Diagnostics;

namespace YLExplorer;

internal sealed class ToolConfirmation : Form
{
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        AppTheme.StyleDialog(this);
    }

    internal ToolConfirmation(Extensions.Command command, ProcessStartInfo start)
    {
        Text = "运行外部工具";
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9f);
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.White;
        ClientSize = new Size(568, 326);
        MinimumSize = Size;

        var heading = new Label
        {
            Text = $"是否运行「{command.Name}」？", AutoEllipsis = true, UseMnemonic = false,
            Bounds = new Rectangle(16, 16, 536, 24), Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right
        };
        var program = new TextBox
        {
            Text = start.FileName, AccessibleName = "将运行的程序", ReadOnly = true, BackColor = SystemColors.Window,
            Multiline = true, ScrollBars = ScrollBars.Vertical, Bounds = new Rectangle(18, 41, 532, 50),
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right
        };
        var label = new Label
        {
            Text = command.UseSelection ? $"将传给程序的项目（{start.ArgumentList.Count} 个）" : "将传给程序的文件夹",
            Bounds = new Rectangle(16, 104, 520, 22)
        };
        var paths = new TextBox
        {
            AccessibleName = label.Text, ReadOnly = true, BackColor = SystemColors.Window, Multiline = true,
            WordWrap = true, ScrollBars = ScrollBars.Vertical, Lines = start.ArgumentList.ToArray(),
            Bounds = new Rectangle(18, 128, 532, 100),
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom
        };
        var notice = new Label
        {
            Text = "程序会以你的 Windows 权限运行。请核对程序路径，只运行你信任的工具。",
            Bounds = new Rectangle(16, 241, 536, 24), Anchor = AnchorStyles.Left | AnchorStyles.Bottom | AnchorStyles.Right
        };
        var run = new Button { Text = "运行", Bounds = new Rectangle(388, 12, 78, 29), DialogResult = DialogResult.OK,
            Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var cancel = new Button { Text = "取消", Bounds = new Rectangle(474, 12, 76, 29), DialogResult = DialogResult.Cancel,
            Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var footer = new Panel { Dock = DockStyle.Bottom, Size = new Size(ClientSize.Width, 54), BackColor = SystemColors.Control };
        footer.Controls.AddRange([run, cancel]);
        Controls.AddRange([heading, program, label, paths, notice, footer]);
        AcceptButton = CancelButton = cancel;
        ResumeLayout(true);
        ActiveControl = cancel;
    }
}
