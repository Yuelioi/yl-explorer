using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace YLExplorer;

internal sealed class QuickerError(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
    public static QuickerError Invalid() => new("invalidArgument", "请求参数不正确。");
    public static QuickerError Unsupported() => new("unsupported", "不支持这个操作或位置。");
    public static QuickerError Gone() => new("targetGone", "指定的窗口或标签已关闭。");
    public static QuickerError Changed() => new("stateChanged", "窗口状态已变化，请重新获取后再试。");
    public static QuickerError Denied(string message) => new("accessDenied", message);
    public static QuickerError Disabled() => Denied("Quicker 访问已关闭。请在 YL-Explorer 的「设置 → 系统集成」中开启「允许 Quicker 访问文件窗口」。");
    public static QuickerError ConnectionDenied() => Denied("无法连接文件窗口。请在同一 Windows 账户和登录会话中运行两个程序。如果只提升了 YL-Explorer 的权限，请以普通权限重新打开它。");
    public static QuickerError WindowBusy() => Denied("文件窗口正在等待操作。请先关闭设置或其他对话框，再重试。");
    public static QuickerError PathDenied() => Denied("无法访问目标文件或文件夹。请检查该位置的访问权限，再重试。");
    public static QuickerError Large() => new("tooLarge", "数据过多，请减少项目数量。");
    public static QuickerError From(Exception ex) => ex switch
    {
        QuickerError e => e,
        UnauthorizedAccessException or System.Security.SecurityException => ConnectionDenied(),
        FileNotFoundException or DirectoryNotFoundException => new("pathNotFound", "找不到该文件或文件夹。"),
        JsonException or ArgumentException or FormatException => Invalid(),
        _ => new("internalError", "操作未能完成，请检查窗口和文件夹状态。")
    };
}

internal sealed record QuickerRequest(string Id, string Op, JsonObject Args, JsonObject? Target)
{
    internal const int Limit = 256 * 1024;
    internal static readonly string[] Modes = ["newTab", "newWindow", "currentTab"];
    internal static object Description => new
    {
        protocol = "quicker.fileManager", versions = new[] { 1 }, id = "com.yuelili.yl-explorer",
        name = "YL-Explorer", windowExecutables = new[] { Environment.ProcessPath! },
        v1 = new
        {
            operations = new[] { "openFolder", "reveal", "context", "navigate", "setSelection", "views" },
            modes = Modes, multiReveal = "sameParent"
        }
    };

    internal string? Mode => Args["mode"]?.GetValue<string>();
    internal bool CanStart => Op is "openFolder" or "reveal" && Target == null;
    internal static string Text(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var text) && text.Length > 0 ? text : throw QuickerError.Invalid();
    static void Keys(JsonObject o, params string[] allowed)
    {
        if (o.Any(p => !allowed.Contains(p.Key))) throw QuickerError.Invalid();
    }

