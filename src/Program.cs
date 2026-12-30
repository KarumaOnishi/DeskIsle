namespace DeskIsle;

static class Program
{
    internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskIsle");
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--check"])
            return Diagnose();
        var lease = new DesktopLease(Folder, new ShellIcons());
        if (args is ["--watch", var pid, var token])
            return lease.Watch(int.Parse(pid), Guid.Parse(token));
        string stopSignal = @"Local\DeskIsle-exit-" + Environment.UserName;
        if (args is ["--exit"])
        {
            if (!EventWaitHandle.TryOpenExisting(stopSignal, out var running)) return 1;
            using (running) running.Set();
            return 0;
        }
        using var single = new Mutex(true, @"Local\DeskIsle-v1-" + Environment.UserName, out var first);
        if (!first)
        {
            if (args.Contains("--startup")) return 0;
            UI.Warn("桌屿已在运行，请使用系统托盘菜单。");
            return 1;
        }
        try
        {
            for (int i = 0; lease.Pending; i++)
            {
                try { lease.Restore(); }
                catch when (args.Contains("--startup") && i < 8) { Thread.Sleep(1500); }
            }
            if (args is ["--restore"])
                return 0;
            var store = new Store(Folder);
            var state = store.Load();
            if (args.Contains("--reset-folders"))
                foreach (var zone in state.Zones.Where(z => z.DefaultSlot && z.Kind == Kind.Folders))
                {
                    zone.Bounds = zone.OriginalArea = null;
                    zone.Monitor = null;
                }
            if (args.Contains("--square-columns")) Layout.SquareColumns(state, Screens.All());
            if (args.Contains("--balance-layout")) Layout.Balance(state);
            if (args.Contains("--enable-startup")) LoginStart.Set(true);
            if (args.Contains("--enable-deduplication")) state.Deduplicate = true;
            var app = new Isle(store, state, lease);
            using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, stopSignal);
            var registration = ThreadPool.RegisterWaitForSingleObject(exit, (_, _) =>
                app.Dispatcher.InvokeAsync(() => app.Quit()), null, Timeout.Infinite, true);
            try { return app.Run(); }
            finally { registration.Unregister(null); }
        }
        catch (Exception e)
        {
            UI.Warn("无法启动桌屿。" + e.Message + "\n若桌面图标仍隐藏，可在桌面右键 → 查看 → 显示桌面图标。");
            return 1;
        }
        finally
        {
            if (lease.Active != null)
                try
                {
                    lease.Restore();
                }
                catch { }
        }
    }
    // Runs the real windows against an empty, temporary desktop. No shell state or clipboard writes.
    static int Diagnose()
    {
        string dir = Path.Combine(Path.GetTempPath(), "DeskIsle-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var store = new Store(dir);
            var app = new Isle(store, new State(), new DesktopLease(dir, new ShellIcons()), Directory.CreateDirectory(Path.Combine(dir, "desktop")).FullName);
            var timer = UI.Timer(1400, () =>
            {
                var frames = app.Windows.OfType<Frame>().ToList();
                bool ok = frames.Count == 6 && frames.All(f => f.View != null && f.IsLoaded && f.ActualWidth > 0 && f.ActualHeight > 0)
                    && File.Exists(store.FileName) && store.Load().Known != null;
                app.Shutdown(ok ? 0 : 3);
            });
            timer.Start();
            return app.Run();
        }
        catch { return 4; }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
