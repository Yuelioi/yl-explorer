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
    private readonly PictureBox thumbnail = new()
    {
        Dock = DockStyle.Top, Visible = false, SizeMode = PictureBoxSizeMode.Zoom,
        AccessibleName = "文件缩略图", TabStop = false
    };
    // A Shell handler already reading a share cannot be interrupted by the selection token.
    // Bound those calls across windows without putting local selections behind them.
    private static readonly SemaphoreSlim NetworkReads = new(2, 2);
    private CancellationTokenSource? pending;
    private sealed record Report(string Name, List<FileProperties.Field> Fields, Bitmap? Image = null,
        string? NetworkMedia = null);
    private Report? displayed;
    internal string DisplayedText => body.Text;
    internal bool HasThumbnail => thumbnail.Image != null;

    internal void ApplyTheme()
    {
        BackColor = body.BackColor = AppTheme.Paper;
        thumbnail.BackColor = title.BackColor = AppTheme.Surface;
        ForeColor = body.ForeColor = AppTheme.Ink;
        AppTheme.StyleExplorerControl(body);
        if (displayed != null) FormatReport(displayed);
    }

    internal DetailsPane()
    {
        inset.Controls.Add(body);
        body.HandleCreated += (_, _) => AppTheme.StyleExplorerControl(body);
        Controls.AddRange([inset, thumbnail, title]);
        Resize += (_, _) => SizeThumbnail();
        ApplyTheme();
    }

    internal void ApplyDisplayMetrics(int dpi)
    {
        int Px(int value) => (int)Math.Round(value * dpi / 96d);
        title.Height = Px(32);
        title.Padding = new Padding(Px(10), 0, Px(8), 0);
        inset.Padding = new Padding(Px(14), Px(12), Px(14), Px(8));
        thumbnail.Padding = new Padding(Px(10), Px(4), Px(10), Px(10));
        SizeThumbnail();
    }

    private void SizeThumbnail() => thumbnail.Height = Math.Min(LogicalToDeviceUnits(148), ClientSize.Height / 3);

    internal void Reset()
    {
        pending?.Cancel();
        pending = null;
        displayed = null;
        var previous = thumbnail.Image;
        thumbnail.Image = null;
        thumbnail.Hide();
        previous?.Dispose();
        if (body.IsHandleCreated) body.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) Reset();
        base.Dispose(disposing);
    }

    internal async void Display(ExplorerPane? pane)
    {
        if (pane?.FolderPath is not { } folder) return;
        using var request = new CancellationTokenSource();
        pending = request;
        var token = request.Token;
        try
        {
            // Wait for keyboard navigation and drag selection to settle before querying Shell.
            await Task.Delay(120, token);
            if (token.IsCancellationRequested || pane.IsDisposed) return;
            int count = pane.Count(true);
            if (count == 0 && !Path.IsPathFullyQualified(folder))
            { body.Text = pane.DisplayName + "\n\n选择项目以查看详细信息。"; return; }
            if (count > 1024) { body.Text = $"已选中 {count:N0} 个项目"; return; }
            string[] paths = count == 0 ? [folder] : pane.SelectionPaths();
            var result = await Task.Run(() => Describe(paths, token), token);
            if (result.NetworkMedia is { } path)
            {
                if (token.IsCancellationRequested || IsDisposed) return;
                // Keep the basic properties visible while Windows reads the media over SMB.
                var basic = result;
                displayed = basic;
                FormatReport(basic);
                await NetworkReads.WaitAsync(token);
                try { result = await Task.Run(() => ReadContent(path, basic, token), token); }
                finally { NetworkReads.Release(); }
            }
            if (token.IsCancellationRequested || IsDisposed) { result.Image?.Dispose(); return; }
            displayed = result;
            thumbnail.Image = result.Image;
            thumbnail.Visible = result.Image != null;
            FormatReport(result);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException or
            InvalidOperationException or NotSupportedException or ArgumentException)
        {
            if (!IsDisposed && !token.IsCancellationRequested) body.Text = "无法读取项目详细信息。请检查位置和访问权限。";
        }
        finally { if (pending == request) pending = null; }
    }

    private void FormatReport(Report report)
    {
        static string ColorEntry(Color c) => $@"\red{c.R}\green{c.G}\blue{c.B};";
        var rtf = new StringBuilder(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Microsoft YaHei UI;}}{\colortbl ;")
            .Append(ColorEntry(AppTheme.Ink)).Append(ColorEntry(AppTheme.Muted)).Append(ColorEntry(AppTheme.Accent))
            .Append(@"}\f0\cf1\b\fs22 ");
        TextPreview.AppendEscaped(rtf, report.Name);
        string? section = null;
        foreach (var field in report.Fields)
        {
            if (section != field.Section)
            {
                section = field.Section;
                rtf.Append(@"\par\pard\sb120\sa45\cf3\b\fs19 ");
                TextPreview.AppendEscaped(rtf, section);
            }
            rtf.Append(@"\par\pard\sa45\li1260\fi-1260\tx1260\b0\fs18\cf2 ");
            TextPreview.AppendEscaped(rtf, field.Label);
            rtf.Append(@"\tab\cf1 ");
            TextPreview.AppendEscaped(rtf, field.Value);
        }
        body.Rtf = rtf.Append('}').ToString();
        body.Select(0, 0);
        body.ScrollToCaret();
    }

    internal static DriveType ContentDrive(string path)
    {
        // DriveInfo accepts drive letters (including mapped drives), not UNC roots.
        if (!path.StartsWith(@"\\", StringComparison.Ordinal))
            return new DriveInfo(Path.GetPathRoot(path)!).DriveType;
        if (path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return DriveType.Unknown;
        return DriveType.Network;
    }

    internal static bool CanReadContent(DriveType drive, FileAttributes attributes, string extension)
    {
        const FileAttributes recallOnDataAccess = (FileAttributes)0x400000;
        const FileAttributes skip = FileAttributes.Directory | FileAttributes.Offline |
            FileAttributes.ReparsePoint | recallOnDataAccess;
        return (attributes & skip) == 0 && (drive is DriveType.Fixed or DriveType.Removable ||
            drive == DriveType.Network && PreviewPane.SupportsThumbnail(extension));
    }

    private static Report ReadContent(string path, Report basic, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        List<FileProperties.Field> fields = [];
        FileProperties.Read(path, fields, token);
        fields.AddRange(basic.Fields);
        token.ThrowIfCancellationRequested();
        return new(basic.Name, fields, PreviewPane.SupportsThumbnail(Path.GetExtension(path))
            ? PreviewPane.Thumbnail(path, 512, token) : null);
    }

    private static Report Describe(string[] paths, CancellationToken token)
    {
        List<FileProperties.Field> fields = [];
        if (paths.Length == 1)
        {
            var info = new FileInfo(paths[0]);
            // Reuse a single FileInfo query for size, attributes and timestamps over SMB.
            var attributes = info.Attributes;
            if (attributes == (FileAttributes)(-1)) throw new FileNotFoundException();
            bool directory = attributes.HasFlag(FileAttributes.Directory);
            fields.Add(new("常规", "类型", directory ? "文件夹" : info.Extension.Length == 0 ? "文件" :
                info.Extension[1..].ToUpperInvariant() + " 文件"));
            if (!directory) fields.Add(new("常规", "大小", ReadableSize(info.Length)));
            fields.Add(new("常规", "位置", info.DirectoryName ?? info.FullName));
            fields.Add(new("常规", "修改时间", info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")));
            fields.Add(new("常规", "创建时间", info.CreationTime.ToString("yyyy-MM-dd HH:mm:ss")));
            if (attributes.HasFlag(FileAttributes.ReadOnly)) fields.Add(new("常规", "只读", "是"));
            if (attributes.HasFlag(FileAttributes.Hidden)) fields.Add(new("常规", "隐藏", "是"));
            token.ThrowIfCancellationRequested();
            var basic = new Report(info.Name, fields);
            if (directory) return basic;
            var drive = ContentDrive(info.FullName);
            if (!CanReadContent(drive, attributes, info.Extension)) return basic;
            return drive == DriveType.Network ? basic with { NetworkMedia = info.FullName }
                : ReadContent(info.FullName, basic, token);
        }
        int files = 0;
        long size = 0;
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0) continue;
            files++;
            size += new FileInfo(path).Length;
        }
        fields.Add(new("选中项目", "文件", $"{files:N0} 个"));
        fields.Add(new("选中项目", "文件夹", $"{paths.Length - files:N0} 个"));
        fields.Add(new("选中项目", "文件合计", ReadableSize(size)));
        if (files < paths.Length) fields.Add(new("选中项目", "统计范围", "不含子文件夹内的文件"));
        return new($"已选中 {paths.Length:N0} 个项目", fields);
    }

    private static string ReadableSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} 字节";
        int index = Math.Min((int)Math.Log(bytes, 1024), 5);
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        return string.Create(CultureInfo.CurrentCulture, $"{bytes / Math.Pow(1024, index):N2} {units[index]}（{bytes:N0} 字节）");
    }
}
