using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace YLExplorer;

internal sealed class FolderRouting(string classesRoot = @"Software\Classes",
    string stateKey = @"Software\Yueli\YL-Explorer\FolderRouting", string? executable = null, bool test = false)
{
    private static readonly string[] Classes = ["Directory", "Drive"];
    private const string Verb = "YL-Explorer.OpenFolder", Label = "Open in YL-Explorer";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private const string Arguments = " --shell-folder \"%1\\.\"";
    private string ProgramPath => executable ?? Application.ExecutablePath;
    private string Command => $"\"{ProgramPath}\"" + Arguments;

    private sealed record Value(bool Present, string? Kind, string? Data);
    private sealed record Entry(string Class, bool ClassExisted, bool ShellExisted, Value Default);
    private sealed record Journal(int Version, string Command, Entry[] Entries);
    internal sealed record Status(bool Enabled, bool Recoverable, bool Conflicting, string? Program = null)
    {
        internal bool NeedsRepair => Recoverable && !Enabled;
    }

    internal Status GetStatus() => Locked(GetStatusCore);
    private Status GetStatusCore()
    {
        var saved = ReadJournal();
        if (saved == null)
            return new(false, false, Classes.Any(c => Exists(Handler(c)) || Equal(Read(Shell(c)), Verb)));

        string target = saved.Command[1..^(Arguments.Length + 1)];
        bool intact = true, replaced = false;
        foreach (string c in Classes)
        {
            Inspect(Read(Shell(c)), Verb);
            Inspect(Read(Handler(c) + @"\command"), saved.Command);
        }
        return new(intact && ((test && saved.Command == Command) || File.Exists(target)), true, replaced, target);

        void Inspect(Value value, string expected)
        {
            if (Equal(value, expected)) return;
            intact = false;
            if (value.Present) replaced = true;
        }
    }

    internal void Enable() => Locked(() =>
    {
        var current = GetStatusCore();
        if (current.Enabled) return true;
        if (current.Recoverable) throw new InvalidOperationException("旧的接管设置未清理，请先恢复。");
        if (current.Conflicting) throw new InvalidOperationException("发现同名文件夹操作，未覆盖现有设置。");
        if (!test && !File.Exists(executable ?? Application.ExecutablePath))
            throw new InvalidOperationException("找不到程序文件，未改变系统设置。");

        var entries = Classes.Select(c =>
        {
            var before = Read(Shell(c));
            if (before.Present && (before.Data is null || before.Kind is not ("String" or "ExpandString")))
                throw new InvalidOperationException("发现不支持的系统默认值，未改变设置。");
            return new Entry(c, Exists(ClassKey(c)), Exists(Shell(c)), before);
        }).ToArray();
        var journal = new Journal(1, Command, entries);
        Write(stateKey, "Journal", JsonSerializer.Serialize(journal), RegistryValueKind.String);
        using (var key = Registry.CurrentUser.OpenSubKey(stateKey, writable: true)) key?.Flush();
        try
        {
            foreach (var c in Classes)
            {
                Write(Handler(c), "", Label, RegistryValueKind.String);
                Write(Handler(c) + @"\command", "", Command, RegistryValueKind.String);
                Write(Shell(c), "", Verb, RegistryValueKind.String);
            }
            if (!GetStatusCore().Enabled) throw new IOException("未能验证文件夹接管设置。");
            Notify();
        }
        catch { DisableCore(); throw; }
        return true;
    });

    internal void Disable() => Locked(() => { DisableCore(); return true; });
    internal void DisableIfCurrent() => Locked(() =>
    {
        if (string.Equals(ReadJournal()?.Command, Command, StringComparison.OrdinalIgnoreCase)) DisableCore();
        return true;
    });
    private void DisableCore()
    {
        var journal = ReadJournal();
        if (journal is null) return;
        foreach (var entry in journal.Entries)
        {
            string c = entry.Class;
            // Only restore defaults still owned by us. Don't clobber later changes.
            if (Equal(Read(Shell(c)), Verb))
            {
                if (entry.Default.Present)
                    Write(Shell(c), "", entry.Default.Data!, Enum.Parse<RegistryValueKind>(entry.Default.Kind!));
                else DeleteValue(Shell(c), "");
            }
            var commandKey = Handler(c) + @"\command";
            if (Equal(Read(commandKey), journal.Command)) DeleteValue(commandKey, "");
            DeleteEmpty(commandKey);
            if (Equal(Read(Handler(c)), Label)) DeleteValue(Handler(c), "");
            DeleteEmpty(Handler(c));
            if (!entry.ShellExisted) DeleteEmpty(Shell(c));
            if (!entry.ClassExisted) DeleteEmpty(ClassKey(c));
        }
        Notify();
        DeleteValue(stateKey, "Journal");
        DeleteEmpty(stateKey);
    }

    private string ClassKey(string c) => classesRoot + "\\" + c;
    private string Shell(string c) => ClassKey(c) + @"\shell";
    private string Handler(string c) => Shell(c) + "\\" + Verb;
    private static bool Equal(Value value, string expected) => value is { Present: true, Kind: "String" } && value.Data == expected;

    private Journal? ReadJournal()
    {
        var raw = Read(stateKey, "Journal");
        if (!raw.Present) return null;
        var j = raw.Kind == "String" && raw.Data is not null ? JsonSerializer.Deserialize<Journal>(raw.Data, JsonOptions) : null;
        if (j is not {Version: 1, Entries.Length: 2} ||
            !j.Entries.Select(e => e?.Class).SequenceEqual(Classes) ||
            j.Command is null || j.Command.Length <= Arguments.Length + 2 || !j.Command.StartsWith('"') ||
            !j.Command.EndsWith("\"" + Arguments, StringComparison.Ordinal) ||
            !ShellIntegration.ValidTarget(j.Command[1..^(Arguments.Length + 1)]) ||
            j.Entries.Any(e => e.Default is null ||
                (e.Default.Present && (e.Default.Kind is not ("String" or "ExpandString") || e.Default.Data is null))))
            throw new InvalidDataException("接管备份无效，未覆盖现有设置。");
        return j;
    }

    private static Value Read(string path, string name = "")
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        if (key is null || !key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
            return new Value(false, null, null);
        return new Value(true, key.GetValueKind(name).ToString(),
            key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
    }

    private static bool Exists(string path) { using var key = Registry.CurrentUser.OpenSubKey(path); return key is not null; }
    private static void Write(string path, string name, string data, RegistryValueKind kind)
    { using var key = Registry.CurrentUser.CreateSubKey(path); key.SetValue(name, data, kind); }
    private static void DeleteValue(string path, string name)
    { using var key = Registry.CurrentUser.OpenSubKey(path, writable: true); key?.DeleteValue(name, false); }
    private static void DeleteEmpty(string path)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(path))
            if (key is null || key.ValueCount != 0 || key.SubKeyCount != 0) return;
        Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
    }

    internal static T Locked<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, @"Local\YL-Explorer.FolderRouting");
        bool acquired = false;
        try
        {
            try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(4)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("另一个接管命令还在运行，请稍后重试。");
            return action();
        }
        finally { if (acquired) mutex.ReleaseMutex(); }
    }

    private void Notify() { if (!test) SHChangeNotify(0x08000000, 0, 0, 0); }
    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int ev, uint flags, nint first, nint second);

    internal static void TestScratch()
    {
        string scratch = @"Software\YL-Explorer.RoutingTest." + Guid.NewGuid().ToString("N");
        var c = new FolderRouting(scratch + @"\Classes", scratch + @"\State", @"C:\路径 示例\YL-Explorer.exe", true);
        try
        {
            Write(c.Shell("Directory"), "", "%YL_EXPLORER_OLD%", RegistryValueKind.ExpandString);
            Write(c.Shell("Directory"), "Other", "keep", RegistryValueKind.String);
            c.Enable(); c.Enable();
            if (!c.GetStatus().Enabled || !Equal(Read(c.Handler("Drive") + @"\command"), c.Command))
                throw new InvalidOperationException("Folder routing did not register both commands");
            Write(c.Shell("Drive"), "", "another-app", RegistryValueKind.String);
            c.Disable(); c.Disable();
            if (c.GetStatus().Recoverable || Read(c.Shell("Directory")) != new Value(true, "ExpandString", "%YL_EXPLORER_OLD%") ||
                !Equal(Read(c.Shell("Drive")), "another-app") || !Equal(Read(c.Shell("Directory"), "Other"), "keep") ||
                Exists(c.Handler("Directory")))
                throw new InvalidOperationException("Folder routing did not restore values safely");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(scratch, throwOnMissingSubKey: false); }
    }
}
