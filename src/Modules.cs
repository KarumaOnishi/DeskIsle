namespace DeskIsle;

partial class Isle
{
    readonly List<FileSystemWatcher> watchers = [];
    readonly DispatcherTimer fileDelay;
    readonly SemaphoreSlim scanLock = new(1, 1);
    readonly string[] roots;
    List<Target> desktop = [];
    readonly Dictionary<string, DateTime?> modified = [];
    void StartModules()
    {
        StartWidgets();
        if (checking || !state.Deduplicate) _ = RefreshFiles();
        else _ = ApplyDesktopMode(true);
    }
    void StopModules()
    {
        StopWidgets();
        fileDelay.Stop();
        foreach (var w in watchers)
            w.Dispose();
    }
    void Watch()
    {
        var dirs = roots.Concat(References().Select(f => Path.GetDirectoryName(f.Path)).OfType<string>()
            .Where(path => !path.StartsWith(@"\\"))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var w in watchers.ToArray())
        {
            if (dirs.Contains(w.Path))
                continue;
            w.Dispose();
            watchers.Remove(w);
        }
        foreach (var dir in dirs.Except(watchers.Select(w => w.Path), StringComparer.OrdinalIgnoreCase).ToList())
        {
            try
            {
                var w = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Attributes };
                w.Created += Changed;
                w.Deleted += Changed;
                w.Changed += Changed;
                w.Renamed += Renamed;
                w.Error += (_, _) => Dispatcher.InvokeAsync(() => { watchers.Remove(w); w.Dispose(); if (!stopping) fileDelay.Restart(); });
                w.EnableRaisingEvents = true;
                watchers.Add(w);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
    }
    IEnumerable<Target> References() => state.Links.Select(l => l.File).Concat(state.Jobs.Select(j => j.Attachment).OfType<Target>());
    bool Relevant(string path) => roots.Contains(Path.GetDirectoryName(path), StringComparer.OrdinalIgnoreCase) ||
        References().Any(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
    void Changed(object sender, FileSystemEventArgs e) => Dispatcher.InvokeAsync(() =>
    {
        if (!stopping && Relevant(e.FullPath))
            fileDelay.Restart();
    });
    void Renamed(object sender, RenamedEventArgs e) => Dispatcher.InvokeAsync(async () =>
    {
        if (stopping || !(Relevant(e.OldFullPath) || Relevant(e.FullPath)))
            return;
        if (References().Any(f => f.Path.Equals(e.OldFullPath, StringComparison.OrdinalIgnoreCase)) &&
            await Task.Run(() => Target.Read(e.FullPath)) is { } t)
            state.RefreshTargets([t]);
        fileDelay.Restart();
    });
    async Task<bool> RefreshFiles()
    {
        await scanLock.WaitAsync();
        try
        {
            if (stopping)
                return false;
            Watch();
            var refs = References().ToList();
            var result = await Task.Run(() =>
            {
                var scan = DesktopFiles.Read(roots);
                var live = scan.Files.Concat(refs.Select(f => Target.Read(f.Path)).OfType<Target>()).DistinctBy(f => f.Key).ToList();
                var dates = live.ToDictionary(f => f.Key, f =>
                {
                    try
                    {
                        return (DateTime?)File.GetLastWriteTime(f.Path);
                    }
                    catch { return null; }
                });
                return (scan, dates);
            });
            if (stopping)
                return false;
            desktop = result.scan.Files;
            modified.Clear();
            foreach (var p in result.dates)
                modified.Add(p.Key, p.Value);
            state.Scan(desktop, result.scan.Complete);
            if (!result.scan.Complete && lease.Active != null)
            {
                EndLease();
                Notice("桌面读取不全，已暂停接管。");
            }
            Save();
            RenderFiles();
            UpdateAttachments();
            return result.scan.Complete;
        }
        catch (Exception)
        {
            if (lease.Active != null)
                EndLease();
            Notice("无法刷新文件，请检查桌面目录与访问权限。");
            return false;
        }
        finally { scanLock.Release(); }
    }
    void RenderFiles()
    {
        UpdateSurface();
        foreach (var f in frames.Values.Where(f => f.Zone.Kind <= Kind.Work))
            Render(f);
    }
    void Render(Frame f)
    {
        f.SetTitle(f.Zone.Title);
        if (f.Zone.Kind <= Kind.Work)
            FileView(f);
        else
            WidgetView(f);
    }
    void ModuleMenu(Frame f, ContextMenu m)
    {
        if (f.Zone.Kind <= Kind.Work)
            FileOptions(f, m);
        else
            WidgetMenu(f, m);
    }
    public bool CanDrop(Frame f, IDataObject data)
    {
        try
        {
            return (f.Zone.Kind <= Kind.Work || f.Zone.Kind == Kind.Todo) && data.GetDataPresent(DataFormats.FileDrop);
        }
        catch (COMException) { return false; }
    }
    public async void Drop(Frame f, IDataObject data, object? before)
    {
        if (data.GetData(DataFormats.FileDrop) is not string[] paths)
            return;
        f.Hold();
        try
        {
            var files = await Task.Run(() => paths.Select(Target.Read).OfType<Target>().ToList());
            if (files.Count != paths.Length)
                Notice("部分项目无法读取可靠身份，已跳过。");
            var z = f.Zone;
            if (!state.Zones.Contains(z))
                return;
            else if (z.Kind == Kind.Todo)
                AddJobs(f, files);
            else
            {
                if (z.Kind == Kind.Folders && files.Any(x => !x.Directory))
                    Notice("Folders 只接受文件夹。");
                if (before is Link && files.Any(x => state.Links.Any(l => l.Zone == z.Id && l.File.Key == x.Key)))
                    z.Sort = Order.Manual;
                state.Assign(z, files, before as Link);
            }
            Save();
            await RefreshFiles();
        }
        finally { f.Release(); }
    }
    partial void FileView(Frame f);
    partial void FileOptions(Frame f, ContextMenu menu);
    partial void StartWidgets();
    partial void StopWidgets();
    partial void WidgetView(Frame f);
    partial void WidgetMenu(Frame f, ContextMenu m);
    partial void AddJobs(Frame f, List<Target> files);
    partial void UpdateAttachments();
    partial void PrivacyEntries(Action<string, Action> add);
}
