using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace YLExplorer;

internal sealed partial class SettingsDialog
{
    private const string Download = "https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0";
    private const string ProductPage = "https://apps.yuelili.com/software/yl-explorer";
    private const string AuthorGitHub = "https://github.com/Yuelioi";
    private const string AuthorBilibili = "https://space.bilibili.com/4279370";
    private const string UpdateUrl = "https://apps.yuelili.com/api/v1/software/yl-explorer/download-config?platform=windows&architecture=amd64&channel=stable";
    private static readonly Version LocalVersion = new(Application.ProductVersion.Split('+')[0]);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 512 * 1024 };

    private void AboutPage()
    {
        Group("应用信息");
        var product = Row(82);
        Caption(product, $"YL-Explorer  {LocalVersion}", 18, 10, product.Width - 304, 30, bold).Anchor = Across;
        var message = Caption(product, "手动检查月离软件站的 Windows x64 稳定版。", 18, 37, product.Width - 304, 38, color: Muted);
        message.Anchor = Across;
        ActionButton(product, "官网", product.Width - 276, 24, 124, () => OpenPage(ProductPage));
        var update = ActionButton(product, "检查更新", product.Width - 142, 24, 124, null);
        bool available = false;
        update.Click += async (_, _) =>
        {
            if (available) { OpenPage(ProductPage); return; }
            update.Enabled = false;
            message.Text = "正在检查更新…";
            try
            {
                var token = lifetime.Token;
                using var response = await Client.GetAsync(UpdateUrl, token);
                if (token.IsCancellationRequested) return;
                if (response.StatusCode == HttpStatusCode.NotFound)
                { message.Text = "软件站暂未提供此版本的公开更新。"; return; }
                response.EnsureSuccessStatusCode();
                var data = await response.Content.ReadAsByteArrayAsync(token);
                if (token.IsCancellationRequested) return;
                var latest = ReleaseVersion(data);
                available = latest > LocalVersion;
                message.Text = available ? $"发现新版本 {latest}，可前往软件站查看。" :
                    latest == LocalVersion ? "与软件站的稳定版一致。" : $"本机版本高于软件站的稳定版 {latest}。";
                if (available) update.Text = "查看新版";
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)
            { if (!IsDisposed) message.Text = "未能获取版本信息，请检查网络后重试。"; }
            finally { if (!IsDisposed) update.Enabled = true; }
        };
        var author = Row();
        Caption(author, "作者: 月离", 18, 0, author.Width - 304, author.Height, bold).Anchor = Across;
        ActionButton(author, "GitHub 主页", author.Width - 276, 10, 124, () => OpenPage(AuthorGitHub));
        ActionButton(author, "B 站主页", author.Width - 142, 10, 124, () => OpenPage(AuthorBilibili));

        Group("运行环境");
        var runtime = Row(83);
        Caption(runtime, $"{RuntimeInformation.FrameworkDescription}  ·  {RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}", 18, 10,
            runtime.Width - 177, 29, bold).Anchor = Across;
        Caption(runtime, EnvironmentInfo(), 18, 36, runtime.Width - 174, 40, color: Muted).Anchor = Across;
        ActionButton(runtime, "微软下载页", runtime.Width - 142, 25, 124, () => OpenPage(Download));
        var os = Row(74);
        var system = Caption(os, "", 18, 10, os.Width - 177, 28, bold);
        system.Anchor = Across;
        var info = Caption(os, "反馈问题时可附上版本、系统、运行时和窗口缩放比例。", 18, 37,
            os.Width - 177, 39, color: Muted);
        info.Anchor = Across;
        string hint = info.Text;
        void RefreshSystem(int dpi)
        {
            system.Text = $"Windows 内部版本 {Environment.OSVersion.Version.Build}   ·   缩放 {Math.Round(dpi * 100d / 96)}%";
            info.Text = hint;
        }
        Load += (_, _) => RefreshSystem(DeviceDpi);
        DpiChanged += (_, e) => RefreshSystem(e.DeviceDpiNew);
        ActionButton(os, "复制环境信息", os.Width - 142, 23, 124, () =>
        {
            try
            {
                Clipboard.SetText(DiagnosticSummary(DeviceDpi));
                info.Text = "已复制环境信息，可粘贴到问题反馈中。";
            }
            catch (ExternalException) { info.Text = "剪贴板正被占用，请稍后重新复制。"; }
        });
        Group("使用提示");
        var note = Row(62);
        Caption(note, "移动便携版前，请在「系统集成」关闭 Windows 集成。\n升级时先退出所有窗口，再运行新版或安装包。", 18, 0, note.Width - 36, note.Height).Anchor = Across;
    }

    // Explicit allowlist for public issue reports. Never include a user, machine,
    // workspace, file path, process arguments or any document information.
    internal static string DiagnosticSummary(int dpi) => string.Join(Environment.NewLine,
        $"YL-Explorer {LocalVersion}（{Edition}）",
        $"{RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}",
        $"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}",
        $"窗口缩放 {Math.Round(dpi * 100d / 96)}%（{dpi} DPI）");

#if SELF_CONTAINED
    private const string Edition = "自包含版";
#else
    private const string Edition = "轻量版";
#endif

    private static string EnvironmentInfo()
    {
#if SELF_CONTAINED
        return "自包含版已加载随程序提供的桌面运行时。";
#else
        return "轻量版已加载系统的 .NET 10 桌面运行时。";
#endif
    }

    internal static Version ReleaseVersion(byte[] data)
    {
        using var document = JsonDocument.Parse(data);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("release", out var item) ||
            item.ValueKind != JsonValueKind.Object || !Field("platform", "windows") || !Field("architecture", "amd64") ||
            !Field("channel", "stable") || !item.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.String || !Version.TryParse(version.GetString(), out var result))
            throw new InvalidDataException("未获得稳定版版本号。");
        return result;
        bool Field(string key, string expected) => item.TryGetProperty(key, out var element) &&
            element.ValueKind == JsonValueKind.String && element.ValueEquals(expected);
    }

    private void OpenPage(string url)
    {
        try { using var process = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        { MessageBox.Show(this, "请在浏览器中打开以下网址。\n" + url, "无法打开网页", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
