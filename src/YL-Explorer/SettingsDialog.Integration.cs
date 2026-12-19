namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private readonly Dictionary<Integration, (Label State, Button Change)> entries = [];

    private void IntegrationPage()
    {
        void Add(Integration kind, string title, string detail)
        {
            var row = Row(81);
            Caption(row, title, 18, 8, 242, 26, bold);
            var state = Caption(row, "", 263, 8, row.Width - 400, 26, color: Muted);
            state.Anchor = Across;
            Caption(row, detail, 18, 32, row.Width - 160, 43, color: Muted).Anchor = Across;
            var change = ActionButton(row, "", row.Width - 126, 24, 108, () => ChangeIntegration(kind, title));
            entries.Add(kind, (state, change));
        }

        Group("当前 Windows 账户");
        Add(Integration.WinE, "用 Win+E 启动月离文件管理器", "点击任务栏的资源管理器图标也可能启动本应用。");
        Add(Integration.Folders, "接管系统文件夹和磁盘", "从桌面等位置双击打开时，优先使用已有窗口。应用内双击始终在当前标签打开。");
        Add(Integration.Menu, "添加右键菜单", "在文件夹、磁盘和空白处添加「用月离文件管理器打开」。");
        Add(Integration.SignIn, "登录时启动", "登录 Windows 后自动启动月离文件管理器。");
        Caption(stack, "移动或删除便携版前，请先恢复这里已启用的设置。", Gap, y + 6, Body - 2 * Gap, 35, color: Muted).Anchor = Across;
        y += 41;
        Group("Quicker");
        Toggle("允许 Quicker 访问文件窗口", options.QuickerEnabled,
            value => options = options with { QuickerEnabled = value },
            "开启后，同一账户的本地程序可读取目录和选中项、切换目录并更改选区。");
        var help = Row(88);
        Caption(help, "在 Quicker 设置中打开「接入其他资源管理器」，添加下方程序并测试连接。",
            18, 2, help.Width - 36, 40, color: Muted).Anchor = Across;
        var path = new TextBox { ReadOnly = true, Text = Application.ExecutablePath, AccessibleName = "程序路径",
            BackColor = AppTheme.Paper, ForeColor = AppTheme.Ink, BorderStyle = BorderStyle.None,
            Bounds = new(22, 50, help.Width - 154, 25), Anchor = Across };
        help.Controls.Add(path);
        ActionButton(help, "复制路径", help.Width - 114, 42, 96, () =>
        {
            try { Clipboard.SetText(path.Text); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, "剪贴板正忙，请稍后重试。", "未能复制路径", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        });
    }

    private void RefreshIntegration()
    {
        foreach (var (kind, (state, button)) in entries)
        {
            try
            {
                var status = integration.Status(kind);
                state.Text = status.Enabled ? "已启用" : status.Recoverable ? "设置已变化" :
                    status.Conflicting ? "已有设置或不支持" : "未启用";
                state.ForeColor = !status.Enabled ? Muted : AppTheme.Dark ? Color.FromArgb(111, 218, 175) : Color.FromArgb(4, 116, 84);
                button.Text = status.Recoverable ? "恢复原设置" : "启用…";
                button.Enabled = !status.Conflicting;
                button.Tag = status.Recoverable;
                button.AccessibleName = kind switch
                {
                    Integration.WinE => "Win+E " + button.Text,
                    Integration.Folders => "文件夹和磁盘 " + button.Text,
                    Integration.Menu => "右键菜单 " + button.Text,
                    _ => "登录时启动 " + button.Text
                };
                tips.SetToolTip(button, status.Conflicting ? "为保留现有设置，无法启用。请先检查其他文件管理器的设置。" : null);
            }
            catch (Exception e) when (IntegrationError(e))
            {
                state.Text = "无法读取";
                state.ForeColor = Color.Firebrick;
                button.Text = "重新检查";
                button.Enabled = true;
                button.Tag = null;
                tips.SetToolTip(state, e.Message);
            }
        }
    }

    private static bool IntegrationError(Exception e) => e is System.Security.SecurityException or IOException or
        InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or
        System.Text.Json.JsonException;

    private void ChangeIntegration(Integration kind, string title)
    {
        try
        {
            if (entries[kind].Change.Tag is not bool restore) return;
            if (restore)
            {
                integration.Disable(kind);
                return;
            }
            string prompt = kind switch
            {
                Integration.WinE => "按 Win+E 时，月离文件管理器会打开「常规」中设置的起始位置，无需提前启动。\n点击任务栏的资源管理器图标也可能启动本应用。",
                Integration.Folders => "从桌面等位置双击文件夹或磁盘时，默认用月离文件管理器打开。已有窗口时使用当前标签，启用目录复用后会优先切换到已打开的目录。此设置不影响应用内双击。",
                Integration.Menu => "将为文件夹、磁盘和文件夹背景添加「用月离文件管理器打开」。不会改变默认打开方式。",
                _ => "下次登录 Windows 时，将自动启动这个位置的月离文件管理器。"
            };
            if (MessageBox.Show(this, prompt + "\n\n仅对当前账户生效。可在本页恢复。要启用吗？", title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                integration.Enable(kind);
        }
        catch (Exception e) when (IntegrationError(e))
        {
            MessageBox.Show(this, e.Message + "\n请检查权限和现有打开方式后重试。", "未能更改系统设置",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { RefreshIntegration(); }
    }
}
