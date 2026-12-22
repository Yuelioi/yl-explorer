using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace YLExplorer;

internal static partial class BookmarkBackup
{
    // Build links from path segments. A literal "%20" in a folder name must
    // survive the one URI decoding pass on import.
    private static string Link(string path)
    {
        if (path.StartsWith("::{", StringComparison.Ordinal)) return "shell:" + path;
        string slash = path.Replace('\\', '/');
        var parts = slash.Split('/');
        if (slash.StartsWith("//", StringComparison.Ordinal) && parts.Length >= 4 &&
            parts[2] is not ("?" or "." or ""))
            return "file://" + parts[2] + "/" + string.Join('/', parts.Skip(3).Select(Uri.EscapeDataString));
        if (slash.Length >= 3 && char.IsAsciiLetter(slash[0]) && slash[1..3] == ":/")
            return "file:///" + parts[0] + "/" + string.Join('/', parts.Skip(1).Select(Uri.EscapeDataString));
        throw new InvalidDataException("有路径无法转换为文件链接，请使用 JSON 备份。");
    }

    private static void WriteXbel(Stream output, Entry[] items)
    {
        static XElement Element(Entry item)
        {
            var title = new XElement("title", item.Name);
            return item.Children != null
                ? new XElement("folder", item.Picture == null ? null : new XAttribute("data-yl-icon", Convert.ToBase64String(item.Picture)),
                    title, item.Children.Select(Element))
                : new XElement("bookmark", new XAttribute("href", Link(item.Path!)), title);
        }
        var root = new XElement("xbel", new XAttribute("version", "1.0"), items.Select(Element));
        root.Save(output);
    }

