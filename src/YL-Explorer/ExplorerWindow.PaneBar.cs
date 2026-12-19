namespace YLExplorer;

internal sealed partial class ExplorerWindow
{
    private sealed class PaneBar : TableLayoutPanel
    {
        private readonly ExplorerWindow owner;
        private readonly Button back, forward, up, refresh;
        internal readonly Button Star;
        internal readonly NavigationInput Address = new() { AccessibleName = "地址" };
        internal readonly FolderAddress PathBox;
        internal readonly FolderSearchBox Search = new();

        internal PaneBar(ExplorerWindow window, bool rightSide)
        {
            owner = window;
            AccessibleName = rightSide ? "右栏导航" : "主栏导航";
            void Activate() => window.ActivateSide(rightSide);
            void Run(Action action) { Activate(); action(); }
            Button Command(string glyph, string name, Action action)
                => window.NavigationAction(glyph, name, () => Run(action));
            back = Command(FluentIcons.ArrowLeft16, "后退", () => window.History(ExplorerPane.Back));
            forward = Command(FluentIcons.ArrowRight16, "前进", () => window.History(ExplorerPane.Forward));
            up = Command(FluentIcons.ArrowUp16, "上一级", () => window.History(ExplorerPane.ParentFolder));
            refresh = Command(FluentIcons.ArrowClockwise16, "刷新", window.RefreshFolder);
            Star = Command(FluentIcons.Star16, "添加或移除书签", window.ToggleFavorite);
            PathBox = new FolderAddress(Address, refresh, Star);
            PathBox.Browse += (path, newTab) => Run(() => window.GoTo(path, newTab));
            PathBox.CopyPath += () => Run(() => { if (window.Current != null) window.Copy(window.Current.Location); });
            Search.Requested += (query, newTab) => Run(() => window.Search(query, newTab));
            Search.Dismissed += () => Run(window.ClearSearch);
            Search.Edited += text =>
            {
                if (window.CurrentBar == this && window.Current is { } tab)
                    tab.SearchDraft = text == (tab.SearchQuery ?? "") ? null : text;
            };
            Enter += (_, _) => Activate();
            Address.Enter += (_, _) => Address.SelectAll();
            Address.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    Run(() => window.NavigateAddress(e.Control && window.Options.ShortcutsEnabled));
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    PathBox.EndEdit();
                    window.Active?.FocusFiles();
                }
            };
            RowCount = 1;
            ColumnCount = 5;
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
            Controls.Add(back, 0, 0);
            Controls.Add(forward, 1, 0);
            Controls.Add(up, 2, 0);
            Controls.Add(PathBox, 3, 0);
            Controls.Add(Search, 4, 0);
            SizeChanged += (_, _) => Metrics();
            Metrics();
        }

        internal void Metrics()
        {
            int Px(int x) => owner.ScalePx(x);
            SuspendLayout();
            try
            {
                Padding = new Padding(Px(5), Px(3), 0, Px(3));
                bool narrow = Width < Px(385);
                forward.Visible = !narrow;
                for (int i = 0; i < 3; i++)
                    ColumnStyles[i].Width = narrow && i == 1 ? 0 : Px(narrow ? 21 : 26);
                ColumnStyles[4].Width = Math.Clamp(Width / 4, Px(narrow ? 82 : 105), Px(320));
                PathBox.Margin = new Padding(Px(4), 0, 0, 0);
                Search.Margin = new Padding(Px(narrow ? 4 : 8), 0, Px(6), 0);
            }
            finally { ResumeLayout(true); }
        }

        internal void Apply(Preferences value)
        {
            PathBox.ApplyShortcuts(value.ShortcutsEnabled);
            Search.ApplyShortcuts(value.ShortcutsEnabled);
            void Hint(Button button, string name, string keys) =>
                owner.tips.SetToolTip(button, button.AccessibleName = value.WithHint(name, keys));
            Hint(back, "后退", "Alt+←");
            Hint(forward, "前进", "Alt+→");
            Hint(up, "上一级", "Alt+↑");
            Hint(refresh, "刷新", "F5");
            BackColor = AppTheme.Paper;
            foreach (var button in new[] { back, forward, up, refresh })
            {
                button.BackColor = AppTheme.Paper;
                button.ForeColor = NavigationButton.Ink;
            }
            PathBox.ApplyTheme();
            Search.ApplyTheme();
        }

        internal void Sync(FolderTab? tab)
        {
            string path = tab?.Location ?? "";
            string name = tab?.SearchQuery == null ? tab?.Name ?? "" : InitialName(path);
            PathBox.SetPath(path, name);
            Search.SetScope(name, tab?.SearchQuery, tab?.SearchDraft);
            back.Enabled = tab?.Pane?.CanGoBack == true || tab?.Pane?.Results != null;
            forward.Enabled = tab?.Pane?.CanGoForward == true;
            SetStar(tab);
        }

        internal void SetStar(FolderTab? tab)
        {
            bool starred = tab != null && owner.bookmarks.Tree.Find(tab.Location) != null;
            Star.Text = starred ? FluentIcons.Star16Filled : FluentIcons.Star16;
            string action = starred ? "移除当前书签" : "添加当前文件夹到书签";
            owner.tips.SetToolTip(Star, Star.AccessibleName = owner.Options.WithHint(action, TabAction.SaveBookmark));
            Star.ForeColor = starred ? Color.FromArgb(209, 135, 0) : NavigationButton.Ink;
            Star.BackColor = AppTheme.Paper;
        }
    }
}
