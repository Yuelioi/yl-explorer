namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private sealed record IntegrationRow(SettingSwitch Switch, string Detail, Label Title, Label Hint, Button Action);
    private readonly Dictionary<Integration, IntegrationRow> entries = [];

    private void IntegrationPage(Action<bool> saveQuicker)
    {
        void Add(Integration kind, string title, string detail)
        {
            var check = SwitchRow(title, detail);
            // Windows owns the state. Only a user click may write it, never a refresh.
            check.AutoCheck = false;
            check.Click += (_, _) => ChangeIntegration(kind, title);
            var row = check.Parent!;
            var heading = Caption(row, title, 18, 11, row.Width - 140, 23);
            var hint = Caption(row, "", 18, 35, row.Width - 140, 22, color: Muted);
            heading.Anchor = hint.Anchor = Across;
            var action = ActionButton(row, "", row.Width - 106, 18, 88, () => ChangeIntegration(kind, title));
            entries.Add(kind, new(check, detail, heading, hint, action));
        }

        Group("当前 Windows 账户");
        Add(Integration.WinE, "用 Win+E 启动月离文件管理器", "点击任务栏的资源管理器图标也可能启动本应用。");
        Add(Integration.Folders, "接管系统文件夹和磁盘", "从桌面等位置双击打开时，优先使用已有窗口。应用内双击始终在当前标签打开。");
        Toggle("增强文件夹接管", options.EnhancedFolderRouting,
            value => options = options with { EnhancedFolderRouting = value },
            "运行时接收文件定位请求。成功定位单个本地文件后，关闭新开的资源管理器窗口。");
        Add(Integration.Menu, "添加右键菜单", "在文件夹、磁盘和空白处添加「用月离文件管理器打开」。");
        Add(Integration.SignIn, "登录时启动", "登录 Windows 后自动启动月离文件管理器。");
        Caption(stack, "移动或删除便携版前，请先关闭已开启的 Windows 集成。", Gap, y + 6, Body - 2 * Gap, 35, color: Muted).Anchor = Across;
        y += 41;
        Group("Quicker");
        var quicker = SwitchRow("允许 Quicker 访问文件窗口",
            "立即生效。同一账户的本地程序可读取和切换目录、查看和更改选区。");
        quicker.AutoCheck = false;
        quicker.Checked = options.QuickerEnabled;
        quicker.Click += (_, _) =>
        {
            bool enabled = !quicker.Checked;
            try { saveQuicker(enabled); }
            catch (Exception e) when (IntegrationError(e) || e is System.Runtime.InteropServices.ExternalException)
            {
                var status = quicker.Checked ? "关闭失败，仍允许访问文件窗口。" : "开启失败，仍禁止访问文件窗口。";
                MessageBox.Show(this, status + "请检查配置目录的写入权限和磁盘空间后重试。\n" + e.Message,
                    "Quicker 授权未更改", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            options = options with { QuickerEnabled = enabled };
            quicker.Checked = enabled;
        };
        var help = Row(88);
        Caption(help, "将下方路径复制到 Quicker 的「接入其他资源管理器」中，点击「测试连接」。",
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
        foreach (var (kind, (check, detail, title, hint, action)) in entries)
        {
            FolderRouting.Status? status = null;
            string? error = null;
            try
            {
                status = integration.Status(kind);
            }
            catch (Exception e) when (IntegrationError(e))
            {
                error = e.Message;
            }
            check.Tag = status;
            bool needsAction = status == null || status.NeedsRepair;
            check.Visible = !needsAction;
            check.Enabled = status is { Conflicting: false };
            check.Checked = status?.Enabled == true;
            title.Visible = hint.Visible = action.Visible = needsAction;
            action.Text = status == null ? "重试" : status.Conflicting ? "清理" : "修复";
            action.AccessibleName = action.Text + " · " + check.Text;
            hint.Text = check.Detail = check.AccessibleDescription = status switch
            {
                null => "无法读取设置，请检查权限和配置记录后重试。",
                { NeedsRepair: true, Conflicting: true } => "打开方式已更改。清理残留设置会保留其他应用的更改。",
                { Conflicting: true } => "系统不支持或已有其他设置。请先检查 Windows 或其他应用的设置。",
                { NeedsRepair: true } => "程序已移动或设置不完整。修复后将使用当前程序。",
                _ => detail
            };
            tips.SetToolTip(action, error ?? status?.Program);
            tips.SetToolTip(check, status?.Program);
            check.Invalidate();
        }
    }

    private static bool IntegrationError(Exception e) => e is System.Security.SecurityException or IOException or
        InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or
        System.Text.Json.JsonException;

    private void ChangeIntegration(Integration kind, string title)
    {
        try
        {
            if (entries[kind].Switch.Tag is not FolderRouting.Status shown ||
                integration.Status(kind) != shown) return;
            if (shown.Enabled)
            {
                integration.Apply(kind, shown);
                return;
            }
            if (shown.NeedsRepair)
            {
                string message = shown.Conflicting
                    ? "只清理 YL-Explorer 留下的设置，保留其他应用的更改。要继续吗？"
                    : $"将使用以下程序重新启用此项。要继续吗？\n\n{Application.ExecutablePath}";
                if (MessageBox.Show(this, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes) integration.Apply(kind, shown);
                return;
            }
            if (shown.Conflicting) return;
            string prompt = kind switch
            {
                Integration.WinE => "按 Win+E 时，月离文件管理器会打开「常规」中设置的起始位置，无需提前启动。\n点击任务栏的资源管理器图标也可能启动本应用。",
                Integration.Folders => "从桌面等位置双击文件夹或磁盘时，默认用月离文件管理器打开。已有窗口时使用当前标签，启用目录复用后会优先切换到已打开的目录。此设置不影响应用内双击。",
                Integration.Menu => "将为文件夹、磁盘和文件夹背景添加「用月离文件管理器打开」。不会改变默认打开方式。",
                _ => "下次登录 Windows 时，将自动启动这个位置的月离文件管理器。"
            };
            if (MessageBox.Show(this, prompt + "\n\n仅对当前账户生效。可在本页恢复。要启用吗？", title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                integration.Apply(kind, shown);
        }
        catch (Exception e) when (IntegrationError(e))
        {
            MessageBox.Show(this, e.Message + "\n请检查权限和现有打开方式后重试。", "未能更改系统设置",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { RefreshIntegration(); }
    }
}