    internal static QuickerRequest Parse(byte[] bytes, out string? id)
    {
        id = null;
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 10 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("requestId", out var key) || key.ValueKind != JsonValueKind.String ||
            string.IsNullOrEmpty(key.GetString())) throw QuickerError.Invalid();
        id = key.GetString()!;
        if (bytes.Length > Limit) throw QuickerError.Large();
        var o = JsonObject.Create(doc.RootElement.Clone())!;
        if (o["version"] is not JsonValue ver || !ver.TryGetValue<int>(out int version)) throw QuickerError.Invalid();
        if (version != 1) throw new QuickerError("unsupportedVersion", "仅支持协议 v1。");
        Keys(o, "version", "requestId", "op", "args", "target");
        string op = Text(o["op"]);
        if (o["args"] is not JsonObject a) throw QuickerError.Invalid();
        var t = o["target"] as JsonObject;
        if (o.ContainsKey("target") && t == null) throw QuickerError.Invalid();
        switch (op)
        {
            case "openFolder": Keys(a, "path", "mode"); break;
            case "reveal": Keys(a, "paths", "mode"); break;
            case "views": Keys(a); break;
            case "context":
                Keys(a, "fields");
                if (a["fields"] is not JsonArray { Count: > 0 and <= 2 } f ||
                    f.Any(x => Text(x) is not ("location" or "selection")) || f.Select(Text).Distinct().Count() != f.Count)
                    throw QuickerError.Invalid();
                break;
            case "navigate":
            case "setSelection":
                Keys(a, "expectedDirectory", op == "navigate" ? "path" : "paths");
                if (!a.ContainsKey("expectedDirectory")) throw QuickerError.Invalid();
                if (a["expectedDirectory"] != null) _ = LocalPath(a["expectedDirectory"]);
                break;
            default: throw QuickerError.Unsupported();
        }
        var mode = a.ContainsKey("mode") ? Text(a["mode"]) : null;
        if (mode != null && !Modes.Contains(mode)) throw QuickerError.Invalid();
        bool view = op is "setSelection" or "navigate" || mode == "currentTab";
        if ((view || op == "context") && t == null) throw QuickerError.Invalid();
        if (t != null)
        {
            if (!view && mode != "newTab" && op is not ("views" or "context")) throw QuickerError.Invalid();
            if (view)
            {
                Keys(t, "pid", "hwnd", "windowId", "tabId", "paneId", "revision", "selectionRevision");
                foreach (var k in new[] { "windowId", "tabId", "paneId", "revision" }) _ = Text(t[k]);
                if (op == "setSelection" || t.ContainsKey("selectionRevision")) _ = Text(t["selectionRevision"]);
            }
            else Keys(t, "pid", "hwnd");
            if (!ulong.TryParse(Text(t["hwnd"]), System.Globalization.NumberStyles.None, null, out ulong handle) || handle == 0 ||
                t["pid"] is not JsonValue pid || !pid.TryGetValue<int>(out int process) || process <= 0) throw QuickerError.Invalid();
        }
        return new(id, op, a, t);
    }

    internal static string LocalPath(JsonNode? node)
    {
        var p = Text(node);
        if (p.StartsWith(@"\\") || p.Length >= 260) throw QuickerError.Unsupported();
        if (p.Length < 3 || !char.IsAsciiLetter(p[0]) || p[1] != ':' || p[2] != '\\' ||
            p.AsSpan(2).IndexOfAny(['/', ':', '*', '?', '"', '<', '>', '|']) >= 0 || p.Any(char.IsControl))
            throw QuickerError.Invalid();
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        return char.ToUpperInvariant(full[0]) + full[1..];
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, System.Text.StringBuilder path, uint size, uint flags);

    // Let the filesystem resolve case. Never replace the requested path with
    // a different path reached by following a junction or symbolic link.
    private static string Spelling(string path)
    {
        const uint openExisting = 3, backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        using var handle = CreateFileW(path, 0, 7, 0, openExisting, backupSemantics | openReparsePoint, 0);
        if (handle.IsInvalid) throw Marshal.GetLastWin32Error() switch
        {
            2 or 3 => new QuickerError("pathNotFound", "目标已移动或删除，请重新选择。"),
            5 => QuickerError.PathDenied(),
            _ => new QuickerError("internalError", "无法打开目标，请确认文件或文件夹可用后重试。")
        };
        var text = new System.Text.StringBuilder(264);
        uint length = GetFinalPathNameByHandleW(handle, text, 264, 0);
        if (length is > 4 and < 264 && text.ToString().StartsWith(@"\\?\"))
        {
            string actual = text.ToString()[4..];
            if (string.Equals(path, actual, StringComparison.OrdinalIgnoreCase)) return actual;
        }
        return path;
    }

    internal string[] Paths()
    {
        try { return ResolvePaths(); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw QuickerError.PathDenied();
        }
    }

    private string[] ResolvePaths()
    {
        if (Op is "context" or "views") return [];
        if (Op is "openFolder" or "navigate")
        {
            var folder = LocalPath(Args["path"]);
            if (!File.GetAttributes(folder).HasFlag(FileAttributes.Directory)) throw QuickerError.Invalid();
            return [Spelling(folder)];
        }
        if (Args["paths"] is not JsonArray list || Op == "reveal" && list.Count == 0) throw QuickerError.Invalid();
        var paths = list.Select(LocalPath).ToArray();
        for (int i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            if (Path.GetDirectoryName(path) == null) throw QuickerError.Invalid();
            _ = File.GetAttributes(path);
            paths[i] = Spelling(path);
        }
        if (paths.Distinct(StringComparer.Ordinal).Count() != paths.Length) throw QuickerError.Invalid();
        if (Args["expectedDirectory"] != null)
            Args["expectedDirectory"] = Spelling(LocalPath(Args["expectedDirectory"]));
        if (Op == "reveal" && paths.Select(Path.GetDirectoryName).Distinct(StringComparer.Ordinal).Count() > 1)
            throw QuickerError.Unsupported();
        if (paths.Length > 0 && JsonSerializer.SerializeToUtf8Bytes(paths.Select(path => new { path, code = "pathNotFound" })).Length +
            JsonSerializer.SerializeToUtf8Bytes(Id).Length + 256 > Limit) throw QuickerError.Large();
        return paths;
    }

    internal byte[] Ok(object result, bool partial = false) =>
        Encode(new { version = 1, requestId = Id, status = partial ? "partial" : "ok", result });
    internal static byte[] Error(string id, Exception ex)
    {
        var e = QuickerError.From(ex);
        return Encode(new { version = 1, requestId = id, status = "error", error = new { code = e.Code, message = e.Message } });
    }
    internal static byte[] Encode(object value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        return bytes.Length <= Limit ? bytes : throw QuickerError.Large();
    }
}
