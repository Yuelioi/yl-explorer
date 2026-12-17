using System.IO.Compression;
using System.Runtime.InteropServices;

namespace YLExplorer;

internal static class ArchiveJob
{
    internal static async Task Create(string[] sources, string output, CancellationToken token)
    {
        string target = Path.GetFullPath(output);
        string folder = Path.GetDirectoryName(target)!;
        string staging = Path.Combine(folder, ".yl-explorer-" + Guid.NewGuid().ToString("N") + ".tmp");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in sources)
        {
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
            if (name.Length == 0) throw new IOException("请直接选择要压缩的文件或文件夹。");
            if (!names.Add(name)) throw new IOException("有多个项目同名，请分开压缩。");
            if (target.StartsWith(Path.TrimEndingDirectorySeparator(path) + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("请将压缩文件保存到所选文件夹之外。");
        }
        if (File.Exists(target)) throw new IOException("已存在同名文件，请换一个名称。");
        var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            await using (stream)
            await using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var pending = new Stack<(string path, string name)>();
                foreach (var path in sources) pending.Push((path, Path.GetFileName(Path.TrimEndingDirectorySeparator(path))));
                while (pending.TryPop(out var item))
                {
                    token.ThrowIfCancellationRequested();
                    var attr = File.GetAttributes(item.path);
                    if (attr.HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("所选内容包含链接或重解析点。请单独选择本地文件。");
                    if (attr.HasFlag(FileAttributes.Directory))
                    {
                        zip.CreateEntry(item.name + "/");
                        foreach (var child in Directory.EnumerateFileSystemEntries(item.path))
                        {
                            token.ThrowIfCancellationRequested();
                            pending.Push((child, item.name + "/" + Path.GetFileName(child)));
                        }
                        continue;
                    }
                    await using var input = File.OpenRead(item.path);
                    var entry = zip.CreateEntry(item.name, CompressionLevel.Optimal);
                    var modified = File.GetLastWriteTime(item.path);
                    if (modified.Year is >= 1980 and <= 2107) entry.LastWriteTime = modified;
                    await using var dest = await entry.OpenAsync(token);
                    await input.CopyToAsync(dest, token);
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(staging, target);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }

    internal static async Task Extract(string source, string output, CancellationToken token)
    {
        var target = Path.GetFullPath(output);
        if (File.Exists(target) || Directory.Exists(target)) throw new IOException("目标已经存在，请选择其他位置。");
        string staging = Path.Combine(Path.GetDirectoryName(target)!, ".yl-explorer-" + Guid.NewGuid().ToString("N"));
        // Retain the source's web-origin mark before publishing any extracted files.
        byte[]? zone;
        try
        {
            using var marker = File.OpenRead(source + ":Zone.Identifier");
            if (marker.Length > 65536) throw new IOException("无法保留压缩包的来源标记。");
            zone = new byte[marker.Length];
            await marker.ReadExactlyAsync(zone, token);
        }
        catch (FileNotFoundException) { zone = null; }
        using var archive = ZipFile.OpenRead(source);
        if (!CreateDirectoryW(staging, 0)) throw new IOException("无法创建解压目录，请检查文件夹权限。");
        try
        {
            foreach (var entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                string name = entry.FullName.Replace('/', '\\');
                string[] parts = name.TrimEnd('\\').Split('\\');
                if (parts.Any(p => string.IsNullOrWhiteSpace(p) || p.EndsWith('.') || p.EndsWith(' ') ||
                    p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) || Path.IsPathRooted(name))
                    throw new InvalidDataException("压缩包包含无效的项目路径。");
                string path = Path.GetFullPath(name, staging);
                if (!path.StartsWith(staging + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("压缩包包含指向目标目录之外的路径。");
                if (name.EndsWith('\\'))
                {
                    Directory.CreateDirectory(path);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await using (var input = await entry.OpenAsync(token))
                    await input.CopyToAsync(stream, token);
                if (zone != null) await File.WriteAllBytesAsync(path + ":Zone.Identifier", zone, token);
                File.SetLastWriteTime(path, entry.LastWriteTime.LocalDateTime);
            }
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, target);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateDirectoryW(string directory, nint securityAttributes);
}

internal sealed partial class ExplorerWindow
{
    private void RunArchive(string[] paths, bool extract)
    {
        if (paths.Length == 0) return;
        string output;
        if (extract)
        {
            if (paths.Length != 1 || !paths[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请只选择一个 ZIP 文件。");
            using var picker = new FolderBrowserDialog
            {
                Description = "选择解压位置，将在其中新建文件夹", UseDescriptionForTitle = true,
                InitialDirectory = Path.GetDirectoryName(paths[0])!
            };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            string name = Path.GetFileNameWithoutExtension(paths[0]).TrimEnd(' ', '.');
            if (name.Length == 0) name = "解压文件";
            output = Path.Combine(picker.SelectedPath, name);
            for (int i = 2; Directory.Exists(output) || File.Exists(output); ++i)
                output = Path.Combine(picker.SelectedPath, name + $" ({i})");
        }
        else
        {
            using var picker = new SaveFileDialog
            {
                Title = "新建 ZIP 压缩文件", DefaultExt = "zip", Filter = "ZIP 压缩文件|*.zip",
                InitialDirectory = Path.GetDirectoryName(paths[0]), OverwritePrompt = false,
                FileName = paths.Length == 1 ? Path.GetFileNameWithoutExtension(paths[0]) + ".zip" : "压缩文件.zip"
            };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            output = picker.FileName;
        }

        if (ShowArchiveProgress(output, extract, token => extract
            ? ArchiveJob.Extract(paths[0], output, token)
            : ArchiveJob.Create(paths, output, token))) RevealFile(output, false);
    }

    private bool ShowArchiveProgress(string output, bool extract, Func<CancellationToken, Task> perform)
    {
        using var cancel = new CancellationTokenSource();
        using var job = new Form
        {
            Text = extract ? "正在解压…" : "正在压缩…", FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(460, 120),
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = Font
        };
        job.SuspendLayout();
        job.AutoScaleDimensions = new SizeF(96, 96);
        job.AutoScaleMode = AutoScaleMode.Dpi;
        var stop = new Button { Text = "取消", Bounds = new Rectangle(360, 78, 84, 29) };
        job.Controls.AddRange([
            new Label { Text = output, UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(16, 14, 428, 24) },
            new ProgressBar { Style = ProgressBarStyle.Marquee, Bounds = new Rectangle(16, 43, 428, 18) }, stop
        ]);
        job.CancelButton = stop;
        job.ResumeLayout(true);
        bool done = false, success = false;
        void Cancel() { cancel.Cancel(); stop.Enabled = false; job.Text = "正在取消…"; }
        stop.Click += (_, _) => Cancel();
        job.FormClosing += (_, e) => { if (!done) { e.Cancel = true; Cancel(); } };
        job.Shown += async (_, _) =>
        {
            try
            {
                await Task.Run(() => perform(cancel.Token));
                success = true;
            }
            catch (OperationCanceledException) { status.Text = "已取消。"; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
                ArgumentException or NotSupportedException)
            { status.Text = (extract ? "解压失败，" : "压缩失败，") + e.Message; }
            finally { done = true; job.Close(); }
        };
        job.ShowDialog(this);
        return success;
    }
}
