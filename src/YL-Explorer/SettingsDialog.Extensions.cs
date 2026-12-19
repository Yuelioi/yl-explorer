namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private readonly ListView tools = new()
    {
        BackColor = AppTheme.Paper, ForeColor = Ink,
        View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
        BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true,
        AccessibleName = "外部工具", Anchor = Stretch
    };
    private Label toolStatus = null!, previewStatus = null!;
    private Button toggleTool = null!;
    private Extensions.Tool? SelectedTool => tools.SelectedItems.Count == 1 ? tools.SelectedItems[0].Tag as Extensions.Tool : null;

    private void ExtensionsPage()
    {
        Group("外部工具");
        var panel = Row(190);
        tools.Columns.AddRange([new() { Text = "工具名称" }, new() { Text = "传入内容" }, new() { Text = "状态" }]);
        AppTheme.StyleDetails(tools);
        tools.SetBounds(12, 12, panel.Width - 24, panel.Height - 24);
        panel.Controls.Add(tools);
        void SizeColumns()
        {
            int width = tools.ClientSize.Width;
            if (width <= 0) return;
            tools.Columns[0].Width = width / 2;
            tools.Columns[1].Width = width * 3 / 10;
            tools.Columns[2].Width = width - tools.Columns[0].Width - tools.Columns[1].Width;
        }
        tools.SizeChanged += (_, _) => SizeColumns();
        SizeColumns();
        toolStatus = Caption(panel, "", 20, 54, panel.Width - 40, 94, color: Muted);
        toolStatus.TextAlign = ContentAlignment.MiddleCenter;
        toolStatus.Anchor = Across;
        toolStatus.BringToFront();

        var actions = Row(56);
        ActionButton(actions, "添加工具…", actions.Width - 118, 11, 100, () =>
        {
            using var editor = new ToolEditor(directory);
            if (editor.ShowDialog(this) == DialogResult.OK) RefreshTools();
        });
        toggleTool = ActionButton(actions, "停用", actions.Width - 212, 11, 84, () =>
        {
            if (SelectedTool is not { } selected) return;
            try { Extensions.Toggle(directory, selected); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            { MessageBox.Show(this, e.Message, "未能更改工具状态", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            RefreshTools();
        });
        tools.SelectedIndexChanged += (_, _) => UpdateToolAction();
        ActionButton(actions, "保存并打开配置目录", actions.Width - 386, 11, 164, () =>
        {
            try
            {
                Directory.CreateDirectory(directory);
                OpenCommands = Commit();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { MessageBox.Show(this, e.Message, "未能打开配置目录", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        });
        Group("Windows 文档预览插件");
        var previews = Row(89);
        previewStatus = Caption(previews, "", 18, 6, previews.Width - 151, 76);
        previewStatus.Anchor = Across;
        ActionButton(previews, "重新检测", previews.Width - 118, 28, 100, RefreshTools);
    }

    private void UpdateToolAction()
    {
        var selected = SelectedTool;
        toggleTool.Enabled = selected != null;
        toggleTool.AccessibleName = toggleTool.Text = selected?.Disabled == true ? "启用" : "停用";
    }

    private void RefreshTools()
    {
        var previous = SelectedTool?.Command;
        tools.Items.Clear();
        UpdateToolAction();
        toolStatus.Visible = true;
        try
        {
            var (commands, invalid) = Extensions.ListTools(directory, true);
            foreach (var tool in commands)
            {
                var command = tool.Command;
                var item = new ListViewItem([command.Name, command.UseSelection ? "选中项目" : "当前文件夹",
                    tool.Disabled ? "已停用" : "已启用"]) { Tag = tool, ToolTipText = command.Executable };
                tools.Items.Add(item);
                if (command == previous)
                {
                    item.Selected = true;
                    item.EnsureVisible();
                }
            }
            toolStatus.Visible = commands.Length == 0;
            toolStatus.Text = invalid > 0 ? "无法读取工具配置。请打开配置目录检查文件。" :
                "还没有外部工具\n添加编辑器等应用后，可从「扩展命令」打开文件或目录。";
            footer.Text = invalid > 0 ? $"已忽略 {invalid} 份无效配置。工具更改立即生效。" : "外部工具的更改立即生效。";
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        { toolStatus.Text = "读取工具列表失败，请检查配置目录的权限。"; }

        string[] formats = [".pdf", ".docx", ".xlsx", ".pptx", ".rtf"];
        var installed = formats.Where(s => DocumentPreview.TryHandler(s, out _)).ToArray();
        static string Format(IEnumerable<string> items) => string.Join("、", items.Select(s => s[1..].ToUpperInvariant()));
        string registered = installed.Length > 0 ? "已注册　" + Format(installed) : "未检测到已注册的预览插件";
        previewStatus.Text = registered + (installed.Length == 0 || installed.Length == formats.Length
            ? "" : "\n未注册　" + Format(formats.Except(installed)));
    }
}
