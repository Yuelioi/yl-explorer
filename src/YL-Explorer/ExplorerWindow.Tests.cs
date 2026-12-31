using System.IO.Compression;
using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private static async Task TestSelectLaunch(string scratch)
    {
        var parent = Directory.CreateDirectory(Path.Combine(scratch, "定位 测试")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(parent, "项目,二")).FullName;
        var file = Path.Combine(parent, "样例, 1.txt");
        File.WriteAllText(file, "sample");
        if (!ShellFolder.TryParseSelect(["/SELECT," + file], out var first) || first != file ||
            !ShellFolder.TryParseSelect(["/select,", folder + Path.DirectorySeparatorChar], out var second) ||
            second != folder || ShellFolder.TryParseSelect(["/select,"], out _) ||
            ShellFolder.TryParseSelect(["/select,", file, folder], out _))
            throw new InvalidOperationException("Explorer /select parsing failed");

        string state = Path.Combine(scratch, "select.json");
        (Workspace.Empty with { Tabs = [new(parent, false)], ShowPreview = false }).Save(state);
        using var session = new ExplorerSession(state, true);
        session.Start([first], LaunchMode.Select);
        var window = session.Windows.Single();
        await ExpectPath(window.Active!, parent);
        await WaitUntil(() => Same(window.Active?.SelectedFile(), file), "Startup did not select the file");
        if (!session.Receive(second, LaunchMode.Select))
            throw new InvalidOperationException("Folder reveal request rejected");
        await WaitUntil(() => Same(window.Active?.SelectedFolder(), folder), "Did not select the folder in its parent");
        if (window.TabCount != 1) throw new InvalidOperationException("Reveal duplicated the parent tab");
        window.AcceptLaunch(folder);
        await ExpectPath(window.Active!, folder);
        session.ExitAll();

        var secondary = Workspace.Empty with { Tabs = [new(parent, false)], ShowPreview = false };
        (secondary with { Tabs = [new(folder, false)], OtherWindows = [secondary.Window()] }).Save(state);
        using var restored = new ExplorerSession(state, true);
        restored.Start([first], LaunchMode.Select);
        var owner = restored.Windows.Single(w => w.HasLocation(parent));
        await WaitUntil(() => Same(owner.Active?.SelectedFile(), file), "Restored window lost the selection");
        if (restored.Windows.Count != 2 || restored.Windows.Any(w => w.TabCount != 1))
            throw new InvalidOperationException("Startup duplicated the parent in another window");
        restored.ExitAll();
    }

    private void TestWindowFrame()
    {
        // WinForms may keep the last caption command as the default after a tray restore.
        // Its visual state must not depend on that flag, in either theme or at any DPI.
        foreach (Button button in new[] { minimize, maximize, closeWindow })
        {
            using var normal = new Bitmap(button.Width, button.Height);
            using var asDefault = new Bitmap(button.Width, button.Height);
            button.NotifyDefault(false);
            button.DrawToBitmap(normal, button.ClientRectangle);
            button.NotifyDefault(true);
            try { button.DrawToBitmap(asDefault, button.ClientRectangle); }
            finally { button.NotifyDefault(false); }
            for (int y = 0; y < normal.Height; y++)
                for (int x = 0; x < normal.Width; x++)
                    if (normal.GetPixel(x, y) != asDefault.GetPixel(x, y))
                        throw new InvalidOperationException($"Unexpected default highlight on {button.AccessibleName}");
        }
        var original = Bounds;
        string? normalHint = tips.GetToolTip(maximize);
        if (string.IsNullOrWhiteSpace(normalHint) || normalHint != maximize.AccessibleName)
            throw new InvalidOperationException("Missing or inconsistent window action hint");
        for (int i = 0; i < 2; i++)
        {
            maximize.PerformClick();
            if (WindowState != FormWindowState.Maximized ||
                !Screen.FromHandle(Handle).WorkingArea.Contains(RectangleToScreen(ClientRectangle)))
                throw new InvalidOperationException("Maximizing covered the taskbar or left window controls off screen");
            if (string.IsNullOrWhiteSpace(maximize.AccessibleName) || maximize.AccessibleName == normalHint ||
                tips.GetToolTip(maximize) != maximize.AccessibleName)
                throw new InvalidOperationException("Maximizing left a stale window action hint");
            maximize.PerformClick();
            if (WindowState != FormWindowState.Normal || Bounds != original)
                throw new InvalidOperationException($"Window restoration changed the frame from {original} to {Bounds}");
            if (maximize.AccessibleName != normalHint || tips.GetToolTip(maximize) != normalHint)
                throw new InvalidOperationException("Restoring left a stale window action hint");
        }
        if (PointToScreen(Point.Empty).Y != Top || strip.Right > minimize.Left ||
            closeWindow.Right > ClientSize.Width || strip.Height > layout.Top ||
            FrameHit(new Point(maximize.Left + maximize.Width / 2, maximize.Height / 2)) != HitMaxButton)
            throw new InvalidOperationException("Tab strip is not sharing the caption with usable window controls");
    }

    private static async Task TestCustomIcon(string scratch)
    {
        string path = Directory.CreateDirectory(Path.Combine(scratch, "自定义图标")).FullName;
        string ini = Path.Combine(path, "desktop.ini");
        try
        {
            File.WriteAllText(ini, $"[.ShellClassInfo]\r\nIconResource={Application.ExecutablePath},0\r\n",
                System.Text.Encoding.Unicode);
            File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            using var bar = new BookmarkBar([new(path, "项目"), new(scratch, "普通"),
                new(ExplorerPane.ThisPc.ToLowerInvariant(), "电脑"), new(ShellItems.RecycleBin, "回收站"),
                new("::{00000000-0000-0000-0000-000000000000}", "未知位置")]);
            using var strip = new TabStrip { Size = new Size(640, 36) };
            strip.RefreshTabs([("旧标签", scratch, false, false)], 0);
            strip.RefreshTabs([("项目", path, true, false)], 0);
            var button = strip.Controls.OfType<Button>().Single(c => c.Text == "项目");
            byte[] Pixels(Image? image) => image == null ? [] : GroupPicture.Encode(image);
            await WaitUntil(() =>
            {
                var expected = Pixels(bar.Items[0].Image);
                return !expected.SequenceEqual(Pixels(bar.Items[1].Image)) && expected.SequenceEqual(Pixels(button.Image));
            }, "A pinned tab and bookmark did not receive the same custom Shell icon");
            strip.RefreshTabs([("电脑", ExplorerPane.ThisPc, false, false)], 0);
            var computer = strip.Controls.OfType<Button>().Single(c => c.Text == "电脑");
            await WaitUntil(() =>
            {
                var pc = Pixels(bar.Items[2].Image);
                var bin = Pixels(bar.Items[3].Image);
                var folder = Pixels(bar.Items[4].Image);
                return pc.Length > 0 && bin.Length > 0 && pc.SequenceEqual(Pixels(computer.Image)) &&
                    !pc.SequenceEqual(folder) && !bin.SequenceEqual(folder) && !bin.SequenceEqual(pc);
            }, "System bookmarks did not receive their distinct Shell icons");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Directory);
            if (File.Exists(ini)) { File.SetAttributes(ini, FileAttributes.Normal); File.Delete(ini); }
            Directory.Delete(path);
        }
    }

    private async Task TestAddressNavigation(string scratch)
    {
        var pane = OpenTab(scratch, false)!;
        await ExpectPath(pane, scratch);
        TestNavigationText();
        TestTabOverflow();
        int original = selected;
        var draft = find.Controls.OfType<TextBox>().Single();
        draft.Text = "尚未提交 & 文档";
        Select(0);
        if (find.Query != "" || CaptureWorkspace().Tabs[original].Query != null)
            throw new InvalidOperationException("Search draft leaked into a different tab or saved state");
        Select(original);
        if (find.Query != "尚未提交 & 文档")
            throw new InvalidOperationException("Switching tabs discarded an unfinished search");
        draft.Clear();
        if (left.Panel1Collapsed || navigation.Bounds != left.Panel1.ClientRectangle || left.Panel1.Controls.Count != 1)
            throw new InvalidOperationException("Extra controls displaced the native navigation tree");
        var letter = Path.GetPathRoot(Environment.SystemDirectory)!;
        var second = OpenTab(ExplorerPane.ThisPc, false)!;
        await ExpectPath(second, ExplorerPane.ThisPc);
        var drives = crumbs.DriveMenu().Items.OfType<ToolStripMenuItem>().ToArray();
        if (!drives.Select(d => (string)d.Tag!).SequenceEqual(Directory.GetLogicalDrives(), StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("The path menu does not match Windows drives");
        var disk = drives.Single(b => Same((string)b.Tag!, letter));
        if (drives.Any(d => d.Checked)) throw new InvalidOperationException("This PC inherited a drive selection");
        await WaitUntil(() => (ModifierKeys & Keys.Control) == 0, "Ctrl is held during the same-tab drive test");
        disk.PerformClick();
        await ExpectPath(second, letter);
        string? CheckedDrive() => crumbs.DriveMenu().Items.OfType<ToolStripMenuItem>().SingleOrDefault(b => b.Checked)?.Tag as string;
        if (!Same(CheckedDrive(), letter)) throw new InvalidOperationException("Address menu lost the current drive");
        await WaitUntil(() => Same(navigation.SelectedLocation(), letter),
            "Selecting a drive did not synchronize the folder view and navigation tree");
        int driveTab = selected;
        Select(original);
        ToggleTree();
        Select(tabs.FindIndex(t => t.Location == ExplorerPane.ThisPc));
        if (TreeVisible || followTimer.Enabled || Active?.FolderPath != ExplorerPane.ThisPc)
            throw new InvalidOperationException("Switching tabs with hidden navigation queued a tree update");
        ToggleTree();
        await WaitUntil(() => Same(navigation.SelectedLocation(), ExplorerPane.ThisPc),
            "Showing navigation did not follow the active tab");
        Select(original);
        Select(driveTab);
        await WaitUntil(() => Same(navigation.SelectedLocation(), letter),
            "Rapid tab switches did not settle on the last folder");
        bool unexpectedBrowse = false;
        void OnTreeBrowse(string path, bool newTab) => unexpectedBrowse = true;
        navigation.Browse += OnTreeBrowse;
        try
        {
            navigation.Focus();
            Select(original);
            // Allow the Shell's deferred selection notification to reach the focused tree.
            await Task.Delay(350);
            if (unexpectedBrowse || Active != pane || !Same(pane.FolderPath, scratch))
                throw new InvalidOperationException("Tree synchronization navigated away from the restored folder");
        }
        finally { navigation.Browse -= OnTreeBrowse; }
        Select(tabs.Count - 1);
        if (!Same(CheckedDrive(), letter)) throw new InvalidOperationException("Restoring the tab lost its drive");
        CloseTab();
        CloseTab();
    }

    private void CheckRailLayout()
    {
        var rail = strip.Rail;
        if (!rail.Visible || layout.Left != 0 || header.Width != ClientSize.Width ||
            ribbon.Width != header.Width || (bookmarks.Visible && bookmarks.Width != header.Width) ||
            rail.Left != 0 || rail.Right != left.Left || rail.Top != header.Bottom ||
            rail.Top != left.Top || rail.Bottom != left.Bottom)
            throw new InvalidOperationException("Vertical tabs must sit beside the folders below the full-width toolbars");
        if (primaryBar.Left != rail.Right || !foldTabs.Visible || !searchTabs.Visible ||
            foldTabs.Right > searchTabs.Left || searchTabs.Right > primaryBar.Left)
            throw new InvalidOperationException("Tab controls overlap navigation or are missing above the rail");
    }

    private void TestTabOverflow()
    {
        if (TabFinder.VisibleRows(33, 0, 1090, 44) != 24 ||
            TabFinder.VisibleRows(33, 20, 437, 44) != 9 ||
            TabFinder.VisibleRows(0, 0, 0, 44) != 1 ||
            TabFinder.VisibleRows(3, 12, 900, 44) != 3 ||
            new[] { 8, 12, 20 }.Any(limit => TabFinder.VisibleRows(33, limit, 1500, 44) != limit))
            throw new InvalidOperationException("Search results ignored the configured or available space");
        using var bar = new TabStrip { Size = new Size(ScalePx(670), strip.Height) };
        var items = Enumerable.Range(1, 14).Select(i => ("素材", Path.Combine(Path.GetTempPath(),
            $"系列 {i}", "素材"), false, false)).ToArray();
        bar.RefreshTabs(items, 13);
        var visible = bar.Controls.OfType<Button>().Where(b => b.Image != null && b.Text == "素材")
            .OrderBy(b => b.Left).ToArray();
        if (visible.Length < 2 || visible.Length >= items.Length)
            throw new InvalidOperationException("Tab overflow did not preserve a visible group");
        int left = visible[0].Left;
        int target = items.Length - visible.Length;
        bar.RefreshTabs(items, target);
        if (!bar.Controls.OfType<Button>().Any(b => b.Left == left && b.AccessibleDescription == items[target].Item2))
            throw new InvalidOperationException("Selecting a visible tab moved the tab strip");
        using var owner = new ExplorerWindow([], true, LaunchMode.Open);
        owner.tabs.AddRange(items.Select(t => new FolderTab(t.Item2, false, false)));
        owner.selected = target;
        using var finder = new TabFinder(owner);
        var matches = finder.Controls.OfType<ListBox>().Single();
        var input = finder.Controls.OfType<Panel>().Single().Controls.OfType<NavigationInput>().Single();
        var entries = matches.Items.Cast<TabFinder.Match>().ToArray();
        if (entries.Length != items.Length || entries[0].Context == entries[1].Context ||
            !ReferenceEquals(matches.SelectedItem, entries[target]))
            throw new InvalidOperationException("Same-name tabs are ambiguous or select the wrong target");
        input.Text = items[0].Item2;
        if (matches.Items.Count != 1 || ((TabFinder.Match)matches.SelectedItem!).Tab != owner.tabs[0])
            throw new InvalidOperationException("Search did not find the hidden tab by path");
    }

    private void TestNavigationText()
    {
        var bar = find.Parent!;
        var search = find.Controls.OfType<TextBox>().Single();
        var normal = bar.Font;
        using var larger = new Font(normal.FontFamily, normal.Size * 2, normal.Style, normal.Unit);
        void CheckLine(TextBox box)
        {
            var host = box.Parent!;
            if (box.Height < box.Font.Height || box.Top <= 0 || box.Bottom >= host.ClientSize.Height ||
                host.Controls.OfType<Button>().Any(b => b.Visible && b.Bounds.IntersectsWith(box.Bounds)))
                throw new InvalidOperationException("Navigation text is clipped or overlaps a command");
        }
        try
        {
            // Also cover a font larger than the default row on a single 96 DPI test screen.
            foreach (var font in new[] { larger, normal })
            {
                bar.Font = font;
                crumbs.Edit();
                CheckLine(address);
                crumbs.EndEdit();
                CheckLine(search);
                search.Text = "项目文件 2026";
                CheckLine(search);
                search.Clear();
            }
        }
        finally
        {
            bar.ResetFont();
            crumbs.EndEdit();
            search.Clear();
        }
    }

    private async Task TestFileWorkflows(string scratch)
    {
        string root = Directory.CreateDirectory(Path.Combine(scratch, "项目 & 记录")).FullName;
        string sub = Directory.CreateDirectory(Path.Combine(root, "十二月")).FullName;
        string source = Path.Combine(sub, "年度方案.txt");
        File.WriteAllText(source, "留住中文预览");
        File.WriteAllText(Path.Combine(root, "周报.md"), "week");
        string copy = Directory.CreateDirectory(Path.Combine(scratch, "复制到")).FullName;
        string moved = Directory.CreateDirectory(Path.Combine(scratch, "移动到")).FullName;
        var pane = OpenTab(root, false)!;
        await ExpectPath(pane, root);
        await WaitUntil(() => pane.Count(false) == 2, "Fixture enumeration failed");
        var parts = FolderAddress.Parts(source, "年度方案").ToArray();
        if (!Same(parts[^2].Path, sub) || !Same(parts[^3].Path, root))
            throw new InvalidOperationException("Breadcrumb lost the parent folder");
        address.Text = "十二月";
        find.Controls.OfType<TextBox>().Single().Text = "目录草稿";
        NavigateAddress();
        await ExpectPath(pane, sub);
        if (find.Query != "") throw new InvalidOperationException("A draft followed navigation to a different directory");
        History(ExplorerPane.Back);
        await ExpectPath(pane, root);
        Search("方案", false);
        await WaitUntil(() => pane.Results?.Query == "方案" && pane.Count(false) == 1, "Nested native search failed");
        RunCommand(FileCommand.SelectAll, ribbon);
        await WaitUntil(() => Same(pane.SelectedFile(), source) && preview.DisplayedText.Contains("留住中文预览"),
            "Native search selection did not reach preview");
        Select(0);
        if (find.Query.Length != 0) throw new InvalidOperationException("Search query leaked to a different tab");
        Select(tabs.Count - 1);
        if (find.Query != "方案") throw new InvalidOperationException("Search box lost tab state");
        RunCommand(FileCommand.Locate, ribbon);
        await ExpectPath(pane, sub);
        await WaitUntil(() => Same(pane.SelectedFile(), source), "Locate did not select the intended item");
        History(ExplorerPane.Back);
        await WaitUntil(() => pane.Results?.Query == "方案" && Same(pane.FolderPath, root), "Back lost the search scope");
        Search("*.md", false);
        await WaitUntil(() => pane.Results?.Query == "*.md" && pane.Count(false) == 1, "Wildcard search failed");
        pane.ChangeSelection(SelectionChange.All);
        if (pane.SelectedFile() != Path.Combine(root, "周报.md")) throw new InvalidOperationException("Unexpected search result");
        if (pane.OpenSelectedDirectory()) throw new InvalidOperationException("A file was handled as a directory");
        ClearSearch();
        await WaitUntil(() => pane.Results == null && Same(pane.FolderPath, root) && pane.Count(false) == 2, "Clear search lost the folder");
        pane.ChangeSelection(SelectionChange.All);
        if (pane.Count(true) != 2) throw new InvalidOperationException("Select all failed");
        if (pane.OpenSelectedDirectory()) throw new InvalidOperationException("A multi-selection was handled as one directory");
        pane.ChangeSelection(SelectionChange.Invert);
        if (pane.Count(true) != 0) throw new InvalidOperationException("Invert all failed");
        // The item count can be ready while Shell is still resolving the individual children.
        // Exercise the same asynchronous reveal as the Locate command.
        if (Current?.Pane != pane) throw new InvalidOperationException("Clear search left the original tab");
        RevealChild(Current, sub);
        await WaitUntil(() => pane.Count(true) == 1 && Same(pane.SelectedFolder(), sub), "Folder selection failed");
        pane.ChangeSelection(SelectionChange.Invert);
        if (pane.Count(true) != 1 || !Same(pane.SelectedFile(), Path.Combine(root, "周报.md")))
            throw new InvalidOperationException("Invert selection failed");
        pane.ChangeSelection(SelectionChange.Invert);
        if (!Same(pane.SelectedFolder(), sub)) throw new InvalidOperationException("Inverting twice lost the folder");
        pane.ChangeSelection(SelectionChange.None);
        if (pane.Count(true) != 0) throw new InvalidOperationException("Clear selection failed");
        pane.ChangeSelection(SelectionChange.Invert);
        if (pane.Count(true) != 2) throw new InvalidOperationException("Inverting an empty selection missed rows");
        pane.ChangeSelection(SelectionChange.None);
        pane.ChangeView(3);
        if (pane.ViewOptions().Mode != 3) throw new InvalidOperationException("List mode was not applied");
        pane.Sort(PropertyKey.Name, true);
        pane.ChangeView(4);
        AssertSort(pane, PropertyKey.Name, 1);
        pane.Sort(PropertyKey.Modified, false);
        AssertSort(pane, PropertyKey.Modified, -1);
        pane.Group(PropertyKey.Type, true);
        pane.Group(default, true);
        pane.ChangeSelection(SelectionChange.All);
        pane.WithSelection(items =>
        {
            if (!FileOperations.Transfer(Handle, items, copy, false, undo: false))
                throw new InvalidOperationException("Copy cancelled");
        });
        pane.Navigate(copy, false);
        await ExpectPath(pane, copy);
        await WaitUntil(() => pane.Count(false) == 2, "Copied files missing");
        pane.ChangeSelection(SelectionChange.All);
        pane.WithSelection(items =>
        {
            if (!FileOperations.Transfer(Handle, items, moved, true, undo: false))
                throw new InvalidOperationException("Move cancelled");
        });
        if (!File.Exists(source) || Directory.EnumerateFileSystemEntries(copy).Any() ||
            File.ReadAllText(Path.Combine(moved, "十二月", "年度方案.txt")) != File.ReadAllText(source))
            throw new InvalidOperationException("Shell move did not preserve the source copy and nested files");
        CloseTab();
        await TestArchives(scratch, root);
        await TestWindows(scratch, root, sub);
        Directory.Delete(moved, true);
        Directory.Delete(copy, true);
        Directory.Delete(root, true);
    }

    private static async Task TestArchives(string scratch, string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "空文件夹"));
        string file = Path.Combine(scratch, "档案.zip");
        string output = Path.Combine(scratch, "解压");
        await ArchiveJob.Create([root], file, CancellationToken.None);
        File.WriteAllText(file + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
        await ArchiveJob.Extract(file, output, CancellationToken.None);
        string extracted = Path.Combine(output, Path.GetFileName(root));
        string txt = Path.Combine(extracted, "十二月", "年度方案.txt");
        if (!Directory.Exists(Path.Combine(extracted, "空文件夹")) || File.ReadAllText(txt) != "留住中文预览" ||
            !File.ReadAllText(txt + ":Zone.Identifier").Contains("ZoneId=3"))
            throw new InvalidOperationException("ZIP did not preserve names, contents, empty folders and origin");
        try { await ArchiveJob.Extract(file, output, CancellationToken.None); throw new InvalidOperationException("Existing folder overwritten"); }
        catch (IOException) { }
        Directory.Delete(output, true);
        File.Delete(file);
        try { await ArchiveJob.Create([root], file, new CancellationToken(true)); throw new InvalidOperationException("ZIP cancellation ignored"); }
        catch (OperationCanceledException) { }
        if (File.Exists(file)) throw new InvalidOperationException("Cancelled ZIP was published");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create)) zip.CreateEntry("../outside.txt");
        try { await ArchiveJob.Extract(file, output, CancellationToken.None); throw new InvalidOperationException("Unsafe ZIP was accepted"); }
        catch (InvalidDataException) { }
        if (Directory.Exists(output) || File.Exists(Path.Combine(scratch, "outside.txt")))
            throw new InvalidOperationException("Invalid archive wrote outside the destination or left partial files");
        File.Delete(file);
    }

    private static async Task TestWindows(string scratch, string root, string sub)
    {
        var stateFile = Path.Combine(scratch, "windows.json");
        using (var session = new ExplorerSession(stateFile, true))
        {
            session.Start([root], LaunchMode.Open);
            var one = session.Windows.Single();
            if (session.HasTray || !one.Visible) throw new InvalidOperationException("Tray enabled by default");
            await ExpectPath(one.Active!, root);
            if (one.guide is not { Step: 0 } tour)
                throw new InvalidOperationException("A new workspace did not start the guide");
            tour.Advance();
            one.EndGuide();
            if (!tour.IsDisposed) throw new InvalidOperationException("Skipping left the guide open");
            one.StartGuide();
            if (one.guide is not { Step: 0 } replay)
                throw new InvalidOperationException("Replaying did not restart the guide");
            var beforeGuide = one.ViewChoices;
            replay.Advance();
            replay.Advance();
            if (replay.Step != 2 || !one.ClientRectangle.Contains(replay.Bounds))
                throw new InvalidOperationException("Guide did not reach the settings step inside the frame");
            replay.Advance();
            if (one.guide != null || one.ViewChoices != beforeGuide || one.tabs.Count != 1)
                throw new InvalidOperationException("Completing the guide changed the workspace");
            var live = one.OpenTab(sub, false)!;
            await ExpectPath(live, sub);
            live.Navigate(root, false);
            await ExpectPath(live, root);
            one.DetachTab(1);
            var two = session.Windows[1];
            if (two.guide != null) throw new InvalidOperationException("A detached window repeated the guide");
            if (one.tabs.Count != 1 || two.Active != live || !live.HasNativeView() || live.FindForm() != two)
                throw new InvalidOperationException("Detaching did not transfer the live shell view");
            two.History(ExplorerPane.Back);
            await ExpectPath(live, sub);
            one.SavePreferences(one.Options, one.ViewChoices with { BookmarksOnLeft = true });
            two.ToggleFavorite();
            if (!one.favorites.Any(f => Same(f.Path, sub))) throw new InvalidOperationException("Bookmarks were not shared");
            if (one.sidebar == null || !one.sidebar.Visible || one.bookmarks.Visible ||
                one.sidebar.RootNode.Nodes.Count != 1 || one.sidebar.RootNode.Nodes[0].Tag != two.bookmarks.Tree.Find(sub) ||
                two.sidebar != null || !two.bookmarks.Visible)
                throw new InvalidOperationException("Side and top bookmarks did not share the same entry");
            one.PositionRows(0);
            var side = one.sidebar;
            int expandedTop = one.navigation.Top;
            side.RootNode.Collapse();
            if (!one.bookmarkLayout.Collapsed || one.navigation.Top != expandedTop - side.ItemHeight)
                throw new InvalidOperationException("Collapsing bookmarks did not release their rows to the Shell");
            side.RootNode.Expand();
            if (one.bookmarkLayout.Collapsed || one.navigation.Top != expandedTop)
                throw new InvalidOperationException("Expanding bookmarks displaced the Shell tree");
            one.ToggleTree();
            if (one.navigation.Visible || side.Visible || !one.left.Panel1Collapsed || one.BookmarksVisible ||
                one.CaptureWorkspace().ShowTree || !one.CaptureWorkspace().ShowBookmarks)
                throw new InvalidOperationException("Hiding navigation must collapse the whole pane and retain bookmark preferences");
            one.ToggleTree();
            if (!one.navigation.Visible || !side.Visible || !side.RootNode.IsExpanded || one.navigation.Top != expandedTop)
                throw new InvalidOperationException("Restoring navigation lost the expanded bookmarks");
            // Keep a short Shell tree underneath a bookmark wider than the viewport.
            var roots = Enum.GetValues<NavigationItem>().Aggregate((a, b) => a | b);
            one.navigation.Configure(roots & ~NavigationItem.Computer, false);
            await WaitUntil(() => one.navigation.ScrollMetrics().Count > 0, "Expected a visible Shell row");
            int origin = side.Left;
            var wideGroup = new Favorite("", new string('宽', Favorite.MaxGroupLength), []);
            one.favorites.Add(wideGroup);
            one.bookmarks.Commit();
            var bar = one.treeAcross!;
            int distance = bar.Maximum + 1 - bar.LargeChange;
            if (distance <= 1 || !bar.Visible || one.navigation.Top >= bar.Top)
                throw new InvalidOperationException("The shared sidebar did not show both trees and a horizontal bar");
            foreach (int x in new[] { distance / 2, distance, 0 })
            {
                bar.Value = x;
                if (origin - side.Left != x || one.navigation.ScrollMetrics().Column - one.navigation.Left != x)
                    throw new InvalidOperationException("Horizontal scrolling separated the bookmarks and Shell tree");
            }
            one.favorites.Remove(wideGroup);
            one.navigation.Configure(roots, false);
            int originalCount = one.favorites.Count;
            int extra = one.left.Panel1.Height / side.ItemHeight + 4;
            for (int i = 0; i < extra; i++)
                one.favorites.Add(new Favorite("", i == extra - 1 ? new string('宽', Favorite.MaxGroupLength) : $"Group {i}", []));
            one.bookmarks.Commit();
            if (one.treeAcross is not { Visible: true } across || across.Bottom > one.left.Panel1.Height)
                throw new InvalidOperationException("Long bookmarks did not expose a reachable horizontal scrollbar");
            one.PositionRows(int.MaxValue);
            if (one.treeScroll is not { Visible: true } || side.Top >= 0 || side.Bottom > across.Top)
                throw new InvalidOperationException("Last bookmark could not be scrolled into view");
            across.Value = across.Maximum - across.LargeChange + 1;
            if (side.Left >= 0 || side.Left + side.RootNode.Nodes[^1].Bounds.Right > across.Right)
                throw new InvalidOperationException("Horizontal scrolling failed to expose the end of a long bookmark");
            one.favorites.RemoveRange(originalCount, extra);
            one.bookmarks.Commit();
            if (one.treeScroll.Visible || side.Top < 0 || across.Visible || side.Left < 0 ||
                one.navigation.Left != 0 || one.navigation.ScrollMetrics().Column != 0)
                throw new InvalidOperationException("Removing bookmarks left the root off screen");
            one.navigation.Configure(one.Options.HiddenNavigationItems, one.Options.ExpandComputer);
            const Keys bookmarkKey = Keys.Control | Keys.Shift | Keys.B;
            if (!one.HandleShortcut(bookmarkKey) || one.sidebar != null || !one.navigation.Visible || one.bookmarks.Visible ||
                !one.bookmarkLayout.OnLeft || !two.bookmarks.Visible)
                throw new InvalidOperationException("Hiding side bookmarks displaced the folder tree");
            if (!one.HandleShortcut(bookmarkKey) || one.sidebar == null || !one.sidebar.Visible || one.bookmarks.Visible)
                throw new InvalidOperationException("Showing bookmarks lost their side placement");
            one.OpenBookmarkGroup([root, sub, sub]);
            if (one.tabs.Count != 2 || one.Current?.Location != root || one.tabs[1].Pane != null)
                throw new InvalidOperationException("Bookmark group did not deduplicate and open additional tabs lazily");
            one.CloseRange(0, true);
            if (one.tabs.Count != 1) throw new InvalidOperationException("Close right left a tab open");
            var inPlace = one.Active;
            one.SavePreferences(one.Options, one.ViewChoices with { TabsOnLeft = true });
            if (!one.strip.Rail.Visible || one.strip.NewTabButton.Parent != one.strip.Rail ||
                one.Active != inPlace || two.strip.Rail.Visible)
                throw new InvalidOperationException("Moving tabs changed the current folder or another window");
            one.CheckRailLayout();
            bool wasCollapsed = one.ribbon.Collapsed;
            one.ribbon.SetCollapsed(!wasCollapsed);
            one.CheckRailLayout();
            one.ribbon.SetCollapsed(wasCollapsed);
            one.SetTabLayout(new TabLayout(true, false, 213));
            var expandedWidth = one.strip.Rail.Width;
            one.ToggleTabRail();
            if (one.strip.Rail.Width >= expandedWidth || one.Active != inPlace || !one.strip.Rail.Visible)
                throw new InvalidOperationException("Collapsing tabs did not preserve the current view and icon rail");
            one.CheckRailLayout();
            one.ToggleTabRail();
            if (one.strip.Rail.Width != expandedWidth || one.Active != inPlace)
                throw new InvalidOperationException("Expanding tabs did not restore the chosen rail width");
            one.ToggleTabRail();
            two.TransferTab(0, one, 0);
            if (session.Windows.Count != 1 || one.Active != live || !live.HasNativeView() || live.FindForm() != one)
                throw new InvalidOperationException("Merging closed the destination or destroyed the view");
            void CheckRailRows()
            {
                var rows = one.strip.Rail.Controls.OfType<Button>()
                    .Where(b => b.AccessibleDescription != null).OrderBy(b => b.Top).ToArray();
                if (one.sidebar == null || rows.Length != one.tabs.Count ||
                    rows.Any(b => b.Height != one.sidebar.ItemHeight) ||
                    rows.Zip(rows.Skip(1)).Any(pair => pair.First.Bottom != pair.Second.Top))
                    throw new InvalidOperationException("Vertical tabs must be contiguous and match the navigation rows");
            }
            CheckRailRows();
            one.ToggleTabRail();
            CheckRailRows();
            one.ToggleTabRail();
            one.NewWindow();
            var other = session.Windows[1];
            await ExpectPath(other.Active!, sub);
            other.SavePreferences(other.Options, other.ViewChoices with { BookmarksOnLeft = false, TabsOnLeft = false });
            other.ribbon.SetCollapsed(true);
            other.ToggleDetails();
            other.OpenTab(root, false, query: "方案");
            await WaitUntil(() => other.Active?.Results?.Query == "方案" && other.Active.Count(false) == 1,
                "New tab search did not retain its scope");
            one.SavePreferences(one.Options with { MinimizeToTray = true, CloseToTray = true, StartInTray = true },
                one.ViewChoices);
            one.maximize.PerformClick();
            one.minimize.PerformClick();
            if (one.Visible || !session.HasTray) throw new InvalidOperationException("Minimize did not hide window");
            one.AcceptLaunch(null);
            if (!one.Visible || one.WindowState != FormWindowState.Maximized)
                throw new InvalidOperationException("Restoring lost maximized state");
            one.maximize.PerformClick();
            other.closeWindow.PerformClick();
            if (other.Visible || !one.Visible || session.Windows.Count != 2)
                throw new InvalidOperationException("Caption close did not preserve just the hidden window");
            one.minimize.PerformClick();
            session.ExitAll();
            if (session.Windows.Count != 0) throw new InvalidOperationException("Tray blocked exit");
        }
        using (var next = new ExplorerSession(stateFile, true))
        {
            next.Start([], LaunchMode.Open);
            if (!next.HasTray || next.Windows.Count != 2 || next.Windows.Any(w => w.Visible))
                throw new InvalidOperationException("Startup exposed a hidden window");
            if (!next.Receive(null)) throw new InvalidOperationException("Hidden launch was rejected");
            await WaitUntil(() => next.Windows.Count(w => w.Visible) == 1, "Launch did not restore one window");
            var shown = next.Windows.Single(w => w.Visible);
            shown.SavePreferences(shown.Options with { StartInTray = false, CloseToTray = false, MinimizeToTray = false },
                shown.ViewChoices);
            if (next.HasTray || next.Windows.Any(w => !w.Visible))
                throw new InvalidOperationException("Disabling the tray stranded a window");
            if (next.Windows.Any(w => w.guide != null))
                throw new InvalidOperationException("Restoring a workspace repeated the guide");
            if (next.Windows.Count != 2 || !next.Windows.Any(w => w.showDetails && w.ribbon.Collapsed) ||
                !next.Windows.All(w => w.tabs.Count == 2 && w.tabs.Count(t => t.Pane != null) == 1))
                throw new InvalidOperationException("Restoring multiple windows lost tabs or per-window settings");
            var secondary = next.Windows.First(w => w.showDetails);
            var primary = next.Windows.First(w => w != secondary);
            if (primary.sidebar?.RootNode.Nodes.Count != 1 || primary.bookmarks.Visible ||
                secondary.sidebar != null || !secondary.bookmarks.Visible)
                throw new InvalidOperationException("Restored windows lost their individual bookmark placements");
            if (primary.tabLayout != new TabLayout(true, true, 213) || !primary.strip.Rail.Visible ||
                secondary.strip.Rail.Visible || secondary.strip.NewTabButton.Parent != secondary.strip)
                throw new InvalidOperationException("Restoring multiple windows lost tab orientation, width or icon mode");
            await WaitUntil(() => secondary.Active?.Results?.Query == "方案" && secondary.find.Query == "方案",
                "Saved search tab did not restore");
            secondary.CloseTab();
            await ExpectPath(secondary.Active!, sub);
            primary.closeWindow.PerformClick();
            if (next.Windows.Count != 1) throw new InvalidOperationException("Caption did not close normally");
            var original = secondary.Active!;
            if (!next.Receive(root, LaunchMode.ShellFolder)) throw new InvalidOperationException("Folder handoff was unavailable");
            await ExpectPath(original, root);
            if (secondary.Active != original || secondary.TabCount != 1)
                throw new InvalidOperationException("A routed directory created a new tab");
            secondary.History(ExplorerPane.Back);
            await ExpectPath(original, sub);
            if (!next.Receive(root)) throw new InvalidOperationException("Window handoff was unavailable");
            await WaitUntil(() => Same(secondary.Active?.FolderPath, root), "Closing a window broke handoff");
            secondary.Close();
            if (Workspace.Read(stateFile).State.OtherWindows?.Length > 0)
                throw new InvalidOperationException("A closed window was persisted");
        }
        File.Delete(stateFile);
        File.Delete(stateFile + ".bak");
    }

    private static void TestProfileDirectory(string scratch)
    {
        string root = Path.Combine(scratch, "profile-" + Guid.NewGuid().ToString("N"));
        var original = Directory.CreateDirectory(Path.Combine(root, "account")).FullName;
        var target = Directory.CreateDirectory(Path.Combine(root, "办公 数据")).FullName;
        string path = Path.Combine(original, "workspace.json");
        var profiles = new ProfileStore(path);
        try
        {
            var workspace = new Workspace(Enumerable.Range(0, 24).Select(i =>
                new SavedTab(Path.Combine(root, "项目 " + i), i == 0)).ToArray(), 17, [new Favorite(root, "项目")],
                Options: Preferences.Default with { TabSearchRows = 20 });
            var originalJson = System.Text.Json.JsonSerializer.SerializeToNode(workspace)!.AsObject();
            originalJson.Remove(nameof(Workspace.FormatVersion));
            File.WriteAllText(path, originalJson.ToJsonString());
            var previous = Workspace.Read(path);
            if (previous.Recovered || previous.State.FormatVersion != 0) throw new InvalidOperationException("Legacy workspace not loaded");
            previous.State.Save(path);
            workspace = Workspace.Read(path).State;
            if (workspace.FormatVersion != Workspace.CurrentFormat || File.ReadAllText(path + ".bak") != originalJson.ToJsonString())
                throw new InvalidOperationException("Workspace was not upgraded with its original backup");
            originalJson[nameof(Workspace.FormatVersion)] = Workspace.CurrentFormat + 1;
            File.WriteAllText(path, originalJson.ToJsonString());
            try
            {
                Workspace.Read(path);
                throw new InvalidOperationException("A future workspace was replaced with a stale backup");
            }
            catch (IOException) { }
            File.WriteAllText(path, "{");
            File.WriteAllText(path + ".bak", "{");
            try
            {
                Workspace.Read(path);
                throw new InvalidOperationException("Unreadable profile treated as first run");
            }
            catch (IOException) { }
            File.Delete(path);
            workspace.Save(path);
            string tools = Directory.CreateDirectory(Path.Combine(original, "commands")).FullName;
            File.WriteAllText(Path.Combine(tools, "test.json.disabled"), "{}");
            string moved = profiles.Migrate(path, target, workspace);
            if (!Same(profiles.Resolve(), moved) || !File.Exists(Path.Combine(target, ProfileStore.Shortcut)) ||
                !File.Exists(Path.Combine(target, "commands", "test.json.disabled")) || !File.Exists(path))
                throw new InvalidOperationException("Incomplete configuration migration");
            try
            {
                profiles.Migrate(path, target, Workspace.Empty);
                throw new InvalidOperationException("An existing profile was overwritten");
            }
            catch (IOException) { }
            // Simulate a restored system drive. Re-selecting the saved folder must never create a blank session.
            File.Delete(Path.Combine(original, "profile.txt"));
            if (!Same(profiles.Resolve(), path)) throw new InvalidOperationException("Unexpected profile location");
            profiles.Select(ProfileStore.Existing(target));
            var (restored, recovered) = Workspace.Read(profiles.Resolve());
            if (recovered || restored.Tabs.Length != 24 || restored.Selected != 17 || !restored.Tabs[0].Pinned ||
                restored.Favorites.Single().Path != root || restored.Options?.TabSearchRows != 20)
                throw new InvalidOperationException("Restoring the selected profile lost data");
            Directory.Move(target, target + "-offline");
            try
            {
                profiles.Resolve();
                throw new InvalidOperationException("An unavailable profile was silently replaced");
            }
            catch (IOException) { }
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task TestPreferences(string scratch)
    {
        TestProfileDirectory(scratch);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (Application.ProductName != "YL-Explorer" ||
            !Same(Workspace.DefaultPath, Path.Combine(appData, "Yueli", Application.ProductName, "workspace.json")))
            throw new InvalidOperationException("Product and workspace identity do not match");
        string path = Path.Combine(scratch, "preferences.json");
        string location = Path.GetFullPath(scratch);
        var custom = Preferences.Default with
        {
            Home = location, NewTab = NewTabLocation.Current, PlaceNext = true, ReuseExternal = false,
            OpenBookmarksInNewTab = true,
            WheelSwitch = false, LastTab = LastTabAction.ReturnHome, ExpandComputer = false, FollowFolder = false,
            HiddenNavigationItems = NavigationItem.QuickAccess | NavigationItem.Computer | NavigationItem.Network |
                NavigationItem.DesktopFolders,
            Theme = BarTheme.Dark, TabWidth = 144, Shortcuts = new()
            {
                [TabAction.New] = Keys.Control | Keys.J, [TabAction.ToggleBookmarks] = Keys.Control | Keys.Shift | Keys.J
            }
        };
        if (!KeyMap.Valid(custom) || KeyMap.Problem(Keys.Control | Keys.W, TabAction.New, custom) == null ||
            KeyMap.Problem(Keys.Control | Keys.C, TabAction.New, custom) == null ||
            KeyMap.Problem(Keys.J, TabAction.New, custom) == null)
            throw new InvalidOperationException("Shortcut validation did not protect existing commands");
        var available = SettingsDialog.ReleaseVersion(
            """{"release":{"platform":"windows","architecture":"amd64","version":"0.6.1","channel":"stable"}}"""u8.ToArray());
        if (available <= new Version(0, 6, 0)) throw new InvalidOperationException("Release comparison failed");
        bool refused = false;
        try { SettingsDialog.ReleaseVersion("""{"release":{"channel":"beta","version":"0.7.0"}}"""u8.ToArray()); }
        catch (InvalidDataException) { refused = true; }
        if (!refused) throw new InvalidOperationException("An incompatible release was accepted");
        var diagnostics = SettingsDialog.DiagnosticSummary(144);
        if (!diagnostics.Contains("150%") || !diagnostics.Contains("144 DPI") ||
            diagnostics.Contains(Path.DirectorySeparatorChar) || diagnostics.Contains(Path.AltDirectorySeparatorChar))
            throw new InvalidOperationException("Diagnostics missed the display scale or included a path");

        try
        {
            using (var session = new ExplorerSession(path, true))
            {
                session.Start([location], LaunchMode.Open);
                var first = session.Windows.Single();
                await ExpectPath(first.Active!, location);
                // A closing owner can release the dialog before the caller leaves its using scope.
                using (var dialog = new SettingsDialog(first.Options, first.ViewChoices, first.CommandsDirectory,
                    (_, _, _) => throw new InvalidOperationException("Closing settings saved changes"),
                    _ => throw new InvalidOperationException("Opening settings changed Quicker access")))
                {
                    // Exercise horizontal anchoring at 2x. The monitor DPI (and thus the
                    // footer height in device units) stays unchanged in this test.
                    var dpi = dialog.CurrentAutoScaleDimensions;
                    dialog.AutoScaleDimensions = new SizeF(dpi.Width / 2, dpi.Height);
                    dialog.Width += 20;
                    foreach (var page in dialog.Controls.OfType<Panel>().Where(p => p.AutoScroll))
                        if (!page.Controls.Cast<Control>().Any(c => c.Width > 0 && c.Left < page.ClientSize.Width))
                            throw new InvalidOperationException($"Empty settings page after scaling: {page.AccessibleName}");
                    foreach (var action in new[] { dialog.AcceptButton, dialog.CancelButton })
                        if (action is not Control button || !button.Parent!.ClientRectangle.Contains(button.Bounds))
                            throw new InvalidOperationException("Settings action outside the footer after scaling");
                    dialog.Close();
                }
                first.NewWindow();
                var second = session.Windows[1];
                await ExpectPath(second.Active!, location);
                var before = first.Options;
                var views = new QuickerRequest("access", "views", new(), null);
                if (!QuickerBridge.CanControlWindow(windowAdmin: true, callerAdmin: true) ||
                    !QuickerBridge.CanControlWindow(windowAdmin: false, callerAdmin: true) ||
                    !QuickerBridge.CanControlWindow(windowAdmin: false, callerAdmin: false) ||
                    QuickerBridge.CanControlWindow(windowAdmin: true, callerAdmin: false))
                    throw new InvalidOperationException("Quicker window permission check failed");
                first.SaveQuicker(true);
                if (session.Windows.Any(w => w.Options != (before with { QuickerEnabled = true })) ||
                    Workspace.Read(path).State.Options?.QuickerEnabled != true)
                    throw new InvalidOperationException("Quicker grant was not saved for all windows");
                await session.HandleQuicker(views, CancellationToken.None);
                // Prevent atomic replacement and verify that a failed revoke is never reported as successful.
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try
                    {
                        second.SaveQuicker(false);
                        throw new InvalidOperationException("Quicker revoke ignored a locked workspace");
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                if (session.Windows.Any(w => !w.Options.QuickerEnabled) || Workspace.Read(path).State.Options?.QuickerEnabled != true)
                    throw new InvalidOperationException("A failed Quicker change left inconsistent permissions");
                second.SaveQuicker(false);
                if (session.Windows.Any(w => w.Options != before) || Workspace.Read(path).State.Options?.QuickerEnabled != false)
                    throw new InvalidOperationException("Quicker revocation did not persist");
                try
                {
                    await session.HandleQuicker(views, CancellationToken.None);
                    throw new InvalidOperationException("Quicker query succeeded after revocation");
                }
                catch (QuickerError e) when (e.Code == "accessDenied") { }
                first.SavePreferences(custom, first.ViewChoices with { Bookmarks = false, Preview = false, Collapse = true });
                if (second.Options != custom || !second.showBookmarks || first.showBookmarks || !first.ribbon.Collapsed)
                    throw new InvalidOperationException("Global settings and per-window choices were mixed");
                if (first.HandleShortcut(Keys.Control | Keys.Shift | Keys.B) ||
                    !first.HandleShortcut(Keys.Control | Keys.Shift | Keys.J) || !first.bookmarks.Visible ||
                    !first.HandleShortcut(Keys.Control | Keys.Shift | Keys.J) || first.showBookmarks)
                    throw new InvalidOperationException("Bookmark bar ignored its custom binding");
                foreach (var window in session.Windows)
                {
                    window.navigation.Follow(ExplorerPane.ThisPc);
                    if (Same(window.navigation.SelectedLocation(), ExplorerPane.ThisPc) || !Same(window.Active?.FolderPath, location))
                        throw new InvalidOperationException("Hidden navigation root reappeared or changed the open folder");
                }
                first.AddExternal(location, LaunchMode.Open);
                if (first.tabs.Count != 2) throw new InvalidOperationException("External duplicates were suppressed");
                first.Select(0);
                var right = first.tabs[1];
                if (first.RunBinding(Keys.Control | Keys.T) || !first.RunBinding(Keys.Control | Keys.J) ||
                    first.selected != 1 || first.tabs.Count != 3 || first.tabs[2] != right)
                    throw new InvalidOperationException("New key binding or adjacent insertion failed");
                await ExpectPath(first.Active!, location);
                var limited = custom with
                {
                    Shortcuts = new(custom.Shortcuts)
                    {
                        [TabAction.Close] = Keys.None, [TabAction.Next] = Keys.None, [TabAction.SaveBookmark] = Keys.None,
                        [TabAction.ToggleBookmarks] = Keys.None
                    }
                };
                if (!KeyMap.Valid(limited) || KeyMap.Problem(Keys.Control | Keys.W, TabAction.New, limited) != null)
                    throw new InvalidOperationException("Disabled bindings still reserve their previous keys");
                first.SavePreferences(limited, first.ViewChoices);
                if (first.HandleShortcut(Keys.Control | Keys.W) || first.HandleShortcut(Keys.Control | Keys.Tab) ||
                    first.HandleShortcut(Keys.Control | Keys.Shift | Keys.B) || first.HandleShortcut(Keys.Control | Keys.Shift | Keys.J) ||
                    first.HandleShortcut(Keys.Control | Keys.D) || second.Options.Hint(TabAction.Close) != "" ||
                    !second.Options.Enabled(TabAction.New))
                    throw new InvalidOperationException("Individual shortcut opt-out was ignored");
                first.SavePreferences(limited with { ShortcutsEnabled = false }, first.ViewChoices);
                if (second.HandleShortcut(Keys.Control | Keys.J) || first.HandleShortcut(Keys.Control | Keys.D1) ||
                    first.HandleShortcut(Keys.Alt | Keys.P) || first.HandleShortcut(Keys.Control | Keys.Shift | Keys.B) ||
                    first.selected != 1 || first.tabs.Count != 3 || second.Options.Hint(TabAction.New) != "")
                    throw new InvalidOperationException("Application shortcuts were still enabled");
                var (saved, recovered) = Workspace.Read(path);
                if (recovered || saved.Options is not { ShortcutsEnabled: false } disabled ||
                    disabled.Binding(TabAction.New) != (Keys.Control | Keys.J) || disabled.Binding(TabAction.Close) != Keys.None)
                    throw new InvalidOperationException("Saving shortcuts lost custom bindings or disabled state");
                first.SavePreferences(disabled with { ShortcutsEnabled = true }, first.ViewChoices);
                if (first.HandleShortcut(Keys.Control | Keys.W) || !first.Options.Enabled(TabAction.New))
                    throw new InvalidOperationException("Re-enabling shortcuts reset individual settings");
                first.SavePreferences(custom, first.ViewChoices);
                if (!first.HandleShortcut(Keys.Control | Keys.Tab) || first.selected != 2)
                    throw new InvalidOperationException("Restoring tab switching failed");
                first.CloseRange(0, false);
                first.CloseTab();
                if (first.IsDisposed || first.tabs.Count != 1) throw new InvalidOperationException("Last tab closed the window");
                await ExpectPath(first.Active!, location);
                first.SavePreferences(custom with { ReuseExternal = true }, first.ViewChoices with { Restore = false });
                first.AddExternal(location, LaunchMode.Open);
                if (first.tabs.Count != 1) throw new InvalidOperationException("External folder was duplicated");
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                bool Pending() => !limit.IsCancellationRequested;
                if (Preferences.Default.EnhancedFolderRouting || await first.RevealExternal(location, path, Pending))
                    throw new InvalidOperationException("File reveal was active without permission");
                first.SavePreferences(first.Options with { EnhancedFolderRouting = true }, first.ViewChoices);
                if (await first.RevealExternal(location, path, () => false) ||
                    !await first.RevealExternal(location, path, Pending) || !first.StillRevealed(path) ||
                    first.tabs.Count != 1 || !second.Options.EnhancedFolderRouting)
                    throw new InvalidOperationException("Enhanced routing did not reuse the folder and select the exact file");
                first.Active!.CheckShellSelection(path);
                session.ExitAll();
            }
            using (var restart = new ExplorerSession(path, true))
            {
                restart.Start([], LaunchMode.Open);
                var window = restart.Windows.Single();
                await ExpectPath(window.Active!, location);
                if (!window.Options.EnhancedFolderRouting || !window.bookmarks.Options.OpenBookmarksInNewTab || window.RestoreEnabled ||
                    window.Options.Theme != BarTheme.Dark || window.Options.TabWidth != 144 ||
                    window.Options.HiddenNavigationItems != custom.HiddenNavigationItems ||
                    window.Options.WheelSwitch || window.Options.Binding(TabAction.New) != (Keys.Control | Keys.J))
                    throw new InvalidOperationException("Preferences were lost when session restore was disabled");
                window.SavePreferences(Preferences.Default with { Home = Preferences.QuickAccess }, window.ViewChoices);
                if (window.StillRevealed(path) || Workspace.Read(path).State.Options?.EnhancedFolderRouting != false)
                    throw new InvalidOperationException("Enhanced routing remained enabled after disabling it");
                window.navigation.Follow(ExplorerPane.ThisPc);
                await WaitUntil(() => Same(window.navigation.SelectedLocation(), ExplorerPane.ThisPc),
                    "Restoring navigation items did not make This PC selectable");
                window.NewTab();
                await WaitUntil(() => window.Active?.HasNativeView() == true && window.Active.FolderPath != null,
                    "Quick access did not open in a new tab");
                restart.ExitAll();
            }
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    private static class RenameInput
    {
        [DllImport("user32.dll")] internal static extern nint GetFocus();
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool SetWindowTextW(nint window,
            [MarshalAs(UnmanagedType.LPWStr)] string text);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool PostMessageW(nint window,
            int message, nint key, nint data);
    }

    private async Task TestRename(string scratch)
    {
        string folder = Directory.CreateDirectory(Path.Combine(scratch, "rename")).FullName;
        string original = Path.Combine(folder, "未命名"), renamed = Path.Combine(folder, "文件甲");
        File.WriteAllText(original, "rename test");
        var pane = OpenTab(folder, false)!;
        await ExpectPath(pane, folder);
        await WaitUntil(() => SelectFileInView(original), "Could not select rename fixture");
        // Simulate the managed default button remaining selected behind a native editor.
        strip.Controls.OfType<TitleBarButton>().First().Select();
        foreach (var key in new[] { Keys.Escape, Keys.Enter })
        {
            pane.Rename();
            nint editor = 0;
            await WaitUntil(() => IsChild(pane.Handle, editor = RenameInput.GetFocus()) &&
                WindowClass(editor).Equals("Edit", StringComparison.OrdinalIgnoreCase), "Rename editor missing");
            if (!RenameInput.SetWindowTextW(editor, Path.GetFileName(renamed)) ||
                !RenameInput.PostMessageW(editor, 0x100, (nint)key, 1))
                throw new InvalidOperationException("Cannot send rename input");
            await WaitUntil(() => RenameInput.GetFocus() != editor, "Rename key did not end editing");
            if (popup?.Visible == true || !IsChild(pane.Handle, RenameInput.GetFocus()))
                throw new InvalidOperationException("Rename sent keyboard focus outside the file view");
            if (key == Keys.Escape && (!File.Exists(original) || File.Exists(renamed)))
                throw new InvalidOperationException("Escape committed a rename");
        }
        await WaitUntil(() => !File.Exists(original) && File.Exists(renamed), "Enter did not commit the rename");
        CloseTab();
        File.Delete(renamed);
        Directory.Delete(folder);
    }

    private static void TestDetailSources()
    {
        // Exercise both routes without requiring a network connection during package tests.
        var share = DetailsPane.ContentDrive(@"\\server\share\photo.jpg");
        if (share != DriveType.Network || !DetailsPane.CanReadContent(share, FileAttributes.ReadOnly, ".JPG") ||
            !DetailsPane.CanReadContent(DriveType.Network, FileAttributes.Archive, ".mp4"))
            throw new InvalidOperationException("Shared or mapped media was excluded from file details");
        if (DetailsPane.CanReadContent(DriveType.Network, FileAttributes.Normal, ".docx") ||
            DetailsPane.CanReadContent(DetailsPane.ContentDrive(@"\\.\device"), FileAttributes.Normal, ".jpg") ||
            !DetailsPane.CanReadContent(DriveType.Fixed, FileAttributes.Normal, ".docx") ||
            !DetailsPane.CanReadContent(DriveType.Removable, FileAttributes.Normal, ".mp3"))
            throw new InvalidOperationException("Unexpected file details source");
        foreach (var flag in new[] { FileAttributes.Offline, FileAttributes.ReparsePoint,
                     FileAttributes.Directory, (FileAttributes)0x400000 })
            if (DetailsPane.CanReadContent(DriveType.Network, flag | FileAttributes.Archive, ".jpg") ||
                DetailsPane.CanReadContent(DriveType.Fixed, flag, ".mp4"))
                throw new InvalidOperationException("Directory or placeholder requested file content");
    }

    private async Task TestPreview(string scratch)
    {
        TestDetailSources();
        string source = Path.Combine(scratch, "预览 test.cs"), image = Path.Combine(scratch, "picture.jpg");
        const string sample = "class Test { string title = \"中文 📁\"; }";
        File.WriteAllText(source, sample);
        using (var bitmap = new Bitmap(127, 83))
            bitmap.Save(image, System.Drawing.Imaging.ImageFormat.Jpeg);
        try
        {
            var pane = OpenTab(scratch)!;
            await ExpectPath(pane, scratch);
            await WaitUntil(() => SelectFileInView(source), "Shell did not select the code file");
            await WaitUntil(() => preview.DisplayedText.Contains(sample) && preview.CurrentPath == source,
                "Selected source did not render");
            address.Text = "typing";
            ToggleFavorite();
            ToggleFavorite();
            if (address.Text != "typing") throw new InvalidOperationException("Bookmarking interrupted address editing");
            SyncAddress();
            TogglePreview();
            if (preview.CurrentPath != null || !right.Panel2Collapsed || preview.DisplayedText.Length != 0)
                throw new InvalidOperationException("Hiding preview retained its file");
            TogglePreview();
            await WaitUntil(() => preview.CurrentPath == source && preview.DisplayedText.Contains(sample), "Preview did not reopen");
            await WaitUntil(() => SelectFileInView(image), "Shell did not select the image");
            await WaitUntil(() => preview.HasPicture && preview.CurrentPath == image, "Image did not render");
            ToggleDetails();
            await WaitUntil(() => details.HasThumbnail && details.DisplayedText.Contains("127") &&
                details.DisplayedText.Contains("83"), "Image dimensions or thumbnail missing");
            await WaitUntil(() => SelectFileInView(source), "Could not switch details to a text file");
            await WaitUntil(() => details.DisplayedText.Contains(Path.GetFileName(source)) && !details.HasThumbnail,
                "Details retained a previous image");
            TogglePreview();
            await WaitUntil(() => SelectFileInView(image), "Could not restore image selection");
            await WaitUntil(() => preview.HasPicture && preview.CurrentPath == image, "Image did not reopen");
            Select(0);
            if (preview.HasPicture || preview.CurrentPath != null) throw new InvalidOperationException("Preview leaked between tabs");
            Select(tabs.Count - 1);
            await WaitUntil(() => preview.HasPicture && preview.CurrentPath == image, "Reactivated tab lost preview");
            CloseTab();
            if (!pane.IsDisposed || pane.HasNativeView() || preview.HasPicture || preview.CurrentPath == image)
                throw new InvalidOperationException("Closing the tab retained its file view or image");
            // Let the next tab process its queued Shell selection before checking final state and deleting the fixture.
            await WaitUntil(() => !previewQueued, "Closing the image tab left a preview update pending");
            if (preview.HasPicture || preview.CurrentPath == image)
                throw new InvalidOperationException("A late Shell selection restored the closed image");
            var previousSize = ClientSize;
            int preferredWidth = previewWidth;
            ClientSize = new Size(ScalePx(610), ScalePx(460));
            ribbon.ShowPage(2);
            var compact = CaptureWorkspace();
            if (left.Panel1Collapsed || !right.Panel2Collapsed || !navigation.Visible || !crumbs.Visible || !find.Visible ||
                !compact.ShowTree || !compact.ShowPreview || content.Width < ScalePx(300))
                throw new InvalidOperationException("Compact layout lost navigation, file space or the user's pane choices");
            Select(0);
            crumbs.Edit();
            if (!address.Visible || address.SelectionLength != address.TextLength ||
                !Same(address.Text, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ||
                address.Right > star.Left || !crumbs.ClientRectangle.Contains(star.Bounds) ||
                crumbs.Bounds.IntersectsWith(find.Bounds) || find.Bounds.IntersectsWith(navigationToggle.Bounds))
                throw new InvalidOperationException("Narrow address editing lost the path or overlapped a command");
            crumbs.EndEdit();
            previewToggle.PerformClick();
            if (!left.Panel1Collapsed || right.Panel2Collapsed)
                throw new InvalidOperationException("Narrow window did not leave room for the file view");
            ToggleTree();
            if (left.Panel1Collapsed || !right.Panel2Collapsed)
                throw new InvalidOperationException("Navigation pane did not reopen on first click in a narrow window");
            ClientSize = previousSize;
            if (left.Panel1Collapsed || !PreviewVisible) throw new InvalidOperationException("Widening lost a pane");
            navigationToggle.PerformClick();
            if (!left.Panel1Collapsed || CaptureWorkspace().ShowTree)
                throw new InvalidOperationException("Hiding navigation was not persisted");
            ClientSize = new Size(ScalePx(610), ScalePx(460));
            if (!left.Panel1Collapsed || !PreviewVisible)
                throw new InvalidOperationException("Compact mode overrode hidden navigation");
            navigationToggle.PerformClick();
            if (left.Panel1Collapsed || !right.Panel2Collapsed) throw new InvalidOperationException("Navigation did not return");
            TogglePreview();
            ribbon.SetCollapsed(true);
            ribbon.SetCollapsed(false);
            TogglePreview();
            ToggleBookmarks();
            if (content.Height != right.ClientSize.Height)
                throw new InvalidOperationException("Collapsing the two bars left unused space in the file view");
            var saved = CaptureWorkspace();
            if (saved.ShowBookmarks || saved.ShowPreview) throw new InvalidOperationException("Pane visibility not captured");
            ToggleBookmarks();
            TogglePreview();
            ClientSize = previousSize;
            if (previewWidth != preferredWidth)
                throw new InvalidOperationException("Narrow window overwrote the preferred preview width");
        }
        finally { File.Delete(source); File.Delete(image); }
        if (File.Exists(source) || File.Exists(image))
            throw new InvalidOperationException("A preview file is still present after deletion");
    }

    private static void AssertSort(ExplorerPane pane, PropertyKey property, int direction)
    {
        if (pane.ViewOptions().Mode != 4 || pane.View<IFolderView2>() is not { } view)
            throw new InvalidOperationException("Details view was not applied");
        try
        {
            if (view.GetSortColumns(out var sorted, 1) < 0 || sorted != new SortColumn(property, direction))
                throw new InvalidOperationException("The details view lost the requested sort column or direction");
        }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(view); }
    }

    private static async Task WaitUntil(Func<bool> condition, string message)
    {
        for (int i = 0; i < 150; i++)
        {
            await Task.Delay(40);
            if (condition()) return;
        }
        throw new InvalidOperationException(message);
    }

    // Select through the actual Shell view so that the test covers native selection notifications.
    private bool SelectFileInView(string path) =>
        Active?.SelectChild(path) == true && Same(Active.SelectedFile(), path);
}
