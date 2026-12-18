using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace YLExplorer;

internal sealed class DetailsPane : Panel
{
    private readonly Label title = new()
    {
        Text = "详细信息", Dock = DockStyle.Top, Height = 32, TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(10, 0, 8, 0), BackColor = Color.FromArgb(247, 249, 252)
    };
    private readonly RichTextBox body = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, BackColor = Color.White,
        BorderStyle = BorderStyle.None, AccessibleName = "项目详细信息", ScrollBars = RichTextBoxScrollBars.Vertical
    };
    private readonly Panel inset = new() { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 8) };
    private int version;

    internal void ApplyTheme()
    {
        BackColor = body.BackColor = AppTheme.Paper;
        title.BackColor = AppTheme.Surface;
        ForeColor = body.ForeColor = AppTheme.Ink;
    }

    internal DetailsPane()
    {
        BackColor = Color.White;
        ForeColor = Color.FromArgb(36, 54, 76);
        inset.Controls.Add(body);
        Controls.AddRange([inset, title]);
    }

    internal void ApplyDisplayMetrics(int dpi)
    {
        int Px(int value) => (int)Math.Round(value * dpi / 96d);
        title.Height = Px(32);
        title.Padding = new Padding(Px(10), 0, Px(8), 0);
        inset.Padding = new Padding(Px(14), Px(12), Px(14), Px(8));
    }

    internal void Reset() { ++version; body.Clear(); }

    internal async void Display(ExplorerPane? pane)
    {
        if (pane?.FolderPath == null) return;
        int token = ++version;
        int count = pane.Count(true);
        try
        {
            if (count == 0 && !Path.IsPathFullyQualified(pane.FolderPath))
            { body.Text = pane.DisplayName + "\n\n选择项目以查看详细信息。"; return; }
            if (count > 1024) { body.Text = $"已选中 {count:N0} 个项目"; return; }
            string[] paths = count == 0 ? [pane.FolderPath] : pane.SelectionPaths();
            var result = await Task.Run(() => Describe(paths, () => token != Volatile.Read(ref version)));
            if (!IsDisposed && version == token) body.Text = result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException or
            InvalidOperationException or NotSupportedException or ArgumentException)
        {
            if (!IsDisposed && version == token) body.Text = "无法读取项目详细信息。请检查位置和访问权限。";
        }
    }

    private static string Describe(string[] paths, Func<bool> cancelled)
    {
        if (paths.Length == 1)
        {
            var info = new FileInfo(paths[0]);
            bool directory = (File.GetAttributes(info.FullName) & FileAttributes.Directory) != 0;
            var message = new StringBuilder(info.Name).AppendLine().AppendLine();
            message.AppendLine(directory ? "文件夹" : string.IsNullOrEmpty(info.Extension) ? "文件" : info.Extension.ToUpperInvariant() + " 文件");
            if (!directory) message.AppendLine(ReadableSize(info.Length));
            message.AppendLine().AppendLine("位置").AppendLine(info.DirectoryName ?? info.FullName);
            message.AppendLine().AppendLine("修改时间").AppendLine(info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
            message.AppendLine().AppendLine("创建时间").AppendLine(info.CreationTime.ToString("yyyy-MM-dd HH:mm:ss"));
            if ((info.Attributes & FileAttributes.ReadOnly) != 0) message.AppendLine().AppendLine("只读");
            if ((info.Attributes & FileAttributes.Hidden) != 0) message.AppendLine().AppendLine("隐藏");
            return message.ToString();
        }
        int files = 0;
        long size = 0;
        foreach (var path in paths)
        {
            if (cancelled()) return "";
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0) continue;
            files++;
            size += new FileInfo(path).Length;
        }
        return $"已选中 {paths.Length:N0} 个项目\n\n{files:N0} 个文件\n{paths.Length - files:N0} 个文件夹\n\n" +
            $"文件大小合计\n{ReadableSize(size)}" + (files < paths.Length ? "\n\n未统计子文件夹内的文件。" : "");
    }

    private static string ReadableSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} 字节";
        int index = Math.Min((int)Math.Log(bytes, 1024), 5);
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        return string.Create(CultureInfo.CurrentCulture, $"{bytes / Math.Pow(1024, index):N2} {units[index]}（{bytes:N0} 字节）");
    }
}
