using System.Windows.Interop;
namespace DeskIsle;

partial class Isle : Application
{
    readonly State state;
    readonly DesktopLease lease;
    readonly Store store;
    readonly Dictionary<Guid, Frame> frames = [];
    readonly Forms.NotifyIcon tray = new();
    readonly DispatcherTimer displays, shell;
    Display[] screens = [];
    bool visible = true, stopping, reporting, applyingDesktopMode;
    public readonly int TaskbarMessage = Native.RegisterWindowMessage("TaskbarCreated");
    readonly bool checking;
    Native.WinEvent? activation;
    nint foregroundHook;
    public Isle(Store store, State state, DesktopLease lease, string? isolatedRoot = null)
    {
        checking = isolatedRoot != null;
        roots = isolatedRoot != null ? [isolatedRoot] : DesktopFiles.Roots();
        this.store = store;
        this.state = state;
        this.lease = lease;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/DeskIsle;component/Style.xaml") });
        fileDelay = UI.Timer(260, () => _ = RefreshFiles());
        displays = UI.Timer(350, Reflow);
        shell = UI.Timer(1700, () =>
        {
            ClearSurface();
            if (lease.Active != null)
            {
                try
                {
                    lease.Restore();
                }
                catch { WarnRestore(); return; }
            }
            Reflow();
            if (!checking && state.Deduplicate && visible) _ = ApplyDesktopMode(true);
            else _ = RefreshFiles();
        });
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            if (checking)
            {
                Console.Error.WriteLine(e.Exception);
                Shutdown(2);
                return;
            }
            if (reporting)
                return;
            reporting = true;
            try
            {
                UI.Warn("操作未完成。" + e.Exception.Message);
            }
            finally { reporting = false; }
        };
        SessionEnding += (_, _) => Stop();
        Exit += (_, _) => Stop();
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            tray.Text = "DeskIsle · 桌屿";
            tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
            tray.ContextMenuStrip = new Forms.ContextMenuStrip();
            tray.ContextMenuStrip.Opening += (_, e) => { e.Cancel = false; TrayMenu(); };
            tray.DoubleClick += (_, _) => ToggleVisible();
            tray.Visible = !checking;
            if (!checking)
            {
                activation = (_, _, h, _, _, _, _) =>
                {
                    if (visible && !stopping && Native.DesktopActivated(h))
                        displays.Restart();
                };
                foregroundHook = Native.SetWinEventHook(3, 3, 0, activation, 0, 0, 2);
            }
            bool first = !File.Exists(store.FileName);
            StartModules();
            Reflow();
            if (store.Recovered)
                UI.Warn("配置损坏，已保留 .bad 副本并载入备份或默认布局。");
            if (first && !state.Deduplicate)
                Notice("当前为预览。右键托盘或文件区域菜单可启用桌面图标去重。剪贴板记录默认关闭。");
            Save();
        }
        catch (Exception ex) { if (checking) Console.Error.WriteLine(ex); else UI.Warn("启动失败。" + ex.Message); Shutdown(1); }
    }
    public void Notice(string content)
    {
        if (!checking)
            tray.ShowBalloonTip(5000, "DeskIsle · 桌屿", content, Forms.ToolTipIcon.Info);
    }
    public void Save()
    {
        try
        {
            store.Save(state);
        }
        catch (Exception e) { Notice("配置写入失败，请检查磁盘与目录权限。" + e.Message); }
    }
    void Stop()
    {
        if (stopping)
            return;
        stopping = true;
        if (foregroundHook != 0)
            Native.UnhookWinEvent(foregroundHook);
        displays.Stop();
        shell.Stop();
        try
        {
            if (lease.Pending)
                lease.Restore();
        }
        catch { WarnRestore(); }
        StopModules();
        ClearSurface();
        foreach (var f in frames.Values)
            f.DisposeFrame();
        frames.Clear();
        Save();
        tray.Visible = false;
        tray.Dispose();
    }
    internal void Quit()
    {
        Stop();
        Shutdown();
    }
    public void ShellChanged() => shell.Restart();
    public void DisplayChanged() => displays.Restart();
    void Reflow()
    {
        if (stopping)
            return;
        screens = Screens.All();
        if (screens.Length == 0)
            return;
        var resolved = Layout.Resolve(state.Zones, screens);
        var zones = state.Zones.ToList();
        foreach (var id in frames.Keys.Except(zones.Select(z => z.Id)).ToArray())
        {
            frames[id].DisposeFrame();
            frames.Remove(id);
        }
        foreach (var z in zones)
        {
            if (!frames.TryGetValue(z.Id, out var f))
            {
                frames[z.Id] = f = new Frame(this, z);
                Render(f);
            }
            if (!visible)
            {
                f.Hide();
                continue;
            }
            var d = Layout.For(z, screens);
            f.ShowAt(resolved[z.Id], d);
        }
        UpdateSurface();
    }
    public bool FollowsCalendar(Zone zone, Display display) =>
        zone.Kind == Kind.Calendar && zone.DefaultSlot &&
        state.Zones.Any(t => t.Kind == Kind.Todo && t.DefaultSlot && t.Bounds == null && Layout.For(t, screens) == display);

    public void Place(Frame f, Display? resizeScreen = null)
    {
        var b = f.Area;
        var d = resizeScreen ?? screens.MinBy(s =>
        {
            var a = s.Area;
            int x = b.X + b.W / 2, y = b.Y + 12;
            return Math.Abs(x - Math.Clamp(x, a.X, a.X + a.W - 1)) + Math.Abs(y - Math.Clamp(y, a.Y, a.Y + a.H - 1));
        })!;
        Layout.Remember(f.Zone, Layout.Fit(b, d, resizeScreen == null), d);
        Reflow();
        Save();
    }
    void ToggleVisible()
    {
        if (visible && lease.Pending && !EndLease())
            return;
        visible = !visible;
        Reflow();
        if (visible && state.Deduplicate) _ = ApplyDesktopMode(false);
    }
    void ShowFrames()
    {
        if (visible) Reflow();
        else ToggleVisible();
    }
    void WarnRestore() => UI.Warn("未能确认桌面恢复。已保留恢复记录。请重试恢复，或在桌面右键 → 查看 → 显示桌面图标中检查。");
    bool EndLease()
    {
        try
        {
            lease.Restore();
            ClearSurface();
            Reflow();
            return true;
        }
        catch { WarnRestore(); return false; }
    }
    void Takeover()
    {
        if (applyingDesktopMode) return;
        if (lease.Pending || state.Deduplicate)
        {
            if (EndLease())
            {
                state.Deduplicate = false;
                Save();
            }
            return;
        }
        if (!UI.Confirm("启用并记住桌面图标去重？\nWindows 原生桌面图标将整组隐藏，桌屿将按系统坐标在原处显示未分组图标。\n\n不移动文件。隐藏悬框或退出时恢复原开关，下次显示或启动时重新启用。"))
            return;
        state.Deduplicate = true;
        visible = true;
        Save();
        Reflow();
        _ = ApplyDesktopMode(false);
    }
    string ModeLabel => lease.Pending ? "关闭去重并恢复系统图标" :
        state.Deduplicate ? "取消已记住的图标去重" : "启用并记住桌面图标去重…";

    async Task ApplyDesktopMode(bool retry)
    {
        if (checking || !visible || stopping || !state.Deduplicate || lease.Pending || applyingDesktopMode) return;
        applyingDesktopMode = true;
        try
        {
            for (int i = 0; ; i++)
            {
                if (i > 0) await Task.Delay(TimeSpan.FromSeconds(i));
                if (!visible || stopping || !state.Deduplicate || lease.Pending) return;
                bool complete = await RefreshFiles();
                if (!visible || stopping || !state.Deduplicate || lease.Pending) return;
                try
                {
                    if (!complete) throw new IOException("未能完整读取桌面。");
                    await BeginDesktopMode();
                    return;
                }
                catch (Exception e)
                {
                    if (lease.Pending && !EndLease()) return;
                    if (retry && i < 4) continue;
                    ClearSurface();
                    Reflow();
                    Notice("图标去重未生效，当前为预览。可从托盘重试。" + e.Message);
                    return;
                }
            }
        }
        finally { applyingDesktopMode = false; }
    }

    async Task BeginDesktopMode()
    {
        var shellIcons = new ShellIcons();
        if (Native.ListVisible() is bool wasVisible && shellIcons.Hidden == wasVisible)
            throw new InvalidOperationException("系统图标状态不一致，已保留原设置。");
        var map = DesktopMap.Read();
        if (map.Items.Count == 0 && desktop.Count > 0) throw new IOException("未获取桌面坐标。");
        lease.Begin(DesktopLease.ArmGuard);
        UpdateSurface(map);
        var active = lease.Active;
        await Task.Delay(450);
        if (stopping || active != lease.Active) return;
        if (Native.ListVisible() == true || !shellIcons.Hidden)
            throw new InvalidOperationException("系统仍在显示桌面图标。");
        Notice("桌面图标去重已启用。托盘可恢复系统图标。");
    }
    internal void TrayMenu()
    {
        var items = tray.ContextMenuStrip!.Items;
        var previous = items.Cast<Forms.ToolStripItem>().ToArray();
        items.Clear();
        foreach (var item in previous)
            item.Dispose();
        Forms.ToolStripMenuItem Entry(string label, Action click, Forms.ToolStripItemCollection? parent = null)
        {
            var item = new Forms.ToolStripMenuItem(label);
            item.Click += (_, _) => Dispatcher.InvokeAsync(click);
            (parent ?? items).Add(item);
            return item;
        }
        Entry(visible ? "隐藏悬框并恢复系统图标" : "显示悬框", ToggleVisible);
        Entry(ModeLabel, Takeover).Enabled = !applyingDesktopMode;
        if (state.Deduplicate && !lease.Pending && visible)
            Entry("重试桌面图标去重", () => _ = ApplyDesktopMode(false));
        if (!checking)
            Entry("开机启动（当前用户）", () => LoginStart.Set(!LoginStart.Enabled)).Checked = LoginStart.Enabled;
        Entry("在资源管理器中打开桌面", () => ShellFiles.Explore("shell:Desktop"));
        items.Add(new Forms.ToolStripSeparator());
        var manage = new Forms.ToolStripMenuItem("管理区域");
        items.Add(manage);
        foreach (var z in state.Zones)
        {
            var sub = new Forms.ToolStripMenuItem(z.Title);
            manage.DropDownItems.Add(sub);
            Entry("展开并定位", () => { ShowFrames(); frames[z.Id].Expand(); }, sub.DropDownItems);
            Entry("重命名", () => Rename(z), sub.DropDownItems);
            Entry("删除区域…", () => Remove(z), sub.DropDownItems);
        }
        var create = new Forms.ToolStripMenuItem("新增区域");
        items.Add(create);
        foreach (var k in Enum.GetValues<Kind>())
            Entry(Zone.Names[(int)k], () => AddZone(k), create.DropDownItems);
        Entry("恢复默认布局…", () =>
        {
            if (!UI.Confirm("将重置区域位置和尺寸，补回缺少的默认区域。内容不会清空。是否继续？"))
                return;
            foreach (var k in Enum.GetValues<Kind>())
            {
                if (!state.Zones.Any(z => z.Kind == k && z.DefaultSlot))
                    state.Zones.Add(Zone.Create(k));
            }
            int i = 0;
            foreach (var z in state.Zones)
            {
                z.Bounds = null;
                z.Monitor = null;
                z.OriginalArea = null;
                if (!z.DefaultSlot)
                    Center(z, ++i);
            }
            Save();
            ShowFrames();
        });
        items.Add(new Forms.ToolStripSeparator());
        PrivacyEntries((s, a) => Entry(s, a));
        items.Add(new Forms.ToolStripSeparator());
        Entry("安全退出", Quit);
    }
    void Center(Zone z, int n)
    {
        var d = screens.First(x => x.Primary);
        var a = d.Area;
        Layout.Remember(z, Layout.Fit(new(a.X + a.W / 3 + (n % 7) * 24, a.Y + a.H / 4 + (n % 7) * 25, a.W / 4, a.H / 3), d), d);
    }
    void AddZone(Kind kind)
    {
        var z = Zone.Create(kind);
        z.DefaultSlot = false;
        var name = UI.Prompt("新增区域", z.Title + " " + (state.Zones.Count(x => x.Kind == kind) + 1));
        if (name == null)
            return;
        z.Title = name;
        Center(z, state.Zones.Count);
        state.Zones.Add(z);
        ShowFrames();
        Save();
    }
    void Rename(Zone z)
    {
        var name = UI.Prompt("区域名称", z.Title);
        if (name == null)
            return;
        z.Title = name;
        Render(frames[z.Id]);
        Save();
    }
    void Remove(Zone z)
    {
        if (!UI.Confirm("删除「" + z.Title + "」及其分组、日程或待办？原文件会保留。"))
            return;
        state.Remove(z);
        Reflow();
        Save();
        RenderFiles();
    }
    public ContextMenu Menu(Frame f)
    {
        var z = f.Zone;
        var m = new ContextMenu();
        m.Add("始终展开", f.ToggleMode, z.Fixed);
        ModuleMenu(f, m);
        m.Line();
        var shade = m.Add("内容不透明度");
        foreach (var val in new[] { 20, 30, 41, 55, 70, 85, 100 })
            shade.Add($"{val}%", () =>
            {
                z.Opacity = val / 100.0;
                Save();
                Reflow();
            }, Math.Round(z.Opacity * 100) == val);
        m.Add("重命名…", () => Rename(z));
        m.Add("删除区域…", () => Remove(z));
        return m;
    }
}

