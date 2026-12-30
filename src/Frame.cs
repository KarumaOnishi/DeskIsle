using System.Windows.Interop;
using System.Windows.Controls.Primitives;
namespace DeskIsle;

class Frame : Window
{
    const int Bar = 26;
    public readonly Zone Zone;
    readonly Isle app;
    readonly Hover hover;
    readonly Grid layout = new();
    readonly Border body = new() { ClipToBounds = true };
    readonly Border strip = new() { Height = Bar, VerticalAlignment = VerticalAlignment.Bottom };
    readonly TextBlock title;
    readonly Button menu, close;
    readonly List<Button> sortButtons = [];
    static readonly string[] sortNames = ["手动", "加入", "名称", "修改", "类型"];
    bool pinFirst;
    readonly DispatcherTimer deadline, animation;
    readonly HwndSource source;
    readonly nint handle;
    readonly Grid grips = new();
    Edge edge;
    Display screen = null!;
    public Box Area { get; private set; } = new(0, 0, 200, 180);
    double scale = 1, progress, start;
    long started;
    bool dying, dragOver, resizing, moving;
    int holds;
    System.Drawing.Point? origin;
    Box? startBounds;
    public bool Busy => holds > 0 || dragOver || moving || resizing || IsMouseCaptureWithin || Keyboard.FocusedElement is TextBox t && IsAncestorOf(t);

