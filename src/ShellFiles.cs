using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DeskIsle;

static class ShellFiles
{
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageFactory
    {
        void GetImage(System.Drawing.Size size, uint flags, out nint bitmap);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, nint context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IImageFactory image);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath(ref Guid guid, uint flags, nint token, out nint path);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ExecuteInfo
    {
        public int size, mask;
        public nint owner;
        public string verb, file;
        public nint args, dir;
        public int show;
        public nint instance, id, className, key;
        public uint hotkey;
        public nint icon, process;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool ShellExecuteEx(ref ExecuteInfo info);
    static readonly SemaphoreSlim slots = new(3);
    static readonly Dictionary<string, BitmapSource> cache = [];
    public static Task<BitmapSource?> ImageFor(Target t, int size, DateTime? write) =>
        ImageFor(t.Path, size, t, write);
    public static async Task<BitmapSource?> ImageFor(string path, int size, Target? t, DateTime? write)
    {
        var id = t?.Key + ":" + size + ":" + write?.Ticks + ":" + path;
        lock (cache)
        if (cache.TryGetValue(id, out var hit))
            return hit;
        await slots.WaitAsync();
        try
        {
            var result = await Task.Run(() =>
            {
                if (t != null && !t.Live)
                    return null;
                Guid iid = typeof(IImageFactory).GUID;
                SHCreateItemFromParsingName(path, 0, ref iid, out var img);
                nint h = 0;
                try
                {
                    img.GetImage(new(size, size), size <= 32 ? 4u : 0u, out h);
                    var source = Imaging.CreateBitmapSourceFromHBitmap(h, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    return source;
                }
                finally { if (h != 0) DeleteObject(h); Marshal.ReleaseComObject(img); }
            });
            if (result != null)
            lock (cache)
            {
                if (cache.Count >= 240)
                    cache.Remove(cache.Keys.First());
                cache[id] = result;
            }
            return result;
        }
        catch (Exception e) when (e is COMException or ArgumentException or IOException or UnauthorizedAccessException or InvalidCastException) { return null; }
        finally { slots.Release(); }
    }
    public static string? Known(Guid id)
    {
        if (SHGetKnownFolderPath(ref id, 0x4000, 0, out var p) != 0)
            return null;
        try
        {
            return Marshal.PtrToStringUni(p);
        }
        finally { Marshal.FreeCoTaskMem(p); }
    }
    public static void Explore(string argument)
    {
        try
        {
            var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false, Arguments = argument };
            Process.Start(info);
        }
        catch (Exception e) { UI.Warn(e.Message); }
    }
    public static async void Invoke(Target file, string action = "open")
    {
        if (!await Task.Run(() => file.Live))
        {
            UI.Warn("原项目已移动、被替换或暂时无法访问。请重新添加链接。");
            return;
        }
        try
        {
            if (action == "select")
                Explore("/select,\"" + file.Path + "\"");
            else if (action == "properties")
            {
                var info = new ExecuteInfo { size = Marshal.SizeOf<ExecuteInfo>(), mask = 0x10c, verb = "properties", file = file.Path, show = 1 };
                if (!ShellExecuteEx(ref info))
                    throw new System.ComponentModel.Win32Exception();
            }
            else if (file.Directory)
                Explore("\"" + file.Path + "\"");
            else
                Process.Start(new ProcessStartInfo(file.Path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(file.Path)! });
        }
        catch (Exception e) { UI.Warn("无法打开项目。" + e.Message); }
    }
}
