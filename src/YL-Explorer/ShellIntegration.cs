using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace YLExplorer;

internal enum Integration { Folders, WinE, Menu, SignIn }

// All actions are per-user, opt-in and independently reversible. No keyboard hook or
// resident process. The Win+E action is the Explorer "open new window" shell verb.
internal sealed class ShellIntegration
{
    private const string ExplorerId = "{52205fd8-5dfb-447d-801a-d0b52f2e83e1}";
    internal const string ExplorerVerb = @"CLSID\" + ExplorerId + @"\shell\opennewwindow\command";
    private const string MenuName = "YL-Explorer.OpenInTab";
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppKey = @"Software\Yueli\YL-Explorer\Integration";
    private const string Classes = @"Software\Classes\";
    private readonly string prefix;
    private readonly string exe;
    private readonly FolderRouting folders;
    private readonly bool testing;
    private sealed record Entry(string Key, string Name, string Data);
    private sealed record Receipt(string Program, string[] Created);

    internal ShellIntegration(string? testRoot = null, string? testPath = null)
    {
        testing = testRoot != null;
        if (testing != (testPath != null) || (testing && !testRoot!.StartsWith(@"Software\YL-Explorer.IntegrationTest.", StringComparison.Ordinal)))
            throw new ArgumentException("系统设置测试目录无效。");
        prefix = testing ? testRoot + @"\" : "";
        exe = testPath ?? Application.ExecutablePath;
        folders = new FolderRouting(prefix + @"Software\Classes", prefix + @"Software\Yueli\YL-Explorer\FolderRouting", exe, testing);
    }

    private static Entry[] Entries(Integration action, string program)
    {
        if (action == Integration.WinE)
            return [new(Classes + ExplorerVerb, "", $"\"{program}\" --open-home"),
                new(Classes + ExplorerVerb, "DelegateExecute", "")];
        if (action == Integration.SignIn) return [new(Run, "YL-Explorer", $"\"{program}\"")];
        if (action != Integration.Menu) throw new ArgumentOutOfRangeException(nameof(action));
        var entries = new List<Entry>();
        foreach (string kind in new[] { "Directory", "Drive", @"Directory\Background" })
        {
            string root = Classes + kind + @"\shell\" + MenuName;
            string target = kind.EndsWith("Background", StringComparison.Ordinal) ? "%V" : "%1";
            entries.Add(new(root, "NeverDefault", ""));
            entries.Add(new(root, "Icon", $"\"{program}\",0"));
            entries.Add(new(root, "", "用月离文件管理器打开"));
            entries.Add(new(root + @"\command", "", $"\"{program}\" --shell-folder \"{target}\\.\""));
        }
        return entries.ToArray();
    }

