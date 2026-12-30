using System.Windows.Interop;
namespace DeskIsle;

static class UI
{
    public static SolidColorBrush Black(double opacity) => new(Color.FromArgb((byte)(255 * opacity), 0, 0, 0));
    public static TextBlock Text(string s, double size = 13) => new()
    {
        Text = s,
        FontSize = size,
        Foreground = Brushes.White,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    public static Button Button(string title, Action click, string? hint = null)
    {
        var b = new Button { Content = title, ToolTip = hint, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += (_, _) => click();
        return b;
    }
    public static void Add(this DockPanel panel, UIElement element, Dock side)
    {
        DockPanel.SetDock(element, side);
        panel.Children.Add(element);
    }
    public static MenuItem Add(this ItemsControl menu, string title, Action? action = null, bool? check = null)
    {
        var item = new MenuItem { Header = title, IsChecked = check ?? false };
        if (action != null)
            item.Click += (_, _) => action();
        menu.Items.Add(item);
        return item;
    }
    public static void Line(this ItemsControl menu) => menu.Items.Add(new Separator());
    public static T? Parent<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node != null)
        {
            if (node is T target)
                return target;
            node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }
    public static DispatcherTimer Timer(int ms, Action action)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); action(); };
        return t;
    }
    public static void Restart(this DispatcherTimer t)
    {
        t.Stop();
        t.Start();
    }
    public static void Warn(string text) => MessageBox.Show(text, "DeskIsle · 桌屿", MessageBoxButton.OK, MessageBoxImage.Warning);
    public static bool Confirm(string text) => MessageBox.Show(text, "DeskIsle · 桌屿", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public static string? Prompt(string title, string value)
    {
        var box = new TextBox { Text = value, MaxLength = 100 };
        var dialog = new Dialog(title);
        dialog.Field(title, box);
        return dialog.Accept(() => !string.IsNullOrWhiteSpace(box.Text)) ? box.Text.Trim() : null;
    }
}
class Dialog : Window
{
    readonly StackPanel panel = new() { Margin = new Thickness(16) };
    public Dialog(string title)
    {
        Title = "桌屿 · " + title;
        Content = panel;
        Width = 390;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Background = UI.Black(1);
        Foreground = Brushes.White;
        FontFamily = new("Microsoft YaHei UI");
        FontSize = 13;
        SourceInitialized += (_, _) => Native.Square(new WindowInteropHelper(this).Handle);
    }
    public void Field(string label, FrameworkElement editor)
    {
        panel.Children.Add(UI.Text(label));
        editor.Margin = new(0, 5, 0, 12);
        if (panel.Children.Count == 1)
            Loaded += (_, _) => { editor.Focus(); if (editor is TextBox t) t.SelectAll(); };
        panel.Children.Add(editor);
    }
    public bool Accept(Func<bool> validate)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = UI.Button("确定", () => { if (validate()) DialogResult = true; else UI.Warn("请检查必填项、日期或时间范围。"); });
        ok.Background = new SolidColorBrush(Color.FromRgb(53, 93, 115));
        ok.IsDefault = true;
        ok.Width = 70;
        ok.Height = 28;
        var cancel = UI.Button("取消", () => DialogResult = false);
        cancel.IsCancel = true;
        cancel.Width = 70;
        row.Children.Add(cancel);
        row.Children.Add(ok);
        panel.Children.Add(row);
        return ShowDialog() == true;
    }
}

static class Native
{
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out System.Drawing.Point p);
    [DllImport("user32.dll")] static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd, uint cmd);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string? cls, string? text);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int RegisterWindowMessage(string name);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h, int attribute, ref int value, int size);
    public static void Square(nint h)
    {
        int value = 1;
        DwmSetWindowAttribute(h, 33, ref value, 4);
    }
    public static void Tool(nint h)
    {
        SetWindowLong(h, -20, (GetWindowLong(h, -20) | 0x80) & ~0x40000);
        Square(h);
    }
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    public static bool? ListVisible()
    {
        nint view = DesktopView();
        nint list = view == 0 ? 0 : FindWindowEx(view, 0, "SysListView32", null);
        return list == 0 ? null : IsWindowVisible(list);
    }
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint h,ref System.Drawing.Point point);
    internal static System.Drawing.Point Origin()
    {
        var view = DesktopView();
        var list = view == 0 ? 0 : FindWindowEx(view, 0, "SysListView32", null);
        System.Drawing.Point p = new();
        if (list == 0 || !ClientToScreen(list, ref p)) throw new InvalidOperationException("无法获取桌面坐标。");
        return p;
    }
    static nint DesktopView()
    {
        nint view = 0;
        foreach (var cls in new[] { "Progman", "WorkerW" })
        {
            for (nint host = FindWindowEx(0, 0, cls, null); host != 0; host = FindWindowEx(0, host, cls, null))
            {
                view = FindWindowEx(host, 0, "SHELLDLL_DefView", null);
                if (view != 0)
                    break;
            }
            if (view != 0)
                break;
        }
        return view;
    }
    // Keep tool windows immediately above the desktop host, underneath ordinary windows.
    public static void Lower(nint h)
    {
        nint view = DesktopView();
        nint prev = view == 0 ? 1 : GetWindow(GetAncestor(view, 2), 3);
        if (prev != h)
            SetWindowPos(h, prev == 0 ? 1 : prev, 0, 0, 0, 0, 0x13);
    }
    internal delegate void WinEvent(nint hook, uint evt, nint window, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] internal static extern nint SetWinEventHook(uint min, uint max, nint module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(nint hook);
    public static bool DesktopActivated(nint h)
    {
        nint view = DesktopView();
        return h != 0 && view != 0 && (h == view || h == GetAncestor(view, 2));
    }
}
