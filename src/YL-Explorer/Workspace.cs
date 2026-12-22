using System.Text.Json;

namespace YLExplorer;

internal sealed record SavedTab(string Path, bool Pinned, string? Query = null);
internal sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized = false);
internal sealed record SavedSplit(int Peer, bool RightActive, int Percent);
internal sealed record BookmarkLayout(bool OnLeft = false, bool Collapsed = false);
internal sealed record TabLayout(bool OnLeft = false, bool IconsOnly = false, int Width = 174);
internal sealed record SavedWindow(SavedTab[] Tabs, int Selected, WindowPlacement? Position,
    bool ShowBookmarks, bool ShowPreview, bool ShowDetails, bool ShowTree, bool CollapseRibbon,
    int PreviewWidth, int NavigationWidth, SavedSplit? Split = null, BookmarkLayout? BookmarkPane = null,
    TabLayout? TabPane = null);
internal sealed record Workspace(SavedTab[] Tabs, int Selected, Favorite[] Favorites, bool RestoreTabs = true,
    bool ShowBookmarks = true, bool ShowPreview = true, int PreviewWidth = 360, int NavigationWidth = 220,
    bool ShowTree = true, bool ShowDetails = false, bool CollapseRibbon = false,
    WindowPlacement? Position = null, SavedWindow[]? OtherWindows = null, Preferences? Options = null, SavedSplit? Split = null,
    BookmarkLayout? BookmarkPane = null, TabLayout? TabPane = null)
{
    public const int MaxTabs = 48, MaxFavorites = 300, MaxWindows = 12;
    // The existing unversioned workspace is format 0. Stamp only when saved successfully.
    internal const int CurrentFormat = 1;
    public int FormatVersion { get; init; }
    public static readonly Workspace Empty = new([], 0, [], CollapseRibbon: true);

#if QUICKER_TEST
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "test-workspace.json");
#else
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yueli", "YL-Explorer", "workspace.json");
#endif

    public static bool ValidLocation(string? path) => !string.IsNullOrWhiteSpace(path) &&
        path.Length <= 32767 && (Path.IsPathFullyQualified(path) ||
        (path.StartsWith("::{", StringComparison.Ordinal) && path.IndexOf('}') > 2));

    private static SavedTab[] ValidTabs(SavedTab[] tabs) => tabs.Where(t => t != null && ValidLocation(t.Path) &&
        (t.Query == null || (!string.IsNullOrWhiteSpace(t.Query) && t.Query.Length <= 255))).Take(MaxTabs).ToArray();

    internal SavedWindow Window() => new(Tabs, Selected, Position, ShowBookmarks, ShowPreview,
        ShowDetails, ShowTree, CollapseRibbon, PreviewWidth, NavigationWidth, Split, BookmarkPane, TabPane);

    internal Workspace ForWindow(SavedWindow w) => this with
    {
        Tabs = w.Tabs, Selected = w.Selected, Position = w.Position, ShowBookmarks = w.ShowBookmarks,
        ShowPreview = w.ShowPreview, ShowDetails = w.ShowDetails, ShowTree = w.ShowTree,
        CollapseRibbon = w.CollapseRibbon, PreviewWidth = w.PreviewWidth, NavigationWidth = w.NavigationWidth,
        OtherWindows = null, Split = w.Split, BookmarkPane = w.BookmarkPane, TabPane = w.TabPane
    };

    public static (Workspace State, bool Recovered) Read(string path)
    {
        bool found = false;
        foreach (var file in new[] { path, path + ".bak" })
        {
            try
            {
                using var input = File.OpenRead(file);
                found = true;
                if (input.Length > 8 * 1024 * 1024) continue;
                using var json = JsonDocument.Parse(input);
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                // Never substitute yesterday's backup for a newer, incompatible profile.
                if (root.TryGetProperty(nameof(FormatVersion), out var version) &&
                    (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int n) || n is < 0 or > CurrentFormat))
                    throw new UnsupportedFormatException();
                var saved = root.Deserialize<Workspace>();
                if (saved?.Tabs is null || saved.Favorites is null) continue;
                if (saved.Options is { } options && (!options.IsValid() || !KeyMap.Valid(options) ||
                    !Enum.IsDefined(options.NewTab) || !Enum.IsDefined(options.LastTab) ||
                    !Enum.IsDefined(options.Theme) || options.TabWidth is not (144 or 196 or 260))) continue;
                return (saved with {
                    Tabs = ValidTabs(saved.Tabs),
                    OtherWindows = saved.OtherWindows?.Where(w => w?.Tabs != null).Take(MaxWindows - 1)
                        .Select(w => w with { Tabs = ValidTabs(w.Tabs) }).Where(w => w.Tabs.Length > 0).ToArray(),
                    Favorites = BookmarkTree.Read(saved.Favorites)
                }, !string.Equals(file, path, StringComparison.Ordinal));
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (UnsupportedFormatException) { throw; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { found = true; }
        }
        if (found) throw new IOException("无法读取配置及其备份。请检查文件或访问权限，原配置未被覆盖。\n" + path);
        return (Empty, false);
    }

    private sealed class UnsupportedFormatException() : IOException("当前程序不支持这份配置，请使用更新的 YL-Explorer 打开。");

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, this with { FormatVersion = CurrentFormat });
                if (stream.Length > 8 * 1024 * 1024) throw new IOException("保存内容过大，请减少打开的标签或书签。");
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(staging, path, path + ".bak");
            else File.Move(staging, path);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
}
