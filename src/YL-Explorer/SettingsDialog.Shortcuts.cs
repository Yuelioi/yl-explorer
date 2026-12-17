namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private readonly Dictionary<TabAction, Button> bindings = [];

    private void ShortcutsPage()
    {
        Group("点击快捷键即可更改");
        foreach (var pair in KeyMap.Commands.Chunk(2))
        {
            var row = Row(60);
            var tiles = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill };
            tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            row.Controls.Add(tiles);
            foreach (var (action, info) in pair)
            {
                var tile = new Panel { Size = new(row.Width / 2, row.Height), Dock = DockStyle.Fill, Margin = Padding.Empty };
                Caption(tile, info.Label, 14, 0, tile.Width - 164, 60).Anchor = Across;
                var button = ActionButton(tile, "", tile.Width - 150, 13, 136, () => EditBinding(action));
                bindings.Add(action, button);
                tiles.Controls.Add(tile);
            }
        }
        var last = Row(55, 12);
        ActionButton(last, "恢复默认快捷键", last.Width - 156, 11, 138, () =>
        {
            options = options with { Shortcuts = [] };
            RefreshBindings();
        });
        Caption(last, "Ctrl + 逗号 打开设置　　Alt+M 打开工具菜单", 16, 0, last.Width - 184, 55, color: Muted).Anchor = Across;
        RefreshBindings();
    }

    private void RefreshBindings()
    {
        foreach (var (action, button) in bindings)
        {
            button.Text = options.Hint(action);
            button.AccessibleName = KeyMap.Commands[action].Label + " " + button.Text;
        }
    }

    private void EditBinding(TabAction action)
    {
        using var dialog = new Form
        {
            Text = "更改快捷键", FormBorderStyle = FormBorderStyle.FixedDialog, ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(460, 214), KeyPreview = true,
            MinimizeBox = false, MaximizeBox = false, ForeColor = Ink, BackColor = Canvas, Font = Font
        };
        dialog.SuspendLayout();
        dialog.AutoScaleDimensions = new SizeF(96, 96);
        dialog.AutoScaleMode = AutoScaleMode.Dpi;
        Caption(dialog, "请为「" + KeyMap.Commands[action].Label + "」按下新的组合键", 22, 14, 420, 32, bold);
        var sample = Caption(dialog, options.Hint(action), 22, 55, 416, 44, titleFont, Accent);
        sample.BackColor = Color.White;
        sample.TextAlign = ContentAlignment.MiddleCenter;
        var message = Caption(dialog, "使用 Ctrl 或 Alt 搭配字母、Page Up 或 Page Down，可加 Shift。", 22, 100, 416, 50, color: Muted);
        var ok = ActionButton(dialog, "确定", 250, 162, 90, () => dialog.DialogResult = DialogResult.OK, true);
        var cancel = ActionButton(dialog, "取消", 348, 162, 90, () => dialog.DialogResult = DialogResult.Cancel);
        cancel.DialogResult = DialogResult.Cancel;
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        dialog.ResumeLayout(true);
        Keys pending = options.Binding(action);
        dialog.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Escape or Keys.Tab or Keys.ControlKey or Keys.ShiftKey or Keys.Menu ||
                e.KeyData == (Keys.Alt | Keys.F4)) return;
            e.SuppressKeyPress = true;
            var problem = KeyMap.Problem(e.KeyData, action, options);
            ok.Enabled = problem == null;
            message.Text = problem ?? "按 Enter 确定，或继续按键更改。";
            message.ForeColor = problem == null ? Muted : Color.Firebrick;
            sample.Text = problem == null ? KeyMap.Format(e.KeyData) : "请重新按键";
            if (problem == null) pending = e.KeyData;
        };
        if (dialog.ShowDialog(this) != DialogResult.OK || !ok.Enabled) return;
        var shortcuts = new Dictionary<TabAction, Keys>(options.Shortcuts);
        if (KeyMap.Commands[action].Default == pending) shortcuts.Remove(action);
        else shortcuts[action] = pending;
        options = options with { Shortcuts = shortcuts };
        RefreshBindings();
    }
}
