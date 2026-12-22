using Microsoft.Win32;

namespace YLExplorer;

internal static class IntegrationTests
{
    internal static void Run()
    {
        string root = @"Software\YL-Explorer.IntegrationTest." + Guid.NewGuid().ToString("N");
        string exe = Application.ExecutablePath;
        var settings = new ShellIntegration(root, exe);
        var other = new ShellIntegration(root, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "已移动 程序.exe"));
        string winE = root + @"\Software\Classes\" + ShellIntegration.ExplorerVerb;
        string menu = root + @"\Software\Classes\Directory\shell\YL-Explorer.OpenInTab";
        string run = root + @"\Software\Microsoft\Windows\CurrentVersion\Run";
        string? Get(string key, string name = "")
        {
            using var handle = Registry.CurrentUser.OpenSubKey(key);
            return handle?.GetValue(name) as string;
        }
        static void Check(bool result, string reason)
        {
            if (!result) throw new InvalidOperationException("Shell integration: " + reason);
        }
        try
        {
            using (var h = Registry.CurrentUser.CreateSubKey(run)) h.SetValue("OtherApp", "keep");
            foreach (var kind in Enum.GetValues<Integration>())
            {
                Check(settings.Status(kind) == new FolderRouting.Status(false, false, false), "not initially off");
                settings.Enable(kind);
                settings.Enable(kind);
                Check(settings.Status(kind).Enabled, "did not enable " + kind);
                Check(other.Status(kind).Enabled, "different launch path hid an active registration for " + kind);
            }
            other.RestoreAll(true);
            Check(Enum.GetValues<Integration>().All(a => settings.Status(a).Enabled), "other install changed ownership");
            Check(Get(winE) == $"\"{exe}\" --open-home" && Get(winE, "DelegateExecute") == "", "open home verb");
            Check(Get(menu + @"\command") == $"\"{exe}\" --shell-folder \"%1\\.\"" &&
                Get(menu, "NeverDefault") == "" && Get(run, "YL-Explorer") == $"\"{exe}\"", "verb or startup");
            settings.Disable(Integration.Menu);
            Check(Get(menu) == null && settings.Status(Integration.Folders).Enabled &&
                Get(root + @"\Software\Classes\Directory\shell\open\command") == $"\"{exe}\" --shell-folder \"%1\\.\"",
                "turning off the context menu changed the default action");
            settings.Enable(Integration.Menu);
            settings.Disable(Integration.Folders);
            Check(settings.Status(Integration.Menu).Enabled && settings.Status(Integration.WinE).Enabled,
                "folder association coupled with separate settings");
            settings.RestoreAll(true);
            settings.RestoreAll(true);
            using (var h = Registry.CurrentUser.OpenSubKey(winE))
                Check(h == null, "Explorer override not removed");
            Check(Get(menu) == null && Get(run, "YL-Explorer") == null && Get(run, "OtherApp") == "keep", "cleanup");
            foreach (var kind in Enum.GetValues<Integration>())
            {
                other.Enable(kind);
                var missing = settings.Status(kind);
                Check(missing.NeedsRepair && !missing.Conflicting, "missing target was not detected for " + kind);
                settings.Apply(kind, missing);
                Check(settings.Status(kind) is { Enabled: true } active && active.Program == exe, "repair failed for " + kind);
                bool stale = false;
                try { settings.Apply(kind, missing); }
                catch (InvalidOperationException) { stale = true; }
                Check(stale && settings.Status(kind).Enabled, "stale repair changed a new registration");
                settings.Apply(kind, settings.Status(kind));
                Check(!settings.Status(kind).Recoverable, "switch did not turn off " + kind);
            }
            settings.Enable(Integration.WinE);
            using (var h = Registry.CurrentUser.OpenSubKey(winE, true)) h!.DeleteValue("DelegateExecute");
            var partial = settings.Status(Integration.WinE);
            Check(partial.NeedsRepair && !partial.Conflicting, "incomplete Win+E action went unnoticed");
            settings.Apply(Integration.WinE, partial);
            Check(settings.Status(Integration.WinE).Enabled, "incomplete Win+E action not repaired");
            settings.Disable(Integration.WinE);
            using (var h = Registry.CurrentUser.CreateSubKey(winE)) h.SetValue("", "existing");
            Check(settings.Status(Integration.WinE).Conflicting, "existing command was not detected");
            bool blocked = false;
            try { settings.Enable(Integration.WinE); }
            catch (InvalidOperationException) { blocked = true; }
            Check(blocked && Get(winE) == "existing", "replaced an existing verb");
            Registry.CurrentUser.DeleteSubKey(winE);
            settings.Enable(Integration.WinE);
            settings.Enable(Integration.SignIn);
            using (var h = Registry.CurrentUser.CreateSubKey(winE))
            { h.SetValue("", "newer"); h.SetValue("DelegateExecute", "other"); }
            using (var h = Registry.CurrentUser.CreateSubKey(run)) h.SetValue("YL-Explorer", "other");
            var replaced = settings.Status(Integration.SignIn);
            Check(replaced.Conflicting && replaced.NeedsRepair, "external changes mistaken for a missing program");
            settings.Apply(Integration.SignIn, replaced);
            settings.RestoreAll(false);
            Check(Get(winE) == "newer" && Get(winE, "DelegateExecute") == "other" && Get(run, "YL-Explorer") == "other",
                "restoration clobbered later changes");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, false); }
    }
}
