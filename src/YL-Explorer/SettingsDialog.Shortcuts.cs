namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private readonly Dictionary<TabAction, Button> bindings = [];

    private void ShortcutsPage()
    {
        Toggle("启用应用快捷键", options.ShortcutsEnabled, enabled =>
        {
            options = options with { ShortcutsEnabled = enabled };
            RefreshBindings();
        }, "关闭后保留按键设置。Windows 原生操作和 Win+E 不受影响。");
        Group("点击组合键可更改或停用单项");
        foreach (var pair in KeyMap.Commands.Chunk(2))
        {
            var row = Row(50);
            var tiles = new TableLayoutPanel { ColumnCount = 2, RowCount = 1,
                Bounds = new(6, 1, row.Width - 12, row.Height - 2), Anchor = Across };
            tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            row.Controls.Add(tiles);
            foreach (var (action, info) in pair)
            {
                var tile = new Panel { Size = new(tiles.Width / 2, tiles.Height), Dock = DockStyle.Fill, Margin = Padding.Empty };
                Caption(tile, info.Label, 10, 0, tile.Width - 149, tile.Height).Anchor = Across;
                var button = ActionButton(tile, "", tile.Width - 136, 8, 124, () => EditBinding(action));
                bindings.Add(action, button);
                tiles.Controls.Add(tile);
            }
        }
        var last = Row(51, 8);
        ActionButton(last, "恢复默认快捷键", last.Width - 156, 9, 138, () =>
        {
            options = options with { Shortcuts = [] };
            RefreshBindings();
        });
        Caption(last, "恢复默认会重新绑定已停用的单项。", 16, 0, last.Width - 184, 51, color: Muted).Anchor = Across;
        RefreshBindings();
    }

    private void RefreshBindings()
    {
        foreach (var (action, button) in bindings)
        {
            button.Enabled = options.ShortcutsEnabled;
            button.Text = BindingLabel(action);
            button.ForeColor = options.Binding(action) == Keys.None ? Muted : Ink;
            button.AccessibleName = KeyMap.Commands[action].Label + " " + button.Text;
        }
    }

    private string BindingLabel(TabAction action) =>
        options.Binding(action) == Keys.None ? "已停用" : KeyMap.Format(options.Binding(action));

    private void EditBinding(TabAction action)
    {
        using var dialog = new Form
        {
            Text = "更改快捷键", FormBorderStyle = FormBorderStyle.FixedDialog, ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(460, 214), KeyPreview = true,
            MinimizeBox = false, MaximizeBox = false, ForeColor = Ink, BackColor = Canvas, Font = Font
        };
        dialog.HandleCreated += (_, _) => AppTheme.StyleCaption(dialog);
        dialog.SuspendLayout();
        dialog.AutoScaleDimensions = new SizeF(96, 96);
        dialog.AutoScaleMode = AutoScaleMode.Dpi;
        Caption(dialog, "更改「" + KeyMap.Commands[action].Label + "」的快捷键", 22, 14, 420, 32, bold);
        var sample = Caption(dialog, BindingLabel(action), 22, 55, 416, 44, titleFont, Accent);
        sample.BackColor = AppTheme.Paper;
        sample.TextAlign = ContentAlignment.MiddleCenter;
        var message = Caption(dialog, "按下新组合键，或点「停用此项」取消绑定。\n可用 F6、F9 或 Ctrl、Alt 搭配字母、Page Up、Page Down。", 22, 100, 416, 50, color: Muted);
        var ok = ActionButton(dialog, "确定", 250, 162, 90, () => dialog.DialogResult = DialogResult.OK, true);
        var cancel = ActionButton(dialog, "取消", 348, 162, 90, () => dialog.DialogResult = DialogResult.Cancel);
        cancel.DialogResult = DialogResult.Cancel;
        Keys pending = options.Binding(action);
        var disable = ActionButton(dialog, "停用此项", 22, 162, 104, () =>
        {
            pending = Keys.None;
            dialog.DialogResult = DialogResult.OK;
        });
        disable.Enabled = pending != Keys.None;
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        dialog.ResumeLayout(true);
        dialog.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Escape or Keys.Tab or Keys.ControlKey or Keys.ShiftKey or Keys.Menu ||
                e.KeyData == (Keys.Alt | Keys.F4)) return;
            e.SuppressKeyPress = true;
            if (e.KeyData is Keys.Delete or Keys.Back)
            {
                pending = Keys.None;
                sample.Text = "已停用";
                message.Text = "按 Enter 确定，或按下新的组合键。";
                message.ForeColor = Muted;
                ok.Enabled = true;
                return;
            }
            var problem = KeyMap.Problem(e.KeyData, action, options);
            ok.Enabled = problem == null;
            message.Text = problem ?? "按 Enter 确定，或继续按键更改。";
            message.ForeColor = problem == null ? Muted : Color.Firebrick;
            sample.Text = problem == null ? KeyMap.Format(e.KeyData) : "请重新按键";
            if (problem == null) pending = e.KeyData;
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var shortcuts = new Dictionary<TabAction, Keys>(options.Shortcuts);
        if (KeyMap.Commands[action].Default == pending) shortcuts.Remove(action);
        else shortcuts[action] = pending;
        options = options with { Shortcuts = shortcuts };
        RefreshBindings();
    }
}
