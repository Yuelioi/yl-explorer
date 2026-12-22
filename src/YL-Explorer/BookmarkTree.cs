using System.Text.Json.Serialization;

namespace YLExplorer;

internal sealed class Favorite(string path, string name, List<Favorite>? children = null)
{
    public const int MaxNameLength = 150, MaxGroupLength = 50;
    public string Path { get; set; } = path;
    public string Name { get; set; } = name;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Favorite>? Children { get; } = children;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Picture { get; set; }

    // Only present while reading flat workspaces through 0.6.6.
    [JsonPropertyName("Group"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImportGroup { get; init; }

    [JsonIgnore] public bool IsGroup => Children != null;
    public static string Shorten(string name)
    {
        if (name.Length <= MaxNameLength) return name;
        int end = char.IsHighSurrogate(name[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        return name[..end];
    }

    internal IEnumerable<Favorite> Walk()
    {
        yield return this;
        if (Children == null) yield break;
        foreach (var child in Children)
            foreach (var node in child.Walk()) yield return node;
    }

    internal string[] Locations() => Walk().Where(n => !n.IsGroup).Select(n => n.Path).ToArray();
    internal bool HasGroup(string name, Favorite? except = null) =>
        Children!.Any(n => n.IsGroup && n != except && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
}

internal sealed class BookmarkTree(List<Favorite> roots)
{
    internal const int MaxDepth = 12;
    internal Favorite Root { get; } = new("", "书签栏", roots);
    internal IEnumerable<Favorite> Groups => Root.Walk().Where(n => n.IsGroup);
    internal int Count => Root.Walk().Count(n => !n.IsGroup);
    internal Favorite? Parent(Favorite node) => Groups.FirstOrDefault(g => g.Children!.Contains(node));
    internal Favorite? Find(string? path) => path == null ? null :
        Root.Walk().FirstOrDefault(n => !n.IsGroup && SamePath(n.Path, path));
    private static bool SamePath(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a),
        Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    internal IEnumerable<(Favorite Node, string Label)> Destinations()
    {
        return Visit(Root, "");
        static IEnumerable<(Favorite, string)> Visit(Favorite node, string prefix)
        {
            string label = prefix + node.Name;
            yield return (node, label);
            foreach (var child in node.Children!.Where(n => n.IsGroup))
                foreach (var item in Visit(child, label + "  ›  ")) yield return item;
        }
    }

    private static int Height(Favorite n) => n.Children == null ? 0 :
        1 + n.Children.Select(Height).DefaultIfEmpty().Max();

    internal string? CheckDestination(Favorite? item, Favorite target, string? groupName = null)
    {
        if (!target.IsGroup || !Groups.Contains(target)) return "目标分组已不存在。";
        if (item?.IsGroup == true)
        {
            if (item.Walk().Contains(target)) return "不能把分组移入自身或其子分组。";
            groupName ??= item.Name;
        }
        if (groupName == null) return null;
        if (target.HasGroup(groupName, item)) return "这里已有同名分组，请换一个名称。";
        if (item == null && Groups.Count() > Workspace.MaxFavorites) return "分组已满，请先整理已有分组。";
        int depth = item == null ? 1 : Height(item);
        for (var n = target; n != Root; n = Parent(n)!) depth++;
        return depth <= MaxDepth ? null : $"最多支持 {MaxDepth} 层分组。";
    }

    internal bool Move(Favorite node, Favorite target, int? slot = null)
    {
        var from = Parent(node);
        if (from == null || CheckDestination(node, target) != null) return false;
        var list = target.Children!;
        int at = Math.Clamp(slot ?? list.Count, 0, list.Count);
        int oldIndex = from.Children!.IndexOf(node);
        if (from == target)
        {
            if (slot == null) return false;
            if (oldIndex < at) at--;
            if (oldIndex == at) return false;
        }
        from.Children.RemoveAt(oldIndex);
        list.Insert(at, node);
        return true;
    }

    internal bool Dissolve(Favorite group)
    {
        if (group.Children == null || Parent(group)?.Children is not { } siblings) return false;
        if (group.Children.Any(child => child.IsGroup && siblings.Any(s => s != group && s.IsGroup &&
            child.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase)))) return false;
        int slot = siblings.IndexOf(group);
        siblings.RemoveAt(slot);
        siblings.InsertRange(slot, group.Children);
        group.Children.Clear();
        return true;
    }

    internal static Favorite[] Read(Favorite[] entries)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int groups = 0;
        List<Favorite> Load(IEnumerable<Favorite> items, int depth)
        {
            var result = new List<Favorite>();
            var byName = new Dictionary<string, Favorite>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Name)) continue;
                if (item.Children != null)
                {
                    if (depth >= MaxDepth || groups >= Workspace.MaxFavorites ||
                        item.Name.Length > Favorite.MaxGroupLength || byName.ContainsKey(item.Name)) continue;
                    groups++;
                    var node = new Favorite("", item.Name, Load(item.Children, depth + 1)) { Picture = item.Picture };
                    byName.Add(item.Name, node);
                    result.Add(node);
                    continue;
                }
                if (paths.Count >= Workspace.MaxFavorites || !Workspace.ValidLocation(item.Path) ||
                    item.Name.Length > Favorite.MaxNameLength) continue;
                var parent = result;
                if (depth == 0 && item.ImportGroup is { } label)
                {
                    if (string.IsNullOrWhiteSpace(label) || label.Length > Favorite.MaxGroupLength) continue;
                    if (!byName.TryGetValue(label, out var group))
                    {
                        if (groups >= Workspace.MaxFavorites) continue;
                        groups++;
                        group = new Favorite("", label, []);
                        byName.Add(label, group);
                        result.Add(group);
                    }
                    parent = group.Children!;
                }
                if (paths.Add(Path.TrimEndingDirectorySeparator(item.Path))) parent.Add(new Favorite(item.Path, item.Name));
            }
            return result;
        }
        return Load(entries, 0).ToArray();
    }
}
