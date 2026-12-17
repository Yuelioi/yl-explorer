using System.Diagnostics;
using System.Text.Json;

namespace YLExplorer;

internal static class Extensions
{
    internal sealed record Command(string Name, string Executable, bool UseSelection = false);
    internal sealed record Tool(string FileName, Command Command, bool Disabled);
    internal const int MaxName = 65;
    private const int MaxCommands = 40, MaxBytes = 16 * 1024;

    private static bool IsExecutable(string path) => Path.IsPathFullyQualified(path) &&
        Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    internal static (Command[] Commands, int Invalid) Read(string root)
    {
        var (tools, invalid) = ListTools(root);
        return (tools.Select(t => t.Command).ToArray(), invalid);
    }

    internal static (Tool[] Tools, int Invalid) ListTools(string root, bool includeDisabled = false)
    {
        if (!Directory.Exists(root)) return ([], 0);
        var result = new List<Tool>();
        int invalid = 0;
        var files = Directory.EnumerateFiles(root, "*.json").Order().Take(MaxCommands);
        if (includeDisabled)
            files = files.Concat(Directory.EnumerateFiles(root, "*.json.disabled").Order().Take(MaxCommands));
        foreach (var file in files)
        {
            try
            {
                if (new FileInfo(file).Length > MaxBytes) { invalid++; continue; }
                using var stream = File.OpenRead(file);
                using var doc = JsonDocument.Parse(stream);
                var obj = doc.RootElement;
                if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty("version", out var version) ||
                    version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int v) ||
                    !ValidTarget(obj, v) ||
                    GetString(obj, "name") is not { Length: > 0 and <= MaxName } name || string.IsNullOrWhiteSpace(name) ||
                    name.Any(char.IsControl) || GetString(obj, "executable") is not { Length: > 0 } exe || !IsExecutable(exe))
                { invalid++; continue; }
                result.Add(new Tool(Path.GetFileName(file), new Command(name, Path.GetFullPath(exe), v == 2),
                    file.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            { invalid++; }
        }
        return (result.ToArray(), invalid);
    }

    internal static void Toggle(string directory, Tool target)
    {
        var tools = ListTools(directory, true).Tools;
        if (!tools.Contains(target)) throw new IOException("工具配置已更改，请刷新列表后重试。");
        if (target.Disabled && (Directory.EnumerateFiles(directory, "*.json").Take(MaxCommands).Count() >= MaxCommands ||
            tools.Any(t => !t.Disabled && string.Equals(t.Command.Name, target.Command.Name, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("工具已满或存在同名工具，请先检查工具列表。");
        string file = Path.Combine(directory, target.FileName);
        File.Move(file, target.Disabled ? file[..^".disabled".Length] : file + ".disabled");
    }

    private static string? GetString(JsonElement e, string name) =>
        e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool ValidTarget(JsonElement obj, int version) => version switch
    {
        1 => !obj.TryGetProperty("target", out _),
        2 => GetString(obj, "target") == "selection",
        _ => false
    };

    internal static string Add(string root, Command command)
    {
        string name = command.Name.Trim();
        if (name.Length == 0 || name.Length > MaxName || name.Any(char.IsControl) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("请填写工具名称，避免使用文件名不支持的字符。");
        string exe = command.Executable;
        if (!IsExecutable(exe) || !File.Exists(exe))
            throw new ArgumentException("找不到应用程序，请重新选择 .exe 文件。");
        exe = Path.GetFullPath(exe);
        Directory.CreateDirectory(root);
        if (Directory.EnumerateFiles(root, "*.json").Take(MaxCommands).Count() >= MaxCommands)
            throw new InvalidOperationException($"最多可放 {MaxCommands} 个配置文件，请先移出不使用的配置。");
        if (ListTools(root, true).Tools.Any(c => string.Equals(c.Command.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("已有同名工具，请换一个名称。");

        // Selection is a distinct contract. A folder-only reader must never silently
        // pass a directory to a tool configured to receive specific files.
        var json = command.UseSelection
            ? JsonSerializer.SerializeToUtf8Bytes(new { version = 2, name, executable = exe, target = "selection" })
            : JsonSerializer.SerializeToUtf8Bytes(new { version = 1, name, executable = exe });
        if (json.Length > MaxBytes) throw new ArgumentException("程序路径过长，请选择路径较短的程序。");
        string file = Path.Combine(root, "工具 - " + name + ".json");
        string temp = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, json);
            File.Move(temp, file);
        }
        finally { File.Delete(temp); }
        return file;
    }

    internal static ProcessStartInfo CreateLaunch(Command command, string? folder, string[] selection)
    {
        if (!IsExecutable(command.Executable)) throw new ArgumentException("程序路径无效，请检查工具配置。");
        if (command.UseSelection && selection.Length == 0)
            throw new InvalidOperationException("请先选中文件或文件夹。");
        if (!command.UseSelection && (folder == null || !Path.IsPathFullyQualified(folder)))
            throw new ArgumentException("请先打开磁盘上的文件夹。");
        var info = new ProcessStartInfo(command.Executable)
        {
            UseShellExecute = false,
            WorkingDirectory = command.UseSelection ? Path.GetDirectoryName(command.Executable) : folder
        };
        if (!command.UseSelection) info.ArgumentList.Add(folder!);
        else
        {
            foreach (string item in selection)
            {
                if (!Path.IsPathFullyQualified(item)) throw new ArgumentException("请只选择磁盘上的文件或文件夹。");
                info.ArgumentList.Add(item);
            }
        }
        return info;
    }

    internal static void Test(string scratch)
    {
        string manifest = Path.Combine(scratch, "command.json");
        try
        {
            var exe = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            File.WriteAllText(manifest, JsonSerializer.Serialize(new { version = 1, name = "本地测试", executable = exe }));
            var (commands, bad) = Read(scratch);
            // The workspace and backup are in the same fixture, but are not valid commands.
            if (commands.Length != 1 || bad < 1 || commands[0].Executable != exe)
                throw new InvalidOperationException("Plugin manifest validation failed");
            string path = Path.Combine(scratch, "含空格 与中文");
            var start = CreateLaunch(commands[0], path, ["ignored"]);
            if (start.UseShellExecute || start.ArgumentList.Count != 1 || start.ArgumentList[0] != path)
                throw new InvalidOperationException("Plugin arguments were not isolated");
            var tools = Path.Combine(scratch, "tools");
            var selectionTool = new Command("检查所选项目", exe, true);
            var selectionFile = Add(tools, selectionTool);
            var folderFile = Add(tools, commands[0]);
            var invalid = Path.Combine(tools, "invalid.json");
            File.WriteAllText(invalid, JsonSerializer.Serialize(new { version = 2, name = "错误参数", executable = exe, target = "unknown" }));
            var saved = Read(tools);
            if (saved.Commands.Length != 2 || saved.Invalid != 1 ||
                !saved.Commands.Contains(commands[0]) || !saved.Commands.Contains(selectionTool))
                throw new InvalidOperationException("Extension inputs were not preserved");
            string[] selected = [Path.Combine(path, "A & B.txt"), Path.Combine(path, "项目 %1.txt")];
            var open = CreateLaunch(selectionTool, null, selected);
            if (open.UseShellExecute || !open.ArgumentList.SequenceEqual(selected))
                throw new InvalidOperationException("Selection arguments were joined or rewritten");
            bool refused = false;
            try { CreateLaunch(selectionTool, scratch, []); }
            catch (InvalidOperationException) { refused = true; }
            if (!refused) throw new InvalidOperationException("Empty selection passed a folder");
            refused = false;
            try { Add(tools, selectionTool with { UseSelection = false }); }
            catch (InvalidOperationException) { refused = true; }
            if (!refused) throw new InvalidOperationException("Duplicate replaced a command");
            if (!Read(tools).Commands.Contains(selectionTool)) throw new InvalidOperationException("Original tool was modified");
            var original = File.ReadAllBytes(selectionFile);
            Toggle(tools, ListTools(tools).Tools.Single(t => t.Command == selectionTool));
            if (Read(tools).Commands.Contains(selectionTool)) throw new InvalidOperationException("Disabled command stayed active");
            Toggle(tools, ListTools(tools, true).Tools.Single(t => t.Disabled));
            if (!Read(tools).Commands.Contains(selectionTool) || !original.SequenceEqual(File.ReadAllBytes(selectionFile)))
                throw new InvalidOperationException("Extension configuration changed after toggling");
            File.Delete(invalid);
            File.Delete(selectionFile);
            File.Delete(folderFile);
            Directory.Delete(tools);
        }
        finally { File.Delete(manifest); }
    }
}
