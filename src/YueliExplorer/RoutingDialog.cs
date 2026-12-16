namespace YueliExplorer;

internal sealed class RoutingDialog : Form
{
    private readonly FolderRouting routing = new();
    private readonly Label detail = new() { Dock = DockStyle.Fill, Padding = new Padding(10) };
    private readonly Button enable = new() { Text = "启用接管", AutoSize = true };
    private readonly Button disable = new() { Text = "恢复原设置", AutoSize = true };

    public RoutingDialog()
    {
        Text = "文件夹接管";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, 180);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 45, FlowDirection = FlowDirection.RightToLeft };
        var close = new Button { Text = "关闭", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([close, disable, enable]);
        CancelButton = close;
        Controls.Add(detail); Controls.Add(buttons);
        enable.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "将更改当前 Windows 用户的文件夹和盘符默认打开方式。\n可以随时恢复。要启用吗？",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                Apply(routing.Enable);
        };
        disable.Click += (_, _) => Apply(routing.Disable);
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        try
        {
            var s = routing.GetStatus();
            enable.Enabled = !s.Recoverable && !s.Conflicting;
            disable.Enabled = s.Recoverable;
            detail.Text = (s.Enabled ? "已启用：文件夹和盘符的默认动作指向月离文件管理器。" :
                s.Recoverable ? "发现旧的或不完整的设置。请先恢复，再重新启用。" :
                s.Conflicting ? "发现同名操作，未覆盖现有设置。" :
                "未启用：继续使用 Windows 当前的默认打开方式。") +
                "\n\nWin+E、任务栏图标和「在资源管理器中显示」不变。\n移动或卸载程序前请先恢复原设置。";
        }
        catch (Exception e) { detail.Text = "读不到接管状态：" + e.Message; enable.Enabled = disable.Enabled = false; }
    }

    private void Apply(Action action)
    {
        try { action(); }
        catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        RefreshStatus();
    }
}
