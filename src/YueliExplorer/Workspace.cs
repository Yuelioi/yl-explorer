using System.Text.Json;

namespace YueliExplorer;

internal sealed record SavedTab(string Path, bool Pinned);
internal sealed record Favorite(string Path, string Name);
internal sealed record Workspace(SavedTab[] Tabs, int Selected, Favorite[] Favorites, bool RestoreTabs = true)
{
    public const int MaxTabs = 24, MaxFavorites = 40;
    public static readonly Workspace Empty = new([], 0, []);

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YueliExplorer", "workspace.json");

    public static bool ValidLocation(string? path) => !string.IsNullOrWhiteSpace(path) &&
        path.Length <= 32767 && (Path.IsPathFullyQualified(path) ||
        (path.StartsWith("::{", StringComparison.Ordinal) && path.IndexOf('}') > 2));

    public static (Workspace State, bool Recovered) Read(string path)
    {
        foreach (var file in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(file) || new FileInfo(file).Length > 1024 * 1024) continue;
                using var input = File.OpenRead(file);
                var saved = JsonSerializer.Deserialize<Workspace>(input);
                if (saved?.Tabs is null || saved.Favorites is null) continue;
                return (saved with {
                    Tabs = saved.Tabs.Where(t => t is not null && ValidLocation(t.Path)).Take(MaxTabs).ToArray(),
                    Favorites = saved.Favorites.Where(f => f is not null && ValidLocation(f.Path) &&
                        !string.IsNullOrWhiteSpace(f.Name) && f.Name.Length <= 150)
                        .DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Take(MaxFavorites).ToArray()
                }, !string.Equals(file, path, StringComparison.Ordinal));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return (Empty, File.Exists(path));
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, this);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(staging, path, path + ".bak");
            else File.Move(staging, path);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
}
