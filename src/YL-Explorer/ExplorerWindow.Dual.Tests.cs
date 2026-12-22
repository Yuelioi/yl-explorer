namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private void TestWheelZoom(ExplorerPane first, ExplorerPane other)
    {
        void Wheel(ExplorerPane target, int delta)
        {
            var pt = target.PointToScreen(new Point(target.Width / 2, target.Height / 2));
            // Keep the message addressed to the active pane, including when hovering over its peer.
            var msg = Message.Create(other.Handle, 0x20A, (delta << 16) | 8, (pt.Y << 16) | (pt.X & 0xffff));
            if (!PreFilterMessage(ref msg)) throw new InvalidOperationException("Unhandled Ctrl+wheel");
        }

        first.ChangeView(1, 96);
        other.ChangeView(4);
        int half = SystemInformation.MouseWheelScrollDelta / 2;
        Wheel(first, half);
        Wheel(other, half);
        if (first.ViewOptions().Size != 96 || other.ViewOptions().Mode != 4)
            throw new InvalidOperationException("Split panes shared partial wheel input");
        Wheel(first, half);
        if (first.ViewOptions().Size <= 96 || other.ViewOptions().Mode != 4 || Active != other)
            throw new InvalidOperationException("Zoom changed the wrong pane or moved focus");
        Wheel(first, -2 * half);
        Wheel(other, half);
        if (first.ViewOptions().Size != 96 || other.ViewOptions().Mode == 4)
            throw new InvalidOperationException("Cannot reverse zoom or leave details view");
        first.ChangeView(4);
        other.ChangeView(4);
    }

    private static async Task TestSplit(string scratch)
    {
        string a = Directory.CreateDirectory(Path.Combine(scratch, "左栏")).FullName;
        string b = Directory.CreateDirectory(Path.Combine(scratch, "右栏")).FullName;
        string child = Directory.CreateDirectory(Path.Combine(b, "子目录")).FullName;
        string state = Path.Combine(scratch, "split.json");
        var options = Preferences.Default with { Theme = BarTheme.Dark };
        (Workspace.Empty with { Tabs = [new(a, false), new(b, false)], Options = options with { Theme = BarTheme.Light }, ShowPreview = false }).Save(state);
        using (var session = new ExplorerSession(state, true))
        {
            session.Start([], LaunchMode.Open);
            var w = session.Windows.Single();
            var first = w.Active!;
            await ExpectPath(first, a);
            w.splitToggle.PerformClick();
            var other = w.Active!;
            await ExpectPath(other, b);
            if (!w.Dual || w.peer?.Pane != first || !first.Visible || !other.Visible ||
                first.Parent == other.Parent || w.primaryBar.Address.Text != a || w.address.Text != b)
                throw new InvalidOperationException("Split view did not keep both native folders visible");
            w.TestWheelZoom(first, other);
            w.address.Text = child;
            w.NavigateAddress();
            await ExpectPath(other, child);
            w.History(ExplorerPane.Back);
            await ExpectPath(other, b);
            w.SavePreferences(w.Options, w.ViewChoices with { BookmarksOnLeft = true });
            var order = w.tabs.ToArray();
            w.SavePreferences(w.Options, w.ViewChoices with { TabsOnLeft = true });
            if (!w.strip.Rail.Visible || !w.Dual || w.Active != other || w.peer?.Pane != first ||
                !first.Visible || !other.Visible || !w.tabs.SequenceEqual(order))
                throw new InvalidOperationException("Vertical tabs disrupted split view or tab order");
            w.CheckRailLayout();
            using (var finder = new TabFinder(w))
            {
                var input = finder.Controls.OfType<Panel>().Single().Controls.OfType<NavigationInput>().Single();
                var matches = finder.Controls.OfType<ListBox>().Single().Items;
                input.Text = child;
                if (matches.Count != 0) throw new InvalidOperationException("Tab search included a folder from history");
                input.Text = a;
                if (matches.Count != 1 || w.Active != other)
                    throw new InvalidOperationException("Filtering by path changed the active tab or missed the other pane");
                input.Text = "";
                if (matches.Count != order.Length) throw new InvalidOperationException("Clearing search lost open tabs");
            }
            if (w.TreeVisible)
            {
                w.ToggleTree();
                w.CheckRailLayout();
                if (!w.left.Panel1Collapsed || !w.strip.Rail.Visible)
                    throw new InvalidOperationException("Hiding navigation must leave vertical tabs available");
                w.ToggleTree();
            }
            w.SavePreferences(w.Options, w.ViewChoices with { TabsOnLeft = false });
            if (w.strip.Rail.Visible || w.foldTabs.Visible || w.searchTabs.Visible ||
                w.primaryBar.Left != 0 || w.layout.Left != 0 || w.left.Left != 0 || w.Active != other || w.peer?.Pane != first)
                throw new InvalidOperationException("Returning tabs to the top changed split view");
            w.bookmarks.AddTab(new Favorite(child, "子目录"), w.bookmarks.Tree.Root);
            var sidebar = w.sidebar ?? throw new InvalidOperationException("Missing side bookmarks");
            sidebar.Activate(sidebar.RootNode.Nodes[0]);
            await ExpectPath(other, child);
            if (!w.Dual || w.Active != other || !Same(first.FolderPath, a))
                throw new InvalidOperationException("Side bookmark navigated the wrong pane");
            w.History(ExplorerPane.Back);
            await ExpectPath(other, b);
            w.bookmarks.Remove(w.bookmarks.Tree.Find(child)!);
            w.SavePreferences(w.Options, w.ViewChoices with { BookmarksOnLeft = false });
            // Start light so the Shell views are created before their first dark theme.
            await WaitUntil(() => other.Count(false) == 1, "Right pane did not finish enumerating");
            other.ChangeSelection(SelectionChange.All);
            if (!other.OpenSelectedDirectory())
                throw new InvalidOperationException("The native folder command was passed to the external handler");
            await ExpectPath(other, child);
            if (!w.Dual || w.Active != other || !w.tabs.SequenceEqual(order) || !Same(first.FolderPath, a))
                throw new InvalidOperationException("Opening a folder changed tabs or the opposite pane");
            w.History(ExplorerPane.Back);
            await ExpectPath(other, b);
            await WaitUntil(() => other.Count(false) == 1, "Returning to the right folder lost its child");
            other.ChangeSelection(SelectionChange.All);
            w.SavePreferences(options, w.ViewChoices);
            if (w.Active != other || w.peer?.Pane != first || !other.CanGoForward ||
                !Same(other.SelectedFolder(), child) || !first.HasNativeView() || !other.HasNativeView())
                throw new InvalidOperationException("Changing theme lost split selection or navigation history");
            w.secondaryBar.Search.Controls.OfType<TextBox>().Single().Text = "草稿";
            w.RouteSide(first.Handle);
            if (w.Active != first || w.find.Query != "" || w.address.Text != a)
                throw new InvalidOperationException("Pointer activation did not route commands to the left folder");
            w.HandleShortcut(options.Binding(TabAction.OtherPane));
            if (w.Active != other || w.find.Query != "草稿" || w.address.Text != b)
                throw new InvalidOperationException("Switching sides lost a search draft");
            w.SetPreferences(options with { ShortcutsEnabled = false, Theme = BarTheme.Light });
            if (w.HandleShortcut(options.Binding(TabAction.Split)) || !w.Dual || AppTheme.Dark)
                throw new InvalidOperationException("Disabled shortcut or theme change affected split state");
            w.SetPreferences(options);
            w.ClientSize = new Size(w.ScalePx(610), w.ScalePx(450));
            var choices = w.ViewChoices;
            w.HandleShortcut(Keys.Alt | Keys.P);
            if (w.ViewChoices != choices || w.previewToggle.Enabled || w.navigationToggle.Enabled)
                throw new InvalidOperationException("A hidden pane shortcut changed the saved layout");
            w.RunCommand(FileCommand.ShowDetails, w.ribbon);
            if (w.ViewChoices != choices) throw new InvalidOperationException("Hidden details overwrote pane choices");
            foreach (var bar in new[] { w.primaryBar, w.secondaryBar })
            {
                bar.PathBox.Edit();
                if (bar.Address.Width < w.ScalePx(32) || bar.PathBox.Bounds.IntersectsWith(bar.Search.Bounds))
                    throw new InvalidOperationException("Narrow split view lost its editable path");
                bar.PathBox.EndEdit();
            }
            w.ClientSize = new Size(w.ScalePx(1210), w.ScalePx(615));
            if (!w.navigationToggle.Enabled || !w.previewToggle.Enabled || w.ViewChoices != choices)
                throw new InvalidOperationException("Widening the split did not restore pane controls");
            w.OpenBookmarkGroup([b, child]);
            w.CloseRange(1, true);
            if (!w.Dual || w.tabs.Count != 2 || w.Active != other || w.peer?.Pane != first ||
                !Same(other.SelectedFolder(), child) || w.find.Query != "草稿")
                throw new InvalidOperationException("Closing background tabs changed a visible split partner");
            w.splitPercent = 41;
            w.ArrangeColumns();
            w.Select(w.tabs.FindIndex(t => t.Pane == other));
            w.MoveTab(0, 1);
            if (w.Active != other || w.peer?.Pane != first) throw new InvalidOperationException("Reorder lost split partners");
            session.ExitAll();
        }
        // An external launch reusing the inactive tab must activate it without
        // changing which side holds each native folder.
        using (var session = new ExplorerSession(state, true))
        {
            session.Start([a], LaunchMode.ShellFolder);
            var w = session.Windows.Single();
            if (!w.Dual || w.rightActive || w.tabs.Count != 2 || w.splitPercent != 41)
                throw new InvalidOperationException("External startup discarded the saved split");
            await ExpectPath(w.Active!, a);
            await ExpectPath(w.peer!.Pane!, b);
            w.AcceptLaunch(child, LaunchMode.Select);
            await WaitUntil(() => Same(w.Active?.SelectedFolder(), child), "Select did not activate the other pane");
            if (!w.rightActive || w.tabs.Count != 2 || !Same(w.peer?.Location, a))
                throw new InvalidOperationException("Selecting a folder changed the split layout");
            w.ActivateSide(false);
            w.peer!.Pinned = true;
            w.OpenBookmarkGroup([a, child]);
            var right = w.peer;
            w.AcceptLaunch(child);
            await ExpectPath(w.Active!, child);
            if (w.tabs.Count != 3 || w.rightActive || w.peer != right || !w.Active!.Visible ||
                !w.strip.Visible || !w.layout.Visible || !right.Pane!.Visible)
                throw new InvalidOperationException("An external launch hid the split or duplicated a lazy tab");
            w.AcceptLaunch(a);
            await ExpectPath(w.Active!, a);
            w.CloseRange(w.selected, false);
            if (!w.Dual || w.tabs.Count != 2 || !w.peer!.Pinned || w.rightActive)
                throw new InvalidOperationException("Closing other tabs hid a pinned partner");
            w.peer.Pinned = false;
            w.ActivateSide(true);
            session.ExitAll();
        }
        using (var session = new ExplorerSession(state, true))
        {
            session.Start([], LaunchMode.Open);
            var w = session.Windows.Single();
            if (!w.Dual || !w.rightActive || w.splitPercent != 41 || w.find.Query != "")
                throw new InvalidOperationException("Split layout or active side failed to restore");
            await ExpectPath(w.Active!, b);
            await ExpectPath(w.peer!.Pane!, a);
            if (w.Active!.Parent != w.second || w.peer.Pane!.Parent != w.content)
                throw new InvalidOperationException("Restored split tabs are in the wrong panels");
            w.CloseTab();
            if (w.Dual || w.tabs.Count != 1 || !Same(w.Active?.FolderPath, a) || !w.Active!.Visible)
                throw new InvalidOperationException("Closing a side did not expand the surviving folder");
            w.ToggleSplit();
            await ExpectPath(w.Active!, a);
            if (w.Active == w.peer?.Pane) throw new InvalidOperationException("Split duplicated the same native control");
            for (int cycle = 0; cycle < 3; cycle++)
            {
                var current = w.Active;
                w.HandleShortcut(options.Binding(TabAction.Split));
                if (w.Dual || w.Active != current || !w.strip.Visible || !w.layout.Visible || !w.Active!.Visible)
                    throw new InvalidOperationException("Collapsing split left a hidden view");
                w.HandleShortcut(options.Binding(TabAction.Split));
                if (!w.Dual || !w.Active!.Visible || !w.peer!.Pane!.Visible || !w.secondaryBar.Visible)
                    throw new InvalidOperationException("Reopening split lost a view");
            }
            w.EndSplit();
            if (w.Dual || w.tabs.Count != 2 || w.Active?.Parent != w.content)
                throw new InvalidOperationException("Ending split dropped a tab");
            w.ToggleSplit();
            w.NewWindow();
            var target = session.Windows[1];
            await ExpectPath(target.Active!, a);
            string sample = Path.Combine(a, "sample.cs");
            File.WriteAllText(sample, "public class Sample { }");
            target.ClientSize = new Size(target.ScalePx(1200), target.ScalePx(600));
            target.TogglePreview();
            await WaitUntil(() => target.SelectFileInView(sample), "Could not select preview sample");
            await WaitUntil(() => target.preview.DisplayedText.Contains("Sample"), "Missing second window preview");
            var editor = target.preview.Controls.OfType<TextPreview>().Single().Controls.OfType<RichTextBox>().Single();
            Color Keyword()
            {
                editor.Select(0, 1);
                return editor.SelectionColor;
            }
            var darkKeyword = Keyword();
            w.SavePreferences(options with { Theme = BarTheme.Light }, w.ViewChoices);
            await WaitUntil(() => target.preview.DisplayedText.Contains("Sample") && Keyword() != darkKeyword &&
                Keyword() != editor.ForeColor, "Second window lost syntax highlighting on theme change");
            target.TogglePreview();
            File.Delete(sample);
            var moving = w.peer!;
            w.TransferTab(w.tabs.IndexOf(moving), target, 1);
            if (w.Dual || target.Dual || target.Current != moving || !moving.Pane!.HasNativeView())
                throw new InvalidOperationException("Transferring a split partner lost its view");
            session.ExitAll();
        }
        Directory.Delete(child);
        Directory.Delete(b);
        Directory.Delete(a);
        File.Delete(state);
        File.Delete(state + ".bak");
        AppTheme.Configure(Preferences.Default.Theme);
    }
}