    private static void WriteHtml(Stream output, Entry[] items)
    {
        using var writer = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true);
        writer.WriteLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
        writer.WriteLine("""<META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">""");
        writer.WriteLine("<TITLE>YL-Explorer 书签</TITLE>");
        writer.WriteLine("<H1>YL-Explorer 书签</H1>");
        void WriteList(Entry[] children, string indent)
        {
            writer.WriteLine(indent + "<DL><p>");
            foreach (var child in children)
            {
                var name = WebUtility.HtmlEncode(child.Name);
                if (child.Children != null)
                {
                    string icon = child.Picture == null ? "" : $" data-yl-icon=\"{Convert.ToBase64String(child.Picture)}\"";
                    writer.WriteLine($"{indent}    <DT><H3{icon}>{name}</H3>");
                    WriteList(child.Children, indent + "    ");
                }
                else
                {
                    string href = WebUtility.HtmlEncode(Link(child.Path!));
                    writer.WriteLine($"{indent}    <DT><A HREF=\"{href}\">{name}</A>");
                }
            }
            writer.WriteLine(indent + "</DL><p>");
        }
        WriteList(items, "");
    }

    private sealed class LinkReader
    {
        internal int Unsupported { get; private set; }

        private void AddLink(List<Entry> items, string? href, string? title)
        {
            string path = href?.Trim() ?? "";
            if (path.StartsWith("shell:::{", StringComparison.OrdinalIgnoreCase)) path = path[6..];
            else if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) &&
                Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile &&
                uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0)
                path = uri.LocalPath;

            // Never open links, enumerate network shares or require removable drives to be mounted.
            if (!Workspace.ValidLocation(path)) { Unsupported++; return; }
            if (string.IsNullOrWhiteSpace(title))
            {
                string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                title = Favorite.Shorten(name.Length == 0 ? path : name);
            }
            items.Add(new Entry(title, path, null));
        }

        private void AddFolder(List<Entry> items, string? title, List<Entry> children, int before, string? icon)
        {
            // Keep genuine empty folders, but don't create empty copies of web-only groups.
            if (children.Count == 0 && Unsupported != before) return;
            if (string.IsNullOrWhiteSpace(title)) throw new InvalidDataException("分组缺少名称，请检查书签文件。");
            byte[]? pixels = null;
            if (icon != null)
            {
                pixels = new byte[GroupPicture.Bytes];
                if (!Convert.TryFromBase64String(icon, pixels, out int size) || size != pixels.Length)
                    throw new InvalidDataException("分组图标无效，请检查备份文件。");
            }
            items.Add(new Entry(title, null, children.ToArray(), pixels));
        }

        private static void CheckDepth(int depth)
        {
            if (depth > BookmarkTree.MaxDepth)
                throw new InvalidDataException($"最多支持 {BookmarkTree.MaxDepth} 层书签分组。");
        }

        internal Entry[] ReadXbel(Stream input)
        {
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = MaxBytes
            });
            reader.MoveToContent();
            if (reader.LocalName != "xbel" || reader.GetAttribute("version") is not (null or "1.0"))
                throw new InvalidDataException("请选择 XBEL 1.0 格式的 XML 书签文件。");

            // Read one level at a time and skip metadata without building an arbitrary XML tree.
            List<Entry> ReadChildren(int depth, out string? title)
            {
                CheckDepth(depth);
                var entries = new List<Entry>();
                title = null;
                bool empty = reader.IsEmptyElement;
                reader.ReadStartElement();
                if (empty) return entries;
                while (reader.MoveToContent() == XmlNodeType.Element)
                {
                    switch (reader.LocalName)
                    {
                        case "title":
                            title = reader.ReadElementContentAsString();
                            break;
                        case "folder":
                            int before = Unsupported;
                            string? icon = reader.GetAttribute("data-yl-icon");
                            var children = ReadChildren(depth + 1, out var label);
                            AddFolder(entries, label, children, before, icon);
                            break;
                        case "bookmark":
                            var bookmark = (XElement)XNode.ReadFrom(reader);
                            AddLink(entries, (string?)bookmark.Attribute("href"),
                                (string?)bookmark.Element(bookmark.Name.Namespace + "title"));
                            break;
                        case "alias":
                            Unsupported++;
                            reader.Skip();
                            break;
                        default:
                            reader.Skip();
                            break;
                    }
                }
                reader.ReadEndElement();
                return entries;
            }
            var items = ReadChildren(0, out _);
            reader.MoveToContent();
            return items.ToArray();
        }

        // Only Netscape bookmark lists, not arbitrary web pages. Quoted attributes
        // may span lines and contain '>'. Never render the document or fetch icons.
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant |
            RegexOptions.NonBacktracking;
        private static readonly Regex Tags = new(
            """<!--.*?-->|<(?<tag>/?[a-z][a-z0-9:-]*)\b(?<attrs>(?:[^<>"']|"[^"]*"|'[^']*')*)>""",
            Options | RegexOptions.Singleline);
        private static readonly Regex Attributes = new(
            """(?<name>[^\s="'<>]+)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s"'<>]+))""", Options);

        private static string? Attribute(string attributes, string name)
        {
            foreach (Match attr in Attributes.Matches(attributes))
                if (attr.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return WebUtility.HtmlDecode(attr.Groups["value"].Value);
            return null;
        }

        internal Entry[] ReadHtml(Stream input)
        {
            using var reader = new StreamReader(input, new UTF8Encoding(false, true));
            string html = reader.ReadToEnd();
            var match = Tags.Match(html);
            static InvalidDataException Invalid() => new("HTML 书签结构不完整，请选择浏览器或 YL-Explorer 导出的书签文件。");

            List<Entry> ReadList(int depth)
            {
                CheckDepth(depth);
                var entries = new List<Entry>();
                string? folder = null, icon = null;
                while (match.Success)
                {
                    var token = match;
                    match = token.NextMatch();
                    string tag = token.Groups["tag"].Value.ToUpperInvariant();
                    if (tag is "SCRIPT" or "STYLE") throw Invalid();
                    if (tag == "/DL" && folder == null) return entries;
                    if (tag == "DL" && folder != null)
                    {
                        int before = Unsupported;
                        var children = ReadList(depth + 1);
                        AddFolder(entries, folder, children, before, icon);
                        folder = null;
                        continue;
                    }
                    if (tag is "DL" or "/DL" or "/A" or "/H3") throw Invalid();
                    if (tag is not ("A" or "H3")) continue;
                    if (folder != null || !match.Success ||
                        !match.Groups["tag"].Value.Equals("/" + tag, StringComparison.OrdinalIgnoreCase)) throw Invalid();
                    string name = WebUtility.HtmlDecode(html[(token.Index + token.Length)..match.Index]);
                    match = match.NextMatch();
                    if (tag == "H3")
                    {
                        folder = name;
                        icon = Attribute(token.Groups["attrs"].Value, "data-yl-icon");
                    }
                    else AddLink(entries, Attribute(token.Groups["attrs"].Value, "href"), name);
                }
                throw Invalid();
            }

            while (match.Success && !match.Groups["tag"].Value.Equals("DL", StringComparison.OrdinalIgnoreCase))
            {
                if (match.Groups["tag"].Value.Equals("script", StringComparison.OrdinalIgnoreCase)) throw Invalid();
                match = match.NextMatch();
            }
            if (!match.Success) throw Invalid();
            match = match.NextMatch();
            var roots = ReadList(0);
            while (match.Success)
            {
                if (match.Groups["tag"].Value.ToUpperInvariant() is "DL" or "/DL" or "H3" or "A") throw Invalid();
                match = match.NextMatch();
            }
            return roots.ToArray();
        }
    }
}
