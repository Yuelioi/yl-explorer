using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace YLExplorer;

internal sealed class FolderRouting(string classesRoot = @"Software\Classes",
    string stateKey = @"Software\Yueli\YL-Explorer\FolderRouting", string? executable = null, bool test = false)
{
    private static readonly string[] Classes = ["Directory", "Drive"];
    // The Shell also lists the default verb in context menus. Reuse its localized
    // "open" command on Directory/Drive only, never the shared Folder class.
    private const string Verb = "open";
    private const string OldVerb = "YL-Explorer.OpenFolder", OldLabel = "Open in YL-Explorer";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private const string Arguments = " --shell-folder \"%1\\.\"";
    private string ProgramPath => executable ?? Application.ExecutablePath;
    private string Command => $"\"{ProgramPath}\"" + Arguments;

    private sealed record Value(bool Present, string? Kind, string? Data);
    private sealed record Entry(string Class, bool ClassExisted, bool ShellExisted, Value Default);
    private sealed record Journal(int Version, string Command, Entry[] Entries, bool Migrating = false);
    internal sealed record Status(bool Enabled, bool Recoverable, bool Conflicting, string? Program = null)
    {
        internal bool NeedsRepair => Recoverable && !Enabled;
    }

    internal Status GetStatus() => Locked(GetStatusCore);
    private Status GetStatusCore()
    {
        var saved = ReadJournal();
        if (saved == null)
            return new(false, false, Classes.Any(c => OpenInUse(c) || Exists(Handler(c, OldVerb)) ||
                Equal(Read(Shell(c)), OldVerb)));

        string verb = saved.Version == 1 ? OldVerb : Verb;
        string target = saved.Command[1..^(Arguments.Length + 1)];
        bool intact = !saved.Migrating, replaced = false;
        foreach (string c in Classes)
        {
            Inspect(Read(Shell(c)), verb);
            Inspect(Read(Handler(c, verb) + @"\command"), saved.Command);
            if (verb == Verb && HasDelegate(c))
            {
                intact = false;
                replaced = true;
            }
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
        Register(new Journal(2, Command, entries));
        return true;
    });

    // Only the installation that owns both original associations may upgrade them.
    // Keep the original undo entries even if startup stops halfway through the move.
    internal void UpgradeMenu() => Locked(() =>
    {
        var saved = ReadJournal();
        if (saved == null || (saved.Version != 1 && !saved.Migrating) ||
            !string.Equals(saved.Command, Command, StringComparison.OrdinalIgnoreCase)) return false;
        foreach (string c in Classes)
        {
            var current = Read(Shell(c));
            bool switched = saved.Migrating && Equal(current, Verb);
            if (!switched && !Equal(current, OldVerb)) return false;
            if (OpenInUse(c) && !(saved.Migrating && OwnHandler(c, Verb, saved.Command))) return false;
            if (switched && !Exists(Handler(c))) return false;
            if ((!switched || Exists(Handler(c, OldVerb))) && !OwnHandler(c, OldVerb, saved.Command)) return false;
        }
        var next = saved with { Version = 2, Migrating = true };
        Save(next);
        foreach (string c in Classes)
        {
            if (!Exists(Handler(c))) RegisterOpen(c, next.Command);
            else if (Equal(Read(Shell(c)), OldVerb)) Write(Shell(c), "", Verb, RegistryValueKind.String);
        }
        foreach (string c in Classes) RemoveHandler(c, OldVerb, next.Command);
        Save(next with { Migrating = false });
        Notify();
        return true;
    });

    private bool OwnHandler(string c, string verb, string command)
    {
        string handler = Handler(c, verb);
        using var key = Registry.CurrentUser.OpenSubKey(handler);
        using var cmd = key?.OpenSubKey("command");
        return key is { SubKeyCount: 1 } && cmd is { ValueCount: 1, SubKeyCount: 0 } &&
            (verb == OldVerb ? key.ValueCount == 1 && Equal(Read(handler), OldLabel) : key.ValueCount == 0) &&
            Equal(Read(handler + @"\command"), command);
    }

    private void Save(Journal journal)
    {
        Write(stateKey, "Journal", JsonSerializer.Serialize(journal), RegistryValueKind.String);
        using (var key = Registry.CurrentUser.OpenSubKey(stateKey, writable: true)) key?.Flush();
    }

    private void RegisterOpen(string c, string command)
    {
        if (OpenInUse(c)) throw new InvalidOperationException("已有其他程序设置了「打开」，未覆盖其设置。");
        Write(Handler(c) + @"\command", "", command, RegistryValueKind.String);
        Write(Shell(c), "", Verb, RegistryValueKind.String);
    }

    private void Register(Journal journal)
    {
        Save(journal);
        try
        {
            foreach (var c in Classes) RegisterOpen(c, journal.Command);
            if (!GetStatusCore().Enabled) throw new IOException("未能验证文件夹接管设置。");
            Notify();
        }
        catch { DisableCore(); throw; }
    }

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
            bool old = journal.Version == 1 || journal.Migrating;
            var current = Read(Shell(c));
            var command = Read(Handler(c) + @"\command");
            if ((old && Equal(current, OldVerb)) ||
                (journal.Version == 2 && Equal(current, Verb) && !HasDelegate(c) &&
                    (!command.Present || Equal(command, journal.Command))))
            {
                if (entry.Default.Present)
                    Write(Shell(c), "", entry.Default.Data!, Enum.Parse<RegistryValueKind>(entry.Default.Kind!));
                else DeleteValue(Shell(c), "");
            }
            if (old) RemoveHandler(c, OldVerb, journal.Command);
            if (journal.Version == 2) RemoveHandler(c, Verb, journal.Command);
            if (!entry.ShellExisted) DeleteEmpty(Shell(c));
            if (!entry.ClassExisted) DeleteEmpty(ClassKey(c));
        }
        Notify();
        DeleteValue(stateKey, "Journal");
        DeleteEmpty(stateKey);
    }

    private void RemoveHandler(string c, string verb, string command)
    {
        string handler = Handler(c, verb);
        string commandKey = handler + @"\command";
        var value = Read(commandKey);
        if (value.Present && !Equal(value, command)) return;
        if (value.Present) DeleteValue(commandKey, "");
        DeleteEmpty(commandKey);
        if (verb == OldVerb && Equal(Read(handler), OldLabel)) DeleteValue(handler, "");
        DeleteEmpty(handler);
    }

    private string ClassKey(string c) => classesRoot + "\\" + c;
    private string Shell(string c) => ClassKey(c) + @"\shell";
    private string Handler(string c, string verb = Verb) => Shell(c) + "\\" + verb;
    private bool OpenInUse(string c)
    {
        if (Exists(Handler(c))) return true;
        if (test) return false;
        using var machine = Registry.LocalMachine.OpenSubKey(Handler(c));
        return machine != null;
    }
    private bool HasDelegate(string c) => Read(Handler(c) + @"\command", "DelegateExecute").Present ||
        Read(Handler(c), "ExplorerCommandHandler").Present;
    private static bool Equal(Value value, string expected) => value is { Present: true, Kind: "String" } && value.Data == expected;

    private Journal? ReadJournal()
    {
        var raw = Read(stateKey, "Journal");
        if (!raw.Present) return null;
        var j = raw.Kind == "String" && raw.Data is not null ? JsonSerializer.Deserialize<Journal>(raw.Data, JsonOptions) : null;
        if (j is not {Version: 1 or 2, Entries.Length: 2} ||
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
            void CheckOpen()
            {
                if (!c.GetStatus().Enabled || Classes.Any(k => !Equal(Read(c.Shell(k)), "open") ||
                    !c.OwnHandler(k, "open", c.Command) || Exists(c.Handler(k, OldVerb))))
                    throw new InvalidOperationException("Folder routing added an extra verb or changed the default");
            }
            CheckOpen();
            Write(c.Shell("Drive"), "", "another-app", RegistryValueKind.String);
            c.Disable(); c.Disable();
            if (c.GetStatus().Recoverable || Read(c.Shell("Directory")) != new Value(true, "ExpandString", "%YL_EXPLORER_OLD%") ||
                !Equal(Read(c.Shell("Drive")), "another-app") || !Equal(Read(c.Shell("Directory"), "Other"), "keep") ||
                Exists(c.Handler("Directory")))
                throw new InvalidOperationException("Folder routing did not restore values safely");

            var prior = Classes.Select(k => new Entry(k, true, true, Read(c.Shell(k)))).ToArray();
            var old = new Journal(1, c.Command, prior);
            c.Save(old);
            foreach (var k in Classes)
            {
                Write(c.Handler(k, OldVerb), "", OldLabel, RegistryValueKind.String);
                Write(c.Handler(k, OldVerb) + @"\command", "", c.Command, RegistryValueKind.String);
                Write(c.Shell(k), "", OldVerb, RegistryValueKind.String);
            }
            var other = new FolderRouting(scratch + @"\Classes", scratch + @"\State", @"C:\Elsewhere.exe", true);
            other.UpgradeMenu();
            string drive = c.Handler("Drive") + @"\command";
            Write(drive, "", "foreign", RegistryValueKind.String);
            c.UpgradeMenu();
            if (!Equal(Read(drive), "foreign") || Exists(c.Handler("Directory")) || c.ReadJournal()?.Version != 1)
                throw new InvalidOperationException("Upgraded a different install or overwrote an open verb");
            DeleteValue(drive, ""); DeleteEmpty(drive); DeleteEmpty(c.Handler("Drive"));
            c.UpgradeMenu(); c.UpgradeMenu();
            CheckOpen();
            c.Disable();
            if (prior.Any(e => Read(c.Shell(e.Class)) != e.Default || Exists(c.Handler(e.Class))))
                throw new InvalidOperationException("Upgrade lost original defaults");

            // An interrupted migration must be resumable without re-backing up our old verb.
            c.Save(old with { Version = 2, Migrating = true });
            c.RegisterOpen("Directory", c.Command);
            Write(c.Shell("Drive"), "", OldVerb, RegistryValueKind.String);
            Write(c.Handler("Drive", OldVerb), "", OldLabel, RegistryValueKind.String);
            Write(c.Handler("Drive", OldVerb) + @"\command", "", c.Command, RegistryValueKind.String);
            c.UpgradeMenu();
            CheckOpen();
            Write(drive, "", "foreign", RegistryValueKind.String);
            c.Disable();
            if (!Equal(Read(drive), "foreign") || !Equal(Read(c.Shell("Drive")), "open") ||
                !c.GetStatus().Conflicting || Exists(c.Handler("Directory")))
                throw new InvalidOperationException("Restoration changed another application's open command");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(scratch, throwOnMissingSubKey: false); }
    }
}
