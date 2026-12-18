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
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            AddFolders([scratch, windows, Environment.SystemDirectory, scratch + Path.DirectorySeparatorChar, stateFile], Root, 0);
            if (favorites.Count != 3 || favorites[0].Path != scratch)
                throw new InvalidOperationException("Bookmark drop accepted duplicates or invalid paths.");
            var project = favorites[0];
            project.Name = "项目 & 资料";
            var work = new Favorite("", "开发", []);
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
            string? opened = null;
            string[] group = [];
            OpenRequested += (path, _) => opened = path;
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
            if (!toggled || opened != scratch || !group.SequenceEqual([scratch, Environment.SystemDirectory]))
                throw new InvalidOperationException("The bookmarks menu did not use the current groups");
            var state = new Workspace([], 0, favorites.ToArray(), ShowBookmarks: false, ShowPreview: false,
                PreviewWidth: 430, NavigationWidth: 230);
            state.Save(stateFile);
            var (loaded, recovered) = Workspace.Read(stateFile);
            if (recovered || JsonSerializer.Serialize(favorites) != JsonSerializer.Serialize(loaded.Favorites) ||
                loaded.ShowBookmarks || loaded.ShowPreview ||
                loaded.PreviewWidth != 430 || loaded.NavigationWidth != 230)
                throw new InvalidOperationException("Bookmark groups or pane settings were not saved.");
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
}
