using System.Runtime.InteropServices;

namespace YLExplorer;

// Only the selected location is per-account. The workspace and commands travel together.
internal sealed class ProfileStore(string defaultPath)
{
    internal static readonly ProfileStore User = new(Workspace.DefaultPath);
    internal const string Shortcut = "启动 YL-Explorer.lnk";
    private readonly string pointer = Path.Combine(Path.GetDirectoryName(defaultPath)!, "profile.txt");

    internal bool IsSelected(string workspace) =>
        File.Exists(pointer) && string.Equals(File.ReadAllText(pointer), Path.GetDirectoryName(workspace), StringComparison.OrdinalIgnoreCase);

    internal string Resolve()
    {
        string target;
        try { target = File.ReadAllText(pointer); }
        catch (FileNotFoundException) { return defaultPath; }
        catch (DirectoryNotFoundException) { return defaultPath; }
        return Existing(target);
    }

    internal static string Existing(string folder)
    {
        string path = Path.Combine(LocalFolder(folder), "workspace.json");
        if (!File.Exists(path) && !File.Exists(path + ".bak"))
            throw new IOException($"找不到配置文件，请检查磁盘或文件夹。\n{path}");
        return path;
    }

    internal static string LocalFolder(string folder)
    {
        if (folder.Length < 3 || !char.IsAsciiLetter(folder[0]) || folder[1] != ':' ||
            !Path.IsPathFullyQualified(folder) ||
            new DriveInfo(folder[..2]).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram) ||
            !Directory.Exists(folder))
            throw new IOException("请选择可用的本地文件夹。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    }

    internal void Select(string path)
    {
        string folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(Path.GetDirectoryName(pointer)!);
        string temporary = pointer + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, folder);
            File.Move(temporary, pointer, true);
        }
        finally { File.Delete(temporary); }
    }

    internal string Migrate(string source, string target, Workspace current)
    {
        target = LocalFolder(target);
        if (Path.GetPathRoot(target) == target)
            throw new IOException("请在磁盘中创建一个专用的空文件夹。");
        if (Directory.EnumerateFileSystemEntries(target).Any())
            throw new IOException("目标目录已有内容，请选择空文件夹。已有配置可通过目录里的启动快捷方式打开。");
        string original = Path.GetDirectoryName(source)!;
        string commands = Path.Combine(original, "commands");
        if (string.Equals(target, commands, StringComparison.OrdinalIgnoreCase))
            throw new IOException("请在外部工具目录之外选择空文件夹。");
        string path = Path.Combine(target, "workspace.json");
        string staging = Path.Combine(target, ".yl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            current.Save(Path.Combine(staging, "workspace.json"));
            if (File.Exists(source)) File.Copy(source, Path.Combine(staging, "workspace.json.bak"));
            if (Directory.Exists(commands))
            {
                foreach (string file in Directory.EnumerateFiles(commands))
                {
                    if (!file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                        !file.EndsWith(".json.disabled", StringComparison.OrdinalIgnoreCase)) continue;
                    string tools = Directory.CreateDirectory(Path.Combine(staging, "commands")).FullName;
                    File.Copy(file, Path.Combine(tools, Path.GetFileName(file)));
                }
            }
            CreateShortcut(Path.Combine(staging, Shortcut), target);
            foreach (string file in Directory.GetFiles(staging))
                File.Move(file, Path.Combine(target, Path.GetFileName(file)));
            if (Directory.Exists(Path.Combine(staging, "commands")))
                Directory.Move(Path.Combine(staging, "commands"), Path.Combine(target, "commands"));
        }
        finally { Directory.Delete(staging, true); }
        try { Select(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException("配置已复制，但未能记住新目录，当前仍使用原目录。请检查账户目录的写入权限。", e);
        }
        return path;
    }

    private static void CreateShortcut(string file, string folder)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new IOException("此电脑无法创建 Windows 快捷方式。");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(file);
            try
            {
                link.TargetPath = Environment.ProcessPath!;
                link.Arguments = "--profile \"" + folder + "\"";
                link.Save();
            }
            finally { Marshal.ReleaseComObject(link); }
        }
        finally { Marshal.ReleaseComObject(shell); }
        if (!File.Exists(file)) throw new IOException("未能创建启动快捷方式。");
    }
}