    public UIElement? View
    {
        get => body.Child; set => body.Child = value;
    }
    public Frame(Isle app, Zone zone)
    {
        this.app = app;
        Zone = zone;
        hover = new(zone.Fixed);
        progress = hover.Open ? 1 : 0;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = Brushes.Transparent;
        Foreground = Brushes.White;
        FontFamily = new("Microsoft YaHei UI");
        FontSize = 13;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Width = 200;
        Height = Bar;
        AllowDrop = true;
        Content = layout;
        body.Margin = new(0, 0, 0, Bar);
        layout.Children.Add(body);
        layout.Children.Add(strip);
        var row = new Grid();
        title = UI.Text(zone.Title);
        title.TextAlignment = TextAlignment.Center;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new(29, 0, 29, 0);
        menu = UI.Button("≡", () => OpenMenu(), "区域菜单");
        menu.HorizontalAlignment = HorizontalAlignment.Left;
        menu.Width = 28;
        close = UI.Button("×", ManualClose, "收起本次显示");
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Width = 28;
        close.FontSize = 16;
        row.Children.Add(title);
        row.Children.Add(menu);
        row.Children.Add(close);
        if (zone.Kind == Kind.Work)
        {
            StackPanel Cluster(HorizontalAlignment side)
            {
                var cluster = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = side, Margin = new(28,0,28,0) };
                row.Children.Add(cluster);
                return cluster;
            }
            var left = Cluster(HorizontalAlignment.Left);
            var right = Cluster(HorizontalAlignment.Right);
            foreach (var order in Enum.GetValues<Order>())
            {
                var button = UI.Button(sortNames[(int)order], () => app.SortWork(this, order),
                    new[] { "手动排序", "按加入时间排序", "按名称排序", "按修改时间排序", "按文件类型排序" }[(int)order]);
                button.Tag = order;
                sortButtons.Add(button);
                (order <= Order.Name ? left : right).Children.Add(button);
            }
            var arrow = UI.Button("", () => app.SortWork(this, null));
            sortButtons.Add(arrow);
            right.Children.Add(arrow);
            strip.SizeChanged += (_, _) => RefreshSortBar();
        }
        strip.Child = row;
        layout.Children.Add(grips);
        AddGrip(Edge.Left, Cursors.SizeWE);
        AddGrip(Edge.Right, Cursors.SizeWE);
        AddGrip(Edge.Top, Cursors.SizeNS);
        AddGrip(Edge.Bottom, Cursors.SizeNS);
        AddGrip(Edge.Left | Edge.Top, Cursors.SizeNWSE);
        AddGrip(Edge.Right | Edge.Bottom, Cursors.SizeNWSE);
        AddGrip(Edge.Left | Edge.Bottom, Cursors.SizeNESW);
        AddGrip(Edge.Right | Edge.Top, Cursors.SizeNESW);
        deadline = UI.Timer(80, Evaluate);
        animation = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        animation.Tick += (_, _) => Animate();
        MouseEnter += (_, _) => Evaluate();
        MouseLeave += (_, _) => Evaluate();
        LostKeyboardFocus += (_, _) => Dispatcher.InvokeAsync(Evaluate);
        LostMouseCapture += (_, _) => Dispatcher.InvokeAsync(Evaluate);
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (HandlePinClick(e.OriginalSource as DependencyObject, e.ClickCount)) e.Handled = true;
        };
        strip.MouseLeftButtonDown += Down;
        strip.MouseMove += (_, e) => { if (origin != null && !resizing && e.LeftButton == MouseButtonState.Pressed) Drag(false); };
        strip.MouseLeftButtonUp += (_, _) =>
        {
            if (resizing || origin == null)
                return;
            bool click = !moving;
            FinishDrag(false);
            if (click && !hover.Open)
                Expand();
        };
        strip.LostMouseCapture += (_, _) => { if (!resizing && origin != null) FinishDrag(true); };
        ContextMenuOpening += (_, e) =>
        {
            if (UI.Parent<DockPanel>(e.OriginalSource as DependencyObject)?.ContextMenu == null && UI.Parent<ListBoxItem>(e.OriginalSource as DependencyObject) == null &&
            UI.Parent<TextBox>(e.OriginalSource as DependencyObject) == null)
            {
                e.Handled = true;
                OpenMenu();
            }
        };
        PreviewDragEnter += DragIn;
        PreviewDragOver += DragIn;
        PreviewDragLeave += (_, _) => Dispatcher.InvokeAsync(() => { if (!Inside()) { dragOver = false; Evaluate(); } });
        PreviewDrop += (_, e) =>
        {
            dragOver = false;
            if (app.CanDrop(this, e.Data))
            {
                e.Handled = true;
                e.Effects = DropEffect(e);
                if (e.Effects != DragDropEffects.None)
                    app.Drop(this, e.Data, UI.Parent<ListBoxItem>(e.OriginalSource as DependencyObject)?.Tag);
            }
            Evaluate();
        };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized)
                Dispatcher.InvokeAsync(() =>
                {
                    if (!dying)
                    {
                        WindowState = WindowState.Normal;
                        Native.Lower(handle);
                    }
                });
        };
        Activated += (_, _) => Dispatcher.InvokeAsync(() => { if (!dying) { Native.Lower(handle); app.LowerSurfaces(); } });
        Closing += (_, e) => { if (!dying) { e.Cancel = true; ManualClose(); } };
        handle = new WindowInteropHelper(this).EnsureHandle();
        Native.Tool(handle);
        source = HwndSource.FromHwnd(handle)!;
        source.AddHook(Hook);
        UpdateStyle();
    }
    void AddGrip(Edge direction, Cursor cursor)
    {
        var x = direction.HasFlag(Edge.Left) ? HorizontalAlignment.Left :
            direction.HasFlag(Edge.Right) ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        var y = direction.HasFlag(Edge.Top) ? VerticalAlignment.Top :
            direction.HasFlag(Edge.Bottom) ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var grip = new Thumb
        {
            Tag = direction, Cursor = cursor, Focusable = false,
            HorizontalAlignment = x, VerticalAlignment = y,
            Width = x == HorizontalAlignment.Stretch ? double.NaN : y == VerticalAlignment.Stretch ? 5 : 9,
            Height = y == VerticalAlignment.Stretch ? double.NaN : x == HorizontalAlignment.Stretch ? 5 : 9,
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = factory }
        };
        grip.DragStarted += (_, _) =>
        {
            edge = direction;
            resizing = true;
            startBounds = Area;
            Native.GetCursorPos(out var p);
            origin = p;
        };
        grip.DragDelta += (_, _) => Drag(true);
        grip.DragCompleted += (_, e) => FinishDrag(e.Canceled);
        grips.Children.Add(grip);
    }
    internal bool HandlePinClick(DependencyObject? source, int count)
    {
        bool available = hover.Open && !animation.IsEnabled && !moving && !resizing && source != null &&
            UI.Parent<ButtonBase>(source) == null && UI.Parent<Thumb>(source) == null &&
            UI.Parent<ListBoxItem>(source) == null && UI.Parent<TextBoxBase>(source) == null &&
            UI.Parent<ScrollBar>(source) == null && UI.Parent<Image>(source) == null;
        bool toggle = count == 2 && pinFirst && available;
        pinFirst = count == 1 && available;
        if (toggle) ToggleMode();
        return toggle;
    }
    internal IReadOnlyList<Button> SortButtons => sortButtons;
    internal void RefreshSortBar()
    {
        if (sortButtons.Count == 0) return;
        double width = strip.ActualWidth;
        double cell = Math.Clamp(Math.Floor((width - 160) / 6), 20, 44);
        bool compact = cell < 31;
        title.Visibility = hover.Open && width < 266 ? Visibility.Collapsed : Visibility.Visible;
        title.Margin = new(hover.Open ? 29 + 3 * cell : 29, 0, hover.Open ? 29 + 3 * cell : 29, 0);
        foreach (var b in sortButtons)
        {
            b.Visibility = hover.Open ? Visibility.Visible : Visibility.Collapsed;
            b.Padding = new Thickness(0);
            b.Width = cell;
            b.FontSize = 12;
            if (b.Tag is Order order)
            {
                b.Content = compact ? sortNames[(int)order][..1] : sortNames[(int)order];
                b.Foreground = Zone.Sort == order ? Brushes.LightSkyBlue : Brushes.White;
                b.Background = Zone.Sort == order ? new SolidColorBrush(Color.FromArgb(50, 125, 190, 230)) : Brushes.Transparent;
            }
            else
            {
                b.IsEnabled = Zone.Sort != Order.Manual;
                b.Content = !b.IsEnabled ? "↕" : Zone.IsDescending ? "↓" : "↑";
                b.FontSize = 16;
                b.ToolTip = !b.IsEnabled ? "手动排序时按拖放顺序排列" :
                    Zone.IsDescending ? "当前降序，单击改为升序" : "当前升序，单击改为降序";
            }
        }
    }
    public void SetTitle(string s)
    {
        title.Text = s;
        title.ToolTip = s;
    }
    public void ShowAt(Box b, Display d)
    {
        Area = b;
        screen = d;
        scale = d.Scale;
        UpdateStyle();
        Resize();
        if (!IsVisible)
            Show();
        Resize();
        Native.Lower(handle);
    }
    public void DisposeFrame()
    {
        dying = true;
        deadline.Stop();
        animation.Stop();
        source.RemoveHook(Hook);
        View = null;
        Close();
    }
    long Now => Environment.TickCount64;
    bool Inside()
    {
        if (!Native.GetCursorPos(out var p))
            return IsMouseOver;
        return p.X >= Area.X && p.X < Area.X + Area.W && p.Y >= Area.Y && p.Y < Area.Y + HeightPx;
    }
    int HeightPx => (int)Math.Round(Bar * scale + (Area.H - Bar * scale) * progress);
    void Resize()
    {
        Native.SetWindowPos(handle, 0, Area.X, Area.Y, Area.W, HeightPx, 0x14);
    }
    void UpdateStyle()
    {
        body.Background = UI.Black(Zone.Opacity);
        body.Visibility = progress > 0 || hover.Open ? Visibility.Visible : Visibility.Collapsed;
        strip.Background = UI.Black(hover.Open ? .75 : .55);
        menu.Visibility = close.Visibility = hover.Open ? Visibility.Visible : Visibility.Collapsed;
        RefreshSortBar();
        menu.Content = hover.Fixed ? "\uE718" : "≡";
        menu.FontFamily = hover.Fixed ? new("Segoe MDL2 Assets") : FontFamily;
        grips.Visibility = hover.Open && progress >= 1 ? Visibility.Visible : Visibility.Collapsed;
    }
    void Evaluate()
    {
        if (dying)
            return;
        deadline.Stop();
        bool was = hover.Open;
        bool inside = Inside();
        if (!inside)
            dragOver = false;
        hover.Update(Now, inside, Busy);
        if (was != hover.Open)
            Transition();
        if (hover.Due is long due)
        {
            deadline.Interval = TimeSpan.FromMilliseconds(Math.Max(1, due - Now));
            deadline.Start();
        }
    }
    void Transition()
    {
        if (dying)
            return;
        start = progress;
        started = Now;
        UpdateStyle();
        animation.Start();
    }
    void Animate()
    {
        double t = Math.Clamp((Now - started) / 115.0, 0, 1);
        progress = start + ((hover.Open ? 1 : 0) - start) * (1 - Math.Pow(1 - t, 3));
        Resize();
        if (t >= 1)
        {
            animation.Stop();
            UpdateStyle();
            Evaluate();
        }
    }
    public void Expand()
    {
        if (!hover.Open)
        {
            hover.Expand();
            Transition();
        }
    }
    void ManualClose()
    {
        Keyboard.ClearFocus();
        hover.Close();
        Transition();
    }
    public void ToggleMode()
    {
        if (!hover.Open)
            Expand();
        hover.Toggle();
        Zone.Fixed = hover.Fixed;
        UpdateStyle();
        app.Save();
        Evaluate();
    }
    public void Hold()
    {
        holds++;
        Evaluate();
    }
    public void Release()
    {
        holds = Math.Max(0, holds - 1);
        Evaluate();
    }
    public void Protect(ContextMenu m)
    {
        m.Opened += (_, _) => Hold();
        m.Closed += (_, _) => Dispatcher.InvokeAsync(Release);
    }
    void OpenMenu()
    {
        var m = app.Menu(this);
        Protect(m);
        m.PlacementTarget = strip;
        m.Placement = PlacementMode.MousePoint;
        m.IsOpen = true;
    }
    void Down(object sender, MouseButtonEventArgs e)
    {
        if (UI.Parent<Button>(e.OriginalSource as DependencyObject) != null)
            return;
        Native.GetCursorPos(out var p);
        origin = p;
        startBounds = Area;
        strip.CaptureMouse();
        e.Handled = true;
    }
    void Drag(bool size)
    {
        if (origin == null || startBounds == null)
            return;
        Native.GetCursorPos(out var p);
        int dx = p.X - origin.Value.X, dy = p.Y - origin.Value.Y;
        if (!size && !moving && Math.Abs(dx) + Math.Abs(dy) < 5)
            return;
        moving = !size;
        Area = size ? Layout.Resize(startBounds, screen, edge, dx, dy, app.FollowsCalendar(Zone, screen)) : startBounds with
        {
            X = startBounds.X + dx,
            Y = startBounds.Y + dy
        };
        Resize();
    }
    void FinishDrag(bool cancel)
    {
        bool changed = (moving || resizing) && !cancel && Area != startBounds;
        var resizeScreen = resizing ? screen : null;
        moving = resizing = false;
        origin = null;
        if (strip.IsMouseCaptured)
            strip.ReleaseMouseCapture();
        if (changed)
            app.Place(this, resizeScreen);
        else if (cancel && startBounds != null)
        {
            Area = startBounds;
            Resize();
        }
        Evaluate();
    }
    static DragDropEffects DropEffect(DragEventArgs e) => e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link :
        e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.None;
    void DragIn(object sender, DragEventArgs e)
    {
        if (!app.CanDrop(this, e.Data))
            return;
        dragOver = true;
        Expand();
        e.Handled = true;
        e.Effects = DropEffect(e);
    }
    nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == app.TaskbarMessage)
            app.ShellChanged();
        if (msg is 0x7e or 0x1a or 0x2e0 && !moving && !resizing)
            app.DisplayChanged();
        return 0;
    }
}