    // Only keys that belong to a known verb can be pruned, even if a saved receipt was edited.
    private static string[] Parents(Integration action)
    {
        if (action == Integration.SignIn) return [];
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Entries(action, "").Select(v => v.Key))
        {
            string stop = action == Integration.WinE ? Classes + "CLSID" : @"Software\Classes";
            for (string p = path; p.Length > stop.Length; p = p[..p.LastIndexOf('\\')]) keys.Add(p);
        }
        return keys.OrderByDescending(p => p.Length).ToArray();
    }

    private bool Exists(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(prefix + path);
        return key != null;
    }

    private bool Present(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(prefix + path);
        return key?.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase) == true;
    }

    private bool Matches(Entry item)
    {
        using var key = Registry.CurrentUser.OpenSubKey(prefix + item.Key);
        return key?.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string data &&
            data == item.Data && key.GetValueKind(item.Name) == RegistryValueKind.String;
    }

    internal static bool ValidTarget(string path) => Path.IsPathFullyQualified(path) &&
        !path.Contains('"') && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    private Receipt? Read(Integration action)
    {
        using var key = Registry.CurrentUser.OpenSubKey(prefix + AppKey);
        if (key?.GetValue(action.ToString(), null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not { } value) return null;
        if (value is string text && JsonSerializer.Deserialize<Receipt>(text) is { Program: { Length: > 0 } path, Created: not null } receipt &&
            ValidTarget(path) &&
            receipt.Created.All(p => Parents(action).Contains(p))) return receipt;
        throw new InvalidDataException("找不到有效的系统设置记录。请检查月离文件管理器的安装位置。");
    }

    private bool SupportedVerb()
    {
        if (testing) return true;
        using var key = Registry.LocalMachine.OpenSubKey(Classes + ExplorerVerb);
        return key?.GetValue("DelegateExecute") is string handler && handler.Equals(ExplorerId, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(key.GetValue("") as string);
    }

    private FolderRouting.Status Inspect(Integration action)
    {
        var saved = Read(action);
        if (saved != null)
        {
            // A working registration belongs to the account, even when a portable copy is running.
            var missing = Entries(action, saved.Program).Where(item => !Matches(item)).ToArray();
            bool enabled = missing.Length == 0 && (testing && saved.Program == exe || File.Exists(saved.Program));
            return new(enabled, true, missing.Any(item => Present(item.Key, item.Name)), saved.Program);
        }
        bool conflict = action switch
        {
            Integration.WinE => !SupportedVerb() || Exists(Classes + ExplorerVerb),
            Integration.SignIn => Present(Run, "YL-Explorer"),
            _ => Entries(action, exe).Any(item => Exists(item.Key))
        };
        return new(false, false, conflict);
    }

    internal FolderRouting.Status Status(Integration action) => action == Integration.Folders
        ? folders.GetStatus() : FolderRouting.Locked(() => Inspect(action));

    // Recheck after the confirmation dialog, under the same lock as the writes.
    internal void Apply(Integration action, FolderRouting.Status shown) => FolderRouting.Locked(() =>
    {
        if (Status(action) != shown)
            throw new InvalidOperationException("设置已变化，请核对最新状态后重试。");
        // A foreign registration can only be cleaned of our remnants, never reclaimed.
        if (shown.Recoverable) Disable(action);
        if (!shown.Enabled && !shown.Conflicting) Enable(action);
        return true;
    });

    internal void Enable(Integration action)
    {
        if (action == Integration.Folders) { folders.Enable(); return; }
        FolderRouting.Locked(() =>
        {
            var status = Inspect(action);
            if (status.Enabled) return true;
            if (status.Recoverable || status.Conflicting)
                throw new InvalidOperationException("现有设置已更改。请先恢复原设置或检查其他应用的配置。");
            if (!testing && !File.Exists(exe)) throw new FileNotFoundException("程序文件已移动，请从新位置启动月离文件管理器。");
            if (action == Integration.SignIn && exe.Length + 2 > 260)
                throw new InvalidOperationException("程序路径太长，无法在登录时启动。请先移到路径较短的目录。");

            var receipt = new Receipt(exe, Parents(action).Where(p => !Exists(p)).ToArray());
            using (var key = Registry.CurrentUser.CreateSubKey(prefix + AppKey))
            {
                key.SetValue(action.ToString(), JsonSerializer.Serialize(receipt), RegistryValueKind.String);
                key.Flush();
            }
            try
            {
                foreach (var entry in Entries(action, exe))
                {
                    using var key = Registry.CurrentUser.CreateSubKey(prefix + entry.Key);
                    if (key.GetValueNames().Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                        throw new IOException("其他程序更改了打开方式，请重新检查设置。");
                    key.SetValue(entry.Name, entry.Data, RegistryValueKind.String);
                }
                if (!Inspect(action).Enabled) throw new IOException("未能保存系统设置。请检查当前用户的写入权限。");
                Notify(action);
            }
            catch { Undo(action, receipt); throw; }
            return true;
        });
    }

    internal void Disable(Integration action, bool onlyCurrent = false)
    {
        if (action == Integration.Folders)
        {
            if (onlyCurrent) folders.DisableIfCurrent(); else folders.Disable();
            return;
        }
        FolderRouting.Locked(() =>
        {
            var saved = Read(action);
            if (saved != null && (!onlyCurrent || string.Equals(saved.Program, exe, StringComparison.OrdinalIgnoreCase)))
                Undo(action, saved);
            return true;
        });
    }

    internal void RestoreAll(bool onlyCurrent)
    {
        foreach (var action in Enum.GetValues<Integration>()) Disable(action, onlyCurrent);
    }

    private void Undo(Integration action, Receipt saved)
    {
        var entries = Entries(action, saved.Program);
        // If another application took over the verb, leave its delegate and command alone.
        bool replaced = action == Integration.WinE && Present(entries[0].Key, "") && !Matches(entries[0]);
        if (!replaced)
        {
            foreach (var item in entries.Reverse())
            {
                if (!Matches(item)) continue;
                using var key = Registry.CurrentUser.OpenSubKey(prefix + item.Key, true);
                key?.DeleteValue(item.Name, false);
            }
        }
        foreach (var parent in Parents(action))
            if (saved.Created.Contains(parent)) Prune(parent);
        Notify(action);
        using (var key = Registry.CurrentUser.OpenSubKey(prefix + AppKey, true)) key?.DeleteValue(action.ToString(), false);
        Prune(AppKey);
    }

    private void Prune(string path)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(prefix + path))
            if (key == null || key.SubKeyCount != 0 || key.ValueCount != 0) return;
        Registry.CurrentUser.DeleteSubKey(prefix + path, false);
    }

    private void Notify(Integration action)
    {
        if (!testing && action != Integration.SignIn) SHChangeNotify(0x08000000, 0, 0, 0);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int ev, uint flags, nint first, nint second);
}
