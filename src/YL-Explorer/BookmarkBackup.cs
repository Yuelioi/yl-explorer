using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace YLExplorer;

// Keep backup files independent of the workspace, including its legacy group field.
internal static partial class BookmarkBackup
{
    private const string Format = "YL-Explorer.Bookmarks";
    private const int MaxBytes = 8 * 1024 * 1024;
    private sealed record Document(string Format, int Version, Entry[] Items);
    private sealed record Entry(string Name, string? Path, Entry[]? Children, byte[]? Picture = null);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 2 * BookmarkTree.MaxDepth + 4
    };

    internal static void Export(BookmarkTree tree, string file)
    {
        if (string.Equals(Path.GetFileName(file), "workspace.json", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(Path.GetFullPath(file), Workspace.DefaultPath, StringComparison.OrdinalIgnoreCase) ||
             ProfileStore.User.IsSelected(Path.GetFullPath(file))))
            throw new InvalidDataException("不能覆盖正在使用的工作区。请另选文件名。");

        static Entry Encode(Favorite node) => node.Children is { } children
            ? new(node.Name, null, children.Select(Encode).ToArray(), node.Picture)
            : new(node.Name, node.Path, null);

        var backup = new Document(Format, 1, tree.Root.Children!.Select(Encode).ToArray());
        string staging = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                switch (Extension(file))
                {
                    case ".json": JsonSerializer.Serialize(output, backup, Json); break;
                    case ".html": WriteHtml(output, backup.Items); break;
                    case ".xml": WriteXbel(output, backup.Items); break;
                }
                if (output.Length > MaxBytes) throw new InvalidDataException("备份超过 8 MB，请先整理书签。");
                output.Flush(true);
            }
            File.Move(staging, file, overwrite: true);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }

    private static string Extension(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".json" => ".json",
        ".html" or ".htm" => ".html",
        ".xml" or ".xbel" => ".xml",
        _ => throw new InvalidDataException("请选择 JSON、HTML 或 XBEL XML 书签文件。")
    };

    private static Entry[] ReadJson(Stream input)
    {
        var doc = JsonSerializer.Deserialize<Document>(input, Json);
        if (doc is not { Format: Format, Version: 1, Items: not null })
            throw new InvalidDataException("无法识别书签格式或版本。请选择 YL-Explorer 导出的书签文件。");
        return doc.Items;
    }

    internal static ImportPlan Preview(BookmarkTree tree, string file)
    {
        using var input = File.OpenRead(file);
        if (input.Length > MaxBytes) throw new InvalidDataException("文件超过 8 MB，请分批导入书签。");
        var links = new LinkReader();
        var entries = Extension(file) switch
        {
            ".html" => links.ReadHtml(input),
            ".xml" => links.ReadXbel(input),
            _ => ReadJson(input)
        };

        var paths = tree.Root.Locations().Select(Path.TrimEndingDirectorySeparator)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        int existingGroups = tree.Groups.Count() - 1;
        int bookmarks = 0, groups = 0, skipped = 0;
        var additions = new List<(Favorite Parent, Favorite Child)>();

        void Visit(Entry[] items, Favorite parent, int depth)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Name) || item.Name.Any(char.IsControl))
                    throw new InvalidDataException("书签或分组名称无效。请检查备份文件。");
                if (item.Picture != null && (item.Picture.Length != GroupPicture.Bytes || item.Children == null))
                    throw new InvalidDataException("分组图标无效，请检查备份文件。");
                if (item.Children != null)
                {
                    if (item.Path != null || item.Name.Length > Favorite.MaxGroupLength ||
                        !names.Add(item.Name) || depth >= BookmarkTree.MaxDepth)
                        throw new InvalidDataException($"分组「{Favorite.Shorten(item.Name)}」无效。请检查名称、重复分组和嵌套层数。");
                    var group = parent.Children!.Find(n => n.IsGroup &&
                        n.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase));
                    if (group == null)
                    {
                        groups++;
                        if (existingGroups + groups > Workspace.MaxFavorites) throw Limit();
                        group = new Favorite("", item.Name, []) { Picture = item.Picture };
                        additions.Add((parent, group));
                    }
                    Visit(item.Children, group, depth + 1);
                }
                else
                {
                    if (item.Name.Length > Favorite.MaxNameLength || item.Path == null ||
                        !Workspace.ValidLocation(item.Path) || item.Path.Any(char.IsControl))
                        throw new InvalidDataException($"书签「{Favorite.Shorten(item.Name)}」无效。请检查名称和完整路径。");
                    if (!paths.Add(Path.TrimEndingDirectorySeparator(item.Path))) { skipped++; continue; }
                    if (paths.Count > Workspace.MaxFavorites) throw Limit();
                    bookmarks++;
                    additions.Add((parent, new Favorite(item.Path, item.Name)));
                }
            }
        }

        Visit(entries, tree.Root, 0);
        return new ImportPlan(bookmarks, groups, skipped, links.Unsupported, additions);
    }

    private static InvalidDataException Limit() => new(
        $"合并后超过上限。书签和分组各最多 {Workspace.MaxFavorites} 个，请先整理再导入。");

    internal sealed record ImportPlan(int Bookmarks, int Groups, int Skipped, int Unsupported,
        List<(Favorite Parent, Favorite Child)> Additions)
    {
        internal void Apply(Action save)
        {
            foreach (var (parent, child) in Additions) parent.Children!.Add(child);
            try { save(); }
            catch
            {
                foreach (var (parent, child) in Additions) parent.Children!.Remove(child);
                throw;
            }
        }
    }
}
