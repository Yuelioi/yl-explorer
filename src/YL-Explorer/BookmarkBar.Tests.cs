using System.Text.Json;

namespace YLExplorer;

internal sealed partial class BookmarkBar
{
    internal void SmokeTest(string scratch)
    {
        var favorites = Root.Children!;
        if (favorites.Count != 0) throw new InvalidOperationException("Run bookmark tests with an empty list.");
        string stateFile = Path.Combine(scratch, $"bookmarks-{Guid.NewGuid():N}.json");
        try
        {
            CheckGroupPicture(scratch);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            AddFolders([scratch, windows, Environment.SystemDirectory, scratch + Path.DirectorySeparatorChar, stateFile], Root, 0);
            if (favorites.Count != 3 || favorites[0].Path != scratch)
                throw new InvalidOperationException("Bookmark drop accepted duplicates or invalid paths.");
            var project = favorites[0];
            project.Name = "项目 & 资料";
            var work = new Favorite("", "开发", []) { Picture = GroupPicture.Encode(groupIcon) };
            favorites.Insert(0, work);
            Width = 920;
            CreateControl();
            RefreshItems();
            PerformLayout();
            var bounds = Items[0].Bounds;
            if (Hit(bounds.Left + bounds.Width / 2).Parent != work ||
                Hit(bounds.Left).Slot != 0 || Hit(bounds.Right - 1).Slot != 1)
                throw new InvalidOperationException("Group drop and insert edges must remain distinct.");
            MoveBookmark(project, work);
            MoveBookmark(favorites[^1], work);
            if (favorites.Count != 2 || work.Children!.Count != 2)
                throw new InvalidOperationException("Bookmarks did not join the requested group.");
            MoveBookmark(work, Root, 2);
            work.Name = "工作";
            Commit();
            if (favorites[0].Path != windows || favorites[1].Name != "工作" ||
                work.Children[0].Path != scratch || work.Children[0].Name != "项目 & 资料")
                throw new InvalidOperationException("Reordering or renaming a group changed its members.");
            var nested = new Favorite("", "子组", []);
            var empty = new Favorite("", "空组", []);
            work.Children.AddRange([nested, empty]);
            if (Tree.Move(work, nested) || Tree.Move(work, work))
                throw new InvalidOperationException("Allowed recursive bookmark groups.");
            AddTab(new Favorite(Environment.SystemDirectory, "系统"), nested);
            if (Tree.Count != 3 || nested.Children!.Count != 1 || work.Children.Count != 3)
                throw new InvalidOperationException("Dropping a tab duplicated an existing bookmark.");
            MoveBookmark(project, nested);
            MoveBookmark(project, work, 0);
            if (work.Children[0] != project || Tree.Parent(project) != work)
                throw new InvalidOperationException("Moving a bookmark to its parent lost its position.");
            CheckMenuMoves(work, project, nested, empty);
            string? opened = null;
            string[] group = [];
            bool newTab = false;
            OpenRequested += (path, requested) => (opened, newTab) = (path, requested);
            OpenGroupRequested += paths => group = paths;
            bool toggled = false;
            using var menu = new ContextMenuStrip();
            var book = new ToolStripMenuItem();
            menu.Items.Add(book);
            FillBookmarks(book, menu, scratch, () => toggled = true);
            book.DropDownItems[0].PerformClick();
            var section = book.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.HasDropDownItems);
            section.DropDownItems[0].PerformClick();
            section.DropDownItems[section.DropDownItems.Count - 1].PerformClick();
            if (!toggled || opened != scratch || newTab || !group.SequenceEqual([scratch, Environment.SystemDirectory]))
                throw new InvalidOperationException("The bookmarks menu did not use the current groups");
            Options = Options with { OpenBookmarksInNewTab = true };
            section.DropDownItems[0].PerformClick();
            if (!newTab || opened != scratch)
                throw new InvalidOperationException("Grouped bookmark ignored the new tab preference");
            Items[0].PerformClick();
            if (!newTab || opened != windows)
                throw new InvalidOperationException("Toolbar bookmark ignored the new tab preference");
            using (var side = new Sidebar(this, false))
            {
                var node = side.RootNode.Nodes[1];
                opened = null;
                side.Activate(node);
                if (opened != null || !node.IsExpanded)
                    throw new InvalidOperationException("Opening a bookmark group should only expand it");
                side.Activate(node.Nodes[0]);
                if (!newTab || opened != scratch)
                    throw new InvalidOperationException("Sidebar bookmark ignored the new tab preference");
            }
            Options = Options with { OpenBookmarksInNewTab = false };
            Items[0].PerformClick();
            if (newTab) throw new InvalidOperationException("Disabling the bookmark preference did not take effect");
            Open(project, true);
            if (!newTab || opened != scratch)
                throw new InvalidOperationException("Explicit new tab request was ignored");
            var state = new Workspace([], 0, favorites.ToArray(), ShowBookmarks: false, ShowPreview: false,
                PreviewWidth: 430, NavigationWidth: 230);
            state.Save(stateFile);
            var (loaded, recovered) = Workspace.Read(stateFile);
            if (recovered || JsonSerializer.Serialize(favorites) != JsonSerializer.Serialize(loaded.Favorites) ||
                loaded.ShowBookmarks || loaded.ShowPreview ||
                loaded.PreviewWidth != 430 || loaded.NavigationWidth != 230)
                throw new InvalidOperationException("Bookmark groups or pane settings were not saved.");
            CheckBookmarkBackup(stateFile, scratch);
            var conflict = new Favorite("", nested.Name, []);
            favorites.Add(conflict);
            if (Tree.Move(nested, Root) || Tree.Dissolve(work) || Tree.Parent(nested) != work)
                throw new InvalidOperationException("Conflicting groups were merged or partially moved.");
            favorites.Remove(conflict);
            using (var moveMenu = SaveTabMenu(project)) moveMenu.DropDownItems[0].PerformClick();
            if (Tree.Parent(project) != Root || work.Children.Contains(project))
                throw new InvalidOperationException("The tab menu did not move the bookmark back to the bar.");
            project.Name = "临时";
            if (!Tree.Dissolve(work) || !Tree.Dissolve(nested) || !Tree.Dissolve(empty))
                throw new InvalidOperationException("Could not dissolve bookmark groups.");
            Remove(favorites[0]);
            if (favorites.Count != 2 || favorites.Any(f => f.IsGroup) || favorites.All(f => f.Name != "临时"))
                throw new InvalidOperationException("Removing a group changed a bookmark.");
            var flat = new { Tabs = Array.Empty<SavedTab>(), Selected = 0, Favorites = new object[] {
                new { Path = scratch, Name = "资料", Group = "项目" },
                new { Path = windows, Name = "系统" },
                new { Path = Environment.SystemDirectory, Name = "工具", Group = "项目" } } };
            File.WriteAllText(stateFile, JsonSerializer.Serialize(flat));
            var migrated = Workspace.Read(stateFile);
            if (migrated.Recovered || migrated.State.Favorites.Length != 2 ||
                migrated.State.Favorites[0].Name != "项目" || migrated.State.Favorites[1].Path != windows ||
                !migrated.State.Favorites[0].Locations().SequenceEqual([scratch, Environment.SystemDirectory]))
                throw new InvalidOperationException("Flat bookmark conversion lost order or membership.");
            migrated.State.Save(stateFile);
            if (File.ReadAllText(stateFile).Contains("\"Group\"") ||
                !Workspace.Read(stateFile).State.Favorites[0].Locations().SequenceEqual([scratch, Environment.SystemDirectory]))
                throw new InvalidOperationException("Workspace did not persist the converted tree.");
        }
        finally { File.Delete(stateFile); File.Delete(stateFile + ".bak"); }
    }

    private void CheckMenuMoves(Favorite work, Favorite project, Favorite nested, Favorite empty)
    {
        // Work starts with [project, nested, empty]. Exercise both sides of a
        // group, the middle, and moving back out of the submenu.
        var before = MenuTarget(work, 1, 1, 24);
        var after = MenuTarget(work, 1, 22, 24);
        var inside = MenuTarget(work, 2, 12, 24);
        if (before != (work, 1) || after != (work, 2) || inside != (empty, null))
            throw new InvalidOperationException("Group insertion and nesting targets overlap.");
        MoveBookmark(project, after.Parent, after.Slot);
        if (!work.Children!.SequenceEqual([nested, project, empty]))
            throw new InvalidOperationException("Menu reorder did not account for the source slot.");
        MoveBookmark(project, inside.Parent, inside.Slot);
        MoveBookmark(work, empty);
        if (Tree.Parent(work) != Root || Tree.Parent(project) != empty)
            throw new InvalidOperationException("A group drop lost its parent or allowed a cycle.");
        MoveBookmark(project, Root, 0);
        if (Root.Children![0] != project || empty.Children!.Count != 0)
            throw new InvalidOperationException("Dragging out of a group did not preserve the empty group.");
        MoveBookmark(project, work, 0);
    }

    private static void CheckGroupPicture(string scratch)
    {
        string ico = Path.Combine(scratch, "图标.ico"), png = Path.ChangeExtension(ico, ".png");
        try
        {
            using var icon = SystemIcons.GetStockIcon(StockIconId.Lock, 32);
            using (var output = File.Create(ico)) icon.Save(output);
            using var image = icon.ToBitmap();
            image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            foreach (string file in new[] { ico, png })
            {
                byte[] pixels = GroupPicture.FromFile(file);
                File.Delete(file);
                using var decoded = GroupPicture.Decode(pixels);
                if (pixels.All(b => b == 0) || decoded.Width != 32 || decoded.Height != 32)
                    throw new InvalidOperationException("Imported icon lost its pixels");
            }
        }
        finally { File.Delete(ico); File.Delete(png); }
    }

    private void CheckBookmarkBackup(string file, string scratch)
    {
        CheckExchange(file);
        BookmarkBackup.Export(Tree, file);
        var restored = new BookmarkTree([]);
        var plan = BookmarkBackup.Preview(restored, file);
        if (restored.Root.Children!.Count != 0 || plan.Bookmarks != 3 || plan.Groups != 3)
            throw new InvalidOperationException("Import preview changed the destination or miscounted items.");
        plan.Apply(() => { });
        if (JsonSerializer.Serialize(restored.Root) != JsonSerializer.Serialize(Tree.Root) ||
            BookmarkBackup.Preview(restored, file).Additions.Count != 0)
            throw new InvalidOperationException("Backup changed names, order, nesting or empty groups.");

        var original = new Favorite(scratch + Path.DirectorySeparatorChar, "保留原名");
        var group = new Favorite("", "工作", []);
        var target = new BookmarkTree([original, group]);
        var merge = BookmarkBackup.Preview(target, file);
        if (merge.Skipped != 1 || merge.Bookmarks != 2 || merge.Groups != 2)
            throw new InvalidOperationException("Merge did not match existing paths and groups.");
        try { merge.Apply(() => throw new IOException()); }
        catch (IOException) { }
        if (target.Count != 1 || group.Children!.Count != 0)
            throw new InvalidOperationException("Failed save left partial bookmarks.");
        BookmarkBackup.Preview(target, file).Apply(() => { });
        if (target.Find(scratch) != original || original.Name != "保留原名" || group.Children.Count != 2)
            throw new InvalidOperationException("Import replaced a bookmark or duplicated a group.");

        File.WriteAllText(file, """{"format":"YL-Explorer.Bookmarks","version":1,"items":[{"name":"坏路径","path":"relative"}]}""");
        try { BookmarkBackup.Preview(target, file); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Accepted a relative bookmark.");
    }

    private static void CheckExchange(string file)
    {
        var source = new BookmarkTree([
            new("", "项目 & <资料>", [
                new(@"D:\文档\100%20 + # &", @"引号 "" 和中文"),
                new(@"\\nas\shared\视频", "共享目录"), new("", "空组", [])]),
            new(ExplorerPane.ThisPc, "此电脑"), new(@"E:\", "磁盘")]);
        using var picture = GroupImage(32);
        source.Root.Children![0].Picture = GroupPicture.Encode(picture);
        foreach (var extension in new[] { ".html", ".xml" })
        {
            string path = file + extension;
            try
            {
                BookmarkBackup.Export(source, path);
                var copy = new BookmarkTree([]);
                BookmarkBackup.Preview(copy, path).Apply(() => { });
                if (JsonSerializer.Serialize(source.Root) != JsonSerializer.Serialize(copy.Root))
                    throw new InvalidOperationException($"Bookmark {extension} round trip changed a group or path.");

                File.WriteAllText(path, extension == ".html" ?
                    """
                    <!DOCTYPE NETSCAPE-Bookmark-file-1>
                    <DL><p><DT><H3 ADD_DATE="1">收藏</H3>
                    <DL><p><DT><a data-x=">" href='file:///D:/test%20folder' ICON="data:,">A &amp; B</a>
                    <DT><A HREF="https://example.org/">网页</A></DL><p></DL><p>
                    """ :
                    """
                    <!DOCTYPE xbel SYSTEM "https://example.invalid/xbel.dtd">
                    <xbel version="1.0"><folder><title>收藏</title>
                    <bookmark href="file:///D:/test%20folder"><title>A &amp; B</title></bookmark>
                    <bookmark href="https://example.org/"><title>网页</title></bookmark></folder></xbel>
                    """);
                var mixed = new BookmarkTree([]);
                var plan = BookmarkBackup.Preview(mixed, path);
                plan.Apply(() => { });
                if (plan.Unsupported != 1 || plan.Bookmarks != 1 || plan.Groups != 1 ||
                    mixed.Find(@"D:\test folder")?.Name != "A & B")
                    throw new InvalidOperationException($"Mixed {extension} bookmark import failed.");

                File.WriteAllText(path, extension == ".html" ? "<DL><DT><H3>未完成</H3>" : "<xbel><folder>");
                try { BookmarkBackup.Preview(mixed, path); }
                catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException) { continue; }
                throw new InvalidOperationException($"Truncated {extension} backup accepted.");
            }
            finally { File.Delete(path); }
        }
    }
}
