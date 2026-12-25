using System.Runtime.InteropServices;
using System.Text;

namespace YLExplorer;

internal sealed class PreviewPane : Panel
{
    private static readonly HashSet<string> TextTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".csv", ".tsv", ".ini", ".toml", ".yaml", ".yml", ".sql", ".json", ".xml",
        ".cs", ".csproj", ".sln", ".slnx", ".cpp", ".hpp", ".c", ".h", ".rs", ".go", ".java", ".kt", ".py",
        ".js", ".jsx", ".ts", ".tsx", ".vue", ".html", ".css", ".scss", ".php", ".rb", ".swift", ".dart",
        ".bat", ".cmd", ".ps1", ".psm1", ".sh", ".lua", ".gitignore", ".editorconfig"
    };
    private static readonly HashSet<string> VisualTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bmp", ".jpg", ".jpeg", ".jfif", ".png", ".webp", ".avif", ".gif", ".ico", ".tif", ".tiff",
        ".heic", ".heif", ".dng", ".cr2", ".nef", ".arw", ".psd", ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".webm"
    };
    private readonly Label title = new() { Dock = DockStyle.Top, Height = 32, TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true, Padding = new Padding(10, 0, 8, 0), BackColor = Color.FromArgb(247,249,252), UseMnemonic = false };
    private readonly Label message = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Color.FromArgb(87,105,128), Padding = new Padding(16), UseMnemonic = false };
    private readonly TextPreview text = new() { Dock = DockStyle.Fill, Visible = false };
    private Panel? surface;
    private DocumentPreview? document;
    private readonly PictureBox picture = new() { Dock = DockStyle.Fill, Visible = false,
        SizeMode = PictureBoxSizeMode.Zoom, Padding = new Padding(8), AccessibleName = "图片预览" };
    private CancellationTokenSource? pending;
    private const int MaxTextBytes = 512 * 1024;
    internal string? CurrentPath { get; private set; }
    internal string DisplayedText => text.Content;
    internal bool HasPicture => picture.Image != null;

    internal void ApplyTheme()
    {
        BackColor = AppTheme.Paper;
        title.BackColor = AppTheme.Surface;
        ForeColor = AppTheme.Ink;
        message.ForeColor = AppTheme.Muted;
        text.ApplyTheme();
    }

    internal PreviewPane()
    {
        BackColor = Color.White;
        ForeColor = Color.FromArgb(36, 54, 76);
        AccessibleName = "预览窗格";
        Controls.AddRange([text, picture, message, title]);
        ClearPreview();
    }

    internal void ApplyDisplayMetrics(int dpi)
    {
        int Px(int value) => (int)Math.Round(value * dpi / 96d);
        title.Height = Px(32);
        title.Padding = new Padding(Px(10), 0, Px(8), 0);
        message.Padding = new Padding(Px(16));
        picture.Padding = new Padding(Px(8));
    }

    internal void ClearPreview()
    {
        pending?.Cancel();
        pending?.Dispose();
        pending = null;
        CurrentPath = null;
        document?.Dispose();
        document = null;
        surface?.Dispose();
        surface = null;
        text.Hide();
        text.ClearText();
        picture.Hide();
        var image = picture.Image;
        picture.Image = null;
        image?.Dispose();
        message.Text = "选择一个文件以预览内容";
        message.Show();
        title.Text = "预览";
    }

    internal async void Display(string? path)
    {
        ClearPreview();
        if (path == null) return;
        CurrentPath = path;
        title.Text = Path.GetFileName(path);
        message.Text = "正在读取文件…";
        pending = new CancellationTokenSource();
        var token = pending.Token;
        try
        {
            await Task.Delay(130, token);
            var result = await Task.Run(() => Read(path, token), token);
            if (token.IsCancellationRequested) { result.Image?.Dispose(); return; }
            if (result.Rtf != null)
            {
                text.Display(result.Rtf);
                text.Show();
                message.Hide();
            }
            else if (result.Image != null)
            {
                picture.Image = result.Image;
                picture.Show();
                message.Hide();
            }
            else if (result.Document)
            {
                // Give each handler a distinct HWND. A late response must never paint over a newer selection.
                var host = new Panel { Dock = DockStyle.Fill, Visible = false, Bounds = message.Bounds };
                var session = new DocumentPreview();
                surface = host;
                document = session;
                Controls.Add(host);
                host.BringToFront();
                host.Resize += (_, _) => session.Resize(host.ClientSize);
                bool opened = await session.ShowAsync(path, host.Handle, host.ClientSize, token);
                if (token.IsCancellationRequested) return;
                if (!opened)
                {
                    ClearPreview();
                    message.Text = "未找到此格式的文档预览程序。可双击文件打开。";
                    return;
                }
                host.Show();
                message.Hide();
            }
            else message.Text = result.Message;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (TimeoutException)
        {
            if (!token.IsCancellationRequested)
            {
                ClearPreview();
                message.Text = "文档预览程序未响应。可重新选择文件再试。";
            }
        }
        catch (DecoderFallbackException)
        {
            if (!token.IsCancellationRequested) message.Text = "无法识别文字编码。请用文本编辑器查看。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidCastException or
            ArgumentException or InvalidOperationException or ExternalException or NotSupportedException)
        {
            if (!token.IsCancellationRequested)
            {
                ClearPreview();
                message.Text = "无法预览此文件。请检查访问权限，或用关联应用打开。";
            }
        }
    }

    private sealed record Result(string? Message = null, string? Rtf = null, Bitmap? Image = null, bool Document = false);

    private static Result Read(string path, CancellationToken token)
    {
        var file = new FileInfo(path);
        if ((file.Attributes & (FileAttributes.Offline | (FileAttributes)0x400000)) != 0)
            return new("文件尚未下载到本机。下载后可查看预览。");
        token.ThrowIfCancellationRequested();
        if (TextTypes.Contains(file.Extension))
        {
            const string large = "仅预览 512 KB 以内的文本。请用编辑器打开此文件。";
            if (file.Length > MaxTextBytes) return new(large);
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(input, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            char[] buffer = new char[Math.Min(input.Length, MaxTextBytes) + 1];
            int count = reader.ReadBlock(buffer, 0, buffer.Length);
            if (count == buffer.Length) return new(large);
            if (count == 0) return new("空文件");
            if (buffer.AsSpan(0, count).Contains('\0')) return new("该文件包含二进制内容，无法作为文本预览。");
            token.ThrowIfCancellationRequested();
            return new(Rtf: TextPreview.Format(new string(buffer, 0, count), !file.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase), token));
        }
        if (DocumentPreview.Supports(file.Extension))
        {
            // Don't pass network locations, reparse points or files with origin metadata to external previewers.
            if (new DriveInfo(file.Directory!.Root.FullName).DriveType != DriveType.Fixed ||
                file.Attributes.HasFlag(FileAttributes.ReparsePoint) || HasOriginMarker(path))
                return new("仅预览本地磁盘上没有外部来源标记的文档。");
            return new(Document: true);
        }
        if (!SupportsThumbnail(file.Extension)) return new("此格式不支持预览。");
        return Thumbnail(path, 1600, token) is { } image ? new(Image: image) : new("此文件没有可用的缩略图。可双击文件打开。");
    }

    internal static bool SupportsThumbnail(string extension) => VisualTypes.Contains(extension);

    internal static Bitmap? Thumbnail(string path, int edge, CancellationToken token)
    {
        // Ask the Shell for actual content only. Never show an application icon as the file preview.
        const uint thumbnailOnly = 8;
        if (CreateImageFactory(path, 0, typeof(IShellItemImageFactory).GUID, out var factory) < 0) return null;
        try
        {
            token.ThrowIfCancellationRequested();
            if (factory.GetImage(new Size(edge, edge), thumbnailOnly, out var handle) < 0 || handle == 0)
                return null;
            try { return Image.FromHbitmap(handle); }
            finally { DeleteObject(handle); }
        }
        finally { Marshal.ReleaseComObject(factory); }
    }

    private static bool HasOriginMarker(string path)
    {
        try
        {
            using var marker = File.OpenHandle(path + ":Zone.Identifier", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return true;
        }
        catch (FileNotFoundException) { return false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) ClearPreview();
        base.Dispose(disposing);
    }

    [DllImport("shell32.dll", EntryPoint = "SHCreateItemFromParsingName", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CreateImageFactory(string name, nint context, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, uint flags, out nint image);
    }
}
