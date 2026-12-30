using System.Text.Json;

namespace DeskIsle;

interface IIcons
{
    bool Hidden
    {
        get; set;
    }
}

// ShellWindows -> top level browser -> desktop shell view. Unused methods preserve COM slot order.
class ShellIcons : IIcons
{
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IWindows
    {
        void Count(); void Item(); void NewEnum(); void Register(); void Pending(); void Revoke(); void Navigate(); void Activated();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object loc,
            [In, MarshalAs(UnmanagedType.Struct)] ref object root, int cls, out int hwnd, int options);
    }
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IProvider
    {
        void QueryService(ref Guid sid, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IBrowser browser);
    }
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBrowser
    {
        void Window(); void Help(); void InsertMenus(); void SetMenu(); void RemoveMenus(); void Status();
        void Modeless(); void Accelerator(); void Browse(); void StateStream(); void ControlWindow(); void ControlMessage();
        void ActiveView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }
    [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IView
    {
        void Mode(); void SetMode(); void Folder(); void Item(int index, out nint pidl); void Count(uint flags, out int count); void Items(); void Mark(); void Focus();
        void Position(nint pidl, out System.Drawing.Point point); void Spacing(ref System.Drawing.Point spacing); void DefaultSpacing(); void Arrange(); void Select(); void SelectPosition();
        void SetGroup(); void Group(); void SetProperty(); void Property(); void Tiles(); void ExtendedTiles(); void Text();
        void SetFlags(uint mask, uint flags);
        void GetFlags(out uint flags);
        void SortCount(); void SetSort(); void GetSort(); void GetItem(); void VisibleItem();
        void SelectedItem(); void Selection(); void SelectionState(); void Verb(); void SetSize();
        void GetSize(out int mode, out int size);
    }
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    internal static IView Open()
    {
        if (GetShellWindow() == 0)
            throw new InvalidOperationException("当前会话没有可用的 Explorer 桌面。");
        var windows = (IWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), true)!)!;
        object location = 0, root = null!;
        var provider = windows.FindWindowSW(ref location, ref root, 8, out _, 1) as IProvider
            ?? throw new InvalidOperationException("无法连接桌面 Shell。");
        Guid service = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), iid = typeof(IBrowser).GUID;
        provider.QueryService(ref service, ref iid, out var browser);
        browser.ActiveView(out object view);
        return (IView)view;
    }
    internal const uint NoIcons = 0x1000;
    public bool Hidden
    {
        get
        {
            Open().GetFlags(out var f);
            return (f & NoIcons) != 0;
        }
        set
        {
            Open().SetFlags(NoIcons, value ? NoIcons : 0);
        }
    }
}

record Lease(Guid Token, bool WasHidden);

class DesktopLease(string folder, IIcons icons)
{
    public string Journal => Path.Combine(folder, "desktop-restore.json");
    public bool Pending => File.Exists(Journal);
    public Lease? Active
    {
        get; private set;
    }
    public void Begin(Action<Lease> arm)
    {
        if (Pending)
            throw new IOException("仍有待恢复的桌面状态。");
        var lease = new Lease(Guid.NewGuid(), icons.Hidden);
        Directory.CreateDirectory(folder);
        using (var f = new FileStream(Journal, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            JsonSerializer.Serialize(f, lease);
            f.Flush(true);
        }
        try
        {
            arm(lease); // No setting change unless the independent watcher has the parent handle.
            if (!lease.WasHidden)
                icons.Hidden = true;
            if (!icons.Hidden)
                throw new InvalidOperationException("系统没有应用图标设置，已退回预览。");
            Active = lease;
        }
        catch { Restore(lease.Token); throw; }
    }
    public void Restore(Guid? token = null)
    {
        Active = null;
        if (!Pending)
            return;
        var lease = JsonSerializer.Deserialize<Lease>(File.ReadAllBytes(Journal)) ?? throw new InvalidDataException();
        if (lease.Token == Guid.Empty)
            throw new InvalidDataException();
        if (token != null && token != lease.Token)
            return;
        if (icons.Hidden != lease.WasHidden)
            icons.Hidden = lease.WasHidden;
        if (icons.Hidden != lease.WasHidden)
            throw new IOException("桌面尚未恢复。请使用托盘重试恢复。");
        File.Delete(Journal);
    }
    public static void ArmGuard(Lease lease)
    {
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\DeskIsle-" + lease.Token);
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "DeskIsle.dll"));
        info.ArgumentList.Add("--watch");
        info.ArgumentList.Add(Environment.ProcessId.ToString());
        info.ArgumentList.Add(lease.Token.ToString());
        using var child = Process.Start(info) ?? throw new IOException("无法启动恢复进程。");
        if (!ready.WaitOne(TimeSpan.FromSeconds(10)) || child.HasExited)
            throw new IOException("恢复进程未就绪。");
    }
    public int Watch(int pid, Guid token)
    {
        try
        {
            using var parent = Process.GetProcessById(pid);
            _ = parent.Handle;
            using var ready = EventWaitHandle.OpenExisting(@"Local\DeskIsle-" + token);
            ready.Set();
            while (!parent.WaitForExit(3000))
            {
                if (!Pending || JsonSerializer.Deserialize<Lease>(File.ReadAllBytes(Journal))?.Token != token)
                    return 0;
            }
        }
        catch (ArgumentException) { }
        catch { return 1; }
        for (int i = 0; i < 12; i++)
        {
            try
            {
                Restore(token);
                return 0;
            }
            catch { Thread.Sleep(2000); }
        }
        return 1;
    }
}
static class DesktopFiles
{
    public static string[] Roots() => new[]{
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolderOption.DoNotVerify),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory,Environment.SpecialFolderOption.DoNotVerify)
    }.Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    public static (List<Target> Files, bool Complete) Read(string[] roots)
    {
        List<Target> files = [];
        bool complete = roots.Length != 0;
        foreach (string dir in roots)
        {
            try
            {
                foreach (var p in Directory.EnumerateFileSystemEntries(dir))
                {
                    try
                    {
                        if ((File.GetAttributes(p) & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                            continue;
                        if (Target.Read(p) is { } file)
                            files.Add(file);
                        else
                            complete = false;
                    }
                    catch (IOException) { complete = false; }
                    catch (UnauthorizedAccessException) { complete = false; }
                }
            }
            catch (IOException) { complete = false; }
            catch (UnauthorizedAccessException) { complete = false; }
        }
        return (files, complete);
    }
}
