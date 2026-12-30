using System.Windows.Controls.Primitives;
using System.Windows.Media.Effects;
namespace DeskIsle;

static class Names
{
    public static string Shorten(string text, int length)
    {
        length = Math.Max(length, 6);
        if (text.Length <= length)
            return text;
        int tail = Math.Clamp(Path.GetExtension(text).Length + 3, length / 3, (length - 1) * 2 / 3);
        int front = length - tail - 1;
        if (char.IsHighSurrogate(text[front - 1]))
            front--;
        if (char.IsLowSurrogate(text[^tail]))
            tail--;
        return text[..front] + "…" + text[^tail..];
    }
}
partial class Isle
{
    internal void SortWork(Frame frame, Order? order)
    {
        var zone = frame.Zone;
        if (order.HasValue) zone.Sort = order.Value;
        else if (zone.Sort != Order.Manual) zone.Descending = !zone.IsDescending;
        Save();
        Render(frame);
    }
    internal static IEnumerable<Link> Sorted(IEnumerable<Link> links, Zone zone, Dictionary<string, DateTime?> times)
    {
        var sorted = zone.Sort switch
        {
            Order.Latest => links.OrderBy(x => x.Added),
            Order.Modified => links.OrderBy(x => times.GetValueOrDefault(x.File.Key)),
            Order.Name => links.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase),
            Order.FileType => WorkFiles.ByType(links),
            _ => links
        };
        if (zone.Sort != Order.Manual && zone.IsDescending) sorted = sorted.Reverse();
        return sorted.OrderByDescending(l => l.Pinned);
    }
    partial void FileView(Frame f)
    {
        var z = f.Zone;
        var previous = (f.View as DockPanel)?.Children.OfType<ListBox>().FirstOrDefault();
        var selectedKeys = previous == null ? new HashSet<string>() : Selected(previous).Select(l => l.File.Key).ToHashSet();
        bool hadFocus = previous?.IsKeyboardFocusWithin == true;
        double scroll = previous == null ? 0 : FindScroller(previous)?.VerticalOffset ?? 0;
        var panel = new DockPanel { Margin = new(6) };
        var list = new ListBox { SelectionMode = SelectionMode.Extended, AllowDrop = true };
        if (z.Grid)
        {
            var wrap = new FrameworkElementFactory(typeof(WrapPanel));
            wrap.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            list.ItemsPanel = new ItemsPanelTemplate(wrap);
            ScrollViewer.SetCanContentScroll(list, false);
        }
        var links = state.Links.Where(l => l.Zone == z.Id);
        f.RefreshSortBar();
        foreach (var l in Sorted(links, z, modified))
        {
            var item = new ListBoxItem { Tag = l, ToolTip = l.File.Path };
            var iconSize = z.Grid ? z.Icon : Math.Clamp(z.Icon / 2 - 4, 16, 36);
            var image = new Image { Width = iconSize, Height = iconSize, Stretch = Stretch.Uniform, Margin = new(2) };
            var label = UI.Text((l.Pinned ? "◆ " : "") + l.Name, 12.5);
            if (!modified.ContainsKey(l.File.Key))
            {
                label.Foreground = Brushes.LightSalmon;
                item.ToolTip = "失效或不可访问 · " + l.File.Path;
            }
            else
            {
                image.Loaded += async (_, _) =>
                {
                    if (image.Source == null)
                        image.Source = await ShellFiles.ImageFor(l.File, (int)Math.Ceiling(iconSize * VisualTreeHelper.GetDpi(image).DpiScaleX), modified.GetValueOrDefault(l.File.Key));
                };
            }
            if (z.Grid)
            {
                item.Width = Math.Max(91, z.Icon + 16);
                item.Height = Math.Max(91, z.Icon + 43);
                item.VerticalContentAlignment = VerticalAlignment.Top;
                label.TextAlignment = TextAlignment.Center;
                label.TextWrapping = TextWrapping.Wrap;
                label.Height = 36;
                label.LineHeight = 18;
                label.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                label.VerticalAlignment = VerticalAlignment.Top;
                label.Effect = new DropShadowEffect { ShadowDepth = 1, BlurRadius = 2, Opacity = .68 };
                var tile = new Grid { VerticalAlignment = VerticalAlignment.Top };
                tile.RowDefinitions.Add(new RowDefinition { Height = new GridLength(iconSize + 4) });
                tile.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
                Grid.SetRow(label, 1);
                tile.Children.Add(image);
                tile.Children.Add(label);
                item.Content = z.Kind == Kind.Work ? WithActions(item, l, f, tile) : tile;
            }
            else
            {
                var line = new DockPanel();
                line.Add(image, Dock.Left);
                if (z.ShowDate && modified.GetValueOrDefault(l.File.Key) is { } dt)
                {
                    var date = UI.Text(dt.ToString("MM-dd HH:mm"), 11);
                    date.Opacity = .75;
                    date.Margin = new(5, 0, 3, 0);
                    line.Add(date, Dock.Right);
                }
                string full = label.Text;
                label.SizeChanged += (_, _) =>
                {
                    int max = Math.Max(6, (int)(label.ActualWidth / 6.8));
                    string name = Names.Shorten(full, max);
                    while (max > 6 && TextWidth(name, label) > label.ActualWidth)
                        name = Names.Shorten(full, --max);
                    label.Text = name;
                };
                line.Children.Add(label);
                item.Content = z.Kind == Kind.Work ? WithActions(item, l, f, line) : line;
            }
            item.ContextMenu = new ContextMenu();
            item.ContextMenuOpening += (_, _) =>
            {
                if (!item.IsSelected)
                    list.SelectedItem = item;
                var m = item.ContextMenu;
                m.Items.Clear();
                var chosen = Selected(list);
                m.Add("打开", () => ShellFiles.Invoke(l.File));
                if (z.Kind == Kind.Work)
                {
                    m.Add("复制", () => RunWorkCommand(f, Key.C, chosen)).InputGestureText = "Ctrl+C";
                    m.Add("剪切", () => RunWorkCommand(f, Key.X, chosen)).InputGestureText = "Ctrl+X";
                    var rename = m.Add("重命名…", () => RunWorkCommand(f, Key.F2, chosen));
                    rename.InputGestureText = "F2";
                    rename.IsEnabled = chosen.Count == 1;
                    m.Add("移到回收站…", () => RunWorkCommand(f, Key.Delete, chosen)).InputGestureText = "Del";
                    m.Line();
                }
                m.Add("在资源管理器中定位", () => ShellFiles.Invoke(l.File, "select"));
                m.Add("复制路径", () => Clipboard.SetText(string.Join(Environment.NewLine, chosen.Select(x => x.File.Path))));
                m.Add("属性", () => ShellFiles.Invoke(l.File, "properties"));
                m.Line();
                
                {
                    if (z.Kind == Kind.Folders)
                        m.Add("设置显示名称…", () => { if (UI.Prompt("文件夹名称", l.Name) is { } alias) { l.Alias = alias; Save(); Render(f); } });
                    m.Add("置顶", () => { l.Pinned = !l.Pinned; Save(); Render(f); }, l.Pinned);
                    m.Add("上移", () => MoveLink(f, l, -1));
                    m.Add("下移", () => MoveLink(f, l, 1));
                    m.Add("移出区域（保留文件）", () => { state.Links.RemoveAll(chosen.Contains); Save(); RenderFiles(); Watch(); });
                }
                var to = m.Add("移到区域");
                foreach (var other in state.Zones.Where(q => q != z && q.Kind <= Kind.Work && (q.Kind != Kind.Folders || chosen.All(x => x.File.Directory))))
                    to.Add(other.Title, async () =>
                    {
                        var live = await Task.Run(() => chosen.Where(x => x.File.Live).Select(x => x.File).ToArray());
                        state.Assign(other, live);
                        Save();
                        RenderFiles();
                    });
            };
            f.Protect(item.ContextMenu);
            list.Items.Add(item);
            if (selectedKeys.Contains(l.File.Key)) item.IsSelected = true;
        }
        ListBoxItem? pressed = null;
        Point anchor = default;
        bool dragged = false, solo = false;
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (UI.Parent<Button>(e.OriginalSource as DependencyObject) != null)
            {
                pressed = null;
                return;
            }
            var hit = UI.Parent<ListBoxItem>(e.OriginalSource as DependencyObject);
            pressed = hit;
            anchor = e.GetPosition(list);
            dragged = false;
            solo = false;
            if (hit?.Tag is not Link link)
                return;
            if (e.ClickCount == 2 && Keyboard.Modifiers == ModifierKeys.None)
            {
                pressed = null;
                e.Handled = true;
                ShellFiles.Invoke(link.File);
            }
            else if (hit.IsSelected && Keyboard.Modifiers == ModifierKeys.None && list.SelectedItems.Count > 1)
            {
                e.Handled = true;
                solo = true;
            }
        };
        list.PreviewMouseMove += async (_, e) =>
        {
            if (pressed?.Tag is not Link link || e.LeftButton != MouseButtonState.Pressed || dragged)
                return;
            var delta = e.GetPosition(list) - anchor;
            if (Math.Abs(delta.X) + Math.Abs(delta.Y) < 6)
                return;
            dragged = true;
            pressed = null;
            f.Hold();
            try
            {
                var chosen = Selected(list);
                if (!chosen.Contains(link))
                    chosen = [link];
                var paths = await Task.Run(() => chosen.Where(l => l.File.Live).Select(l => l.File.Path).ToArray());
                if (paths.Length > 0 && Mouse.LeftButton == MouseButtonState.Pressed)
                {
                    
                    DragFiles(list, paths);
                }
            }
            finally { f.Release(); }
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var hit = UI.Parent<ListBoxItem>(e.OriginalSource as DependencyObject);
            if (!dragged && pressed == hit && hit?.Tag is Link link && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (solo)
                    list.SelectedItem = hit;
            }
            pressed = null;
        };
        list.PreviewKeyDown += (_, e) =>
        {
            if (z.Kind == Kind.Work)
            {
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.A)
                {
                    list.SelectAll();
                    e.Handled = true;
                    return;
                }
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V)
                {
                    e.Handled = true;
                    if (Clipboard.ContainsFileDropList())
                        Drop(f, new DataObject(DataFormats.FileDrop, Clipboard.GetFileDropList().Cast<string>().ToArray()), null);
                    return;
                }
                if ((Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.C or Key.X)
                    || (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Delete or Key.F2))
                {
                    e.Handled = true;
                    if (!e.IsRepeat) RunWorkCommand(f, e.Key, Selected(list));
                    return;
                }
            }
            if (e.Key == Key.Enter && Selected(list).FirstOrDefault() is { } link)
            {
                e.Handled = true;
                ShellFiles.Invoke(link.File);
            }
        };
        if (list.Items.Count == 0)
        {
            var empty = UI.Text(z.Kind == Kind.Folders ? "拖入文件夹或从菜单添加" : "将文件或快捷方式拖到这里", 12);
            empty.Opacity = .78;
            empty.Margin = new(8);
            panel.Add(empty, Dock.Top);
        }
        panel.Children.Add(list);
        f.View = panel;
        if (scroll > 0 || hadFocus)
            list.Loaded += (_, _) =>
            {
                if (f.View != panel) return;
                FindScroller(list)?.ScrollToVerticalOffset(scroll);
                if (hadFocus && f.IsActive) (list.SelectedItem as ListBoxItem ?? (Control)list).Focus();
            };
    }
    static ScrollViewer? FindScroller(DependencyObject node)
    {
        if (node is ScrollViewer viewer) return viewer;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindScroller(VisualTreeHelper.GetChild(node, i)) is { } child) return child;
        return null;
    }
    static double TextWidth(string text, TextBlock b) => new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface(b.FontFamily, b.FontStyle, b.FontWeight, b.FontStretch), b.FontSize, Brushes.White,
        VisualTreeHelper.GetDpi(b).PixelsPerDip).WidthIncludingTrailingWhitespace;
    static List<Link> Selected(ListBox list) => list.SelectedItems.Cast<ListBoxItem>().Select(x => (Link)x.Tag).ToList();
    void MoveLink(Frame f, Link item, int dir)
    {
        var rows = state.Links.Where(x => x.Zone == f.Zone.Id && x.Pinned == item.Pinned).ToList();
        int i = rows.IndexOf(item) + dir;
        if (i < 0 || i >= rows.Count)
            return;
        Swap(state.Links, item, rows[i]);
        f.Zone.Sort = Order.Manual;
        Save();
        Render(f);
    }
    static void Swap<T>(List<T> list, T a, T b)
    {
        var i = list.IndexOf(a);
        var j = list.IndexOf(b);
        if (i >= 0 && j >= 0)
            (list[i], list[j]) = (b, a);
    }
    partial void FileOptions(Frame f, ContextMenu menu)
    {
        var z = f.Zone;
        if (z.Kind is Kind.Work or Kind.Control)
            menu.Add(ModeLabel, Takeover, lease.Active != null).IsEnabled = !applyingDesktopMode;
        
        {
            if (z.Kind == Kind.Folders)
            {
                menu.Add("添加文件夹…", () =>
                {
                    var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true };
                    if (dialog.ShowDialog() == true)
                        Drop(f, new DataObject(DataFormats.FileDrop, dialog.FolderNames), null);
                });
                var add = menu.Add("常用位置");
                string?[] locations = [
                    ShellFiles.Known(new("374DE290-123F-4565-9164-39C4925E467B")),
                    ShellFiles.Known(new("B7BEDE81-DF94-4682-A7D8-57A52620B86F")),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)];
                foreach (var path in locations.OfType<string>().Where(Directory.Exists).Distinct())
                    add.Add(Path.GetFileName(path), () => Drop(f, new DataObject(DataFormats.FileDrop, new[] { path }), null));
            }
            else
                menu.Add("添加文件…", () =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, DereferenceLinks = false };
                    if (dialog.ShowDialog() == true)
                        Drop(f, new DataObject(DataFormats.FileDrop, dialog.FileNames), null);
                });
        }
        menu.Add("图标网格", () => { z.Grid = !z.Grid; Save(); Render(f); }, z.Grid);
        var sizes = menu.Add("图标大小");
        foreach (var size in new[] { 32, 40, 48, 64, 80, 96 })
            sizes.Add(size + " px", () => { z.Icon = size; Save(); Render(f); }, size == z.Icon);
        if (z.Kind != Kind.Work)
        {
            var sort = menu.Add("排序");
            foreach (var order in Enum.GetValues<Order>().Where(o => o != Order.FileType))
                sort.Add(new[] { "手动", "最近加入", "名称", "修改时间" }[(int)order],
                    () => { z.Sort = order; Save(); Render(f); }, z.Sort == order);
        }
        menu.Add("列表显示修改时间", () => { z.ShowDate = !z.ShowDate; Save(); Render(f); }, z.ShowDate);
        menu.Add("刷新", () => _ = RefreshFiles());
    }
}

