namespace DeskIsle;

partial class Isle
{
    readonly History history = new();
    ClipboardListener? listener;
    bool privateMode;
    partial void StartWidgets()
    {
        midnight.Tick += (_, _) => RefreshCalendars();
        ScheduleMidnight();
        listener = new(c => { history.Push(c); UpdateClips(); });
    }
    partial void StopWidgets()
    {
        midnight.Stop();
        listener?.Dispose();
        history.Items.Clear();
    }
    void UpdateClips()
    {
        foreach (var f in frames.Values.Where(f => f.Zone.Kind == Kind.Clipboard))
            Render(f);
    }
    void ToggleRecording()
    {
        if (listener!.Enabled)
            listener.Dispose();
        else
        {
            if (!UI.Confirm("开始记录此后复制的文本、图片和文件引用？\n内容可能包含隐私。仅在本次运行的本机内存中保留，最多 60 条。可随时暂停或清空。"))
                return;
            listener.Start();
        }
        UpdateClips();
    }
    void TogglePrivacy()
    {
        privateMode = !privateMode;
        UpdateClips();
    }
    void ClearClips()
    {
        if (!UI.Confirm("清空所有剪贴板历史（包括置顶项）？系统剪贴板内容保持不变。"))
            return;
        listener!.Invalidate();
        history.Items.Clear();
        UpdateClips();
    }
    partial void PrivacyEntries(Action<string, Action> add)
    {
        add(listener!.Enabled ? "暂停剪贴板记录" : "启用剪贴板记录…", ToggleRecording);
        add(privateMode ? "显示剪贴板内容" : "分享屏幕 · 隐藏剪贴板内容", TogglePrivacy);
        add("清空剪贴板历史…", ClearClips);
    }
    void ClipMenu(ContextMenu menu) => PrivacyEntries((s, a) => menu.Add(s, a));
    void ClipboardView(Frame f)
    {
        var panel = new DockPanel { Margin = new(5, 3, 5, 3) };
        var top = new DockPanel { Height = 27 };
        top.Add(UI.Button("清空", ClearClips), Dock.Right);
        top.Add(UI.Button(listener!.Enabled ? "暂停" : "开始记录", ToggleRecording), Dock.Right);
        var label = UI.Text(listener.Enabled ? "记录中 · 仅内存" : "记录已关闭", 12);
        label.Margin = new(5, 0, 0, 0);
        label.Opacity = .78;
        top.Children.Add(label);
        panel.Add(top, Dock.Top);
        if (privateMode || history.Items.Count == 0)
        {
            var empty = UI.Text(privateMode ? "分享屏幕期间已隐藏内容" : "暂无记录", 12);
            empty.Opacity = .7;
            empty.Margin = new(5);
            empty.VerticalAlignment = VerticalAlignment.Top;
            panel.Add(empty, Dock.Top);
        }
        else
        {
            var stack = new StackPanel();
            foreach (var clip in history.Items.OrderByDescending(c => c.Pin))
            {
                var row = new DockPanel { MinHeight = 30 };
                row.Add(UI.Button("×", () => { history.Items.Remove(clip); UpdateClips(); }, "删除本条"), Dock.Right);
                row.Add(UI.Button(clip.Pin ? "◆" : "◇", () => { clip.Pin = !clip.Pin; UpdateClips(); }, clip.Pin ? "取消置顶" : "置顶"), Dock.Right);
                if (clip.Image != null)
                {
                    var image = new Image { Source = clip.Image, Width = 44, Height = 36, Stretch = Stretch.Uniform, Margin = new(2) };
                    image.MouseLeftButtonUp += (_, _) => Copy(clip);
                    row.Add(image, Dock.Left);
                }
                var button = UI.Button("", () => Copy(clip), "单击重新复制");
                var preview = clip.Preview;
                button.Content = UI.Text(preview.Length > 240 ? preview[..240] + "…" : preview, 12.5);
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                row.Children.Add(button);
                stack.Children.Add(row);
            }
            panel.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }
        f.View = panel;
    }
    async void Copy(Clip clip)
    {
        try
        {
            if (await listener!.Copy(clip))
            {
                if (history.Items.Contains(clip))
                    history.Push(clip);
                UpdateClips();
            }
            else
                Notice("文件引用已失效，未复制。");
        }
        catch { Notice("剪贴板当前不可用，请稍后重试。"); }
    }
}
