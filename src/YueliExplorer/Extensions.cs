using System.Diagnostics;
using System.Text.Json;

namespace YueliExplorer;

internal static class Extensions
{
    internal sealed record Command(string Name, string Executable);
    internal static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YueliExplorer", "commands");

    internal static (Command[] Commands, int Invalid) Read(string root)
    {
        if (!Directory.Exists(root)) return ([], 0);
        var result = new List<Command>();
        int invalid = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.json").Order().Take(40))
        {
            try
            {
                if (new FileInfo(file).Length > 16 * 1024) { invalid++; continue; }
                using var stream = File.OpenRead(file);
                using var doc = JsonDocument.Parse(stream);
                var obj = doc.RootElement;
                if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty("version", out var version) ||
                    version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int v) || v != 1 ||
                    GetString(obj, "name") is not { Length: > 0 and <= 65 } name || string.IsNullOrWhiteSpace(name) ||
                    GetString(obj, "executable") is not { Length: > 0 } exe ||
                    !Path.IsPathFullyQualified(exe) || !Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                { invalid++; continue; }
                result.Add(new Command(name, Path.GetFullPath(exe)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            { invalid++; }
        }
        return (result.ToArray(), invalid);
    }

    private static string? GetString(JsonElement e, string name) =>
        e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static ProcessStartInfo CreateLaunch(Command command, string folder)
    {
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("请选择磁盘上的文件夹。");
        var info = new ProcessStartInfo(command.Executable) { UseShellExecute = false, WorkingDirectory = folder };
        info.ArgumentList.Add(folder);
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
            var start = CreateLaunch(commands[0], path);
            if (start.UseShellExecute || start.ArgumentList.Count != 1 || start.ArgumentList[0] != path)
                throw new InvalidOperationException("Plugin arguments were not isolated");
        }
        finally { File.Delete(manifest); }
    }
}
