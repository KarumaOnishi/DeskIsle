using Pt = System.Drawing.Point;
namespace DeskIsle;

record DesktopEntry(string Path, string Label, Pt Point);
record IconPlace(int X, int Y);
record DesktopMap(List<DesktopEntry> Items, Pt Spacing, int Size)
{
    [DllImport("shell32.dll", PreserveSig=false)]
    static extern void SHGetNameFromIDList(nint pidl, uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);

    public static DesktopMap Read()
    {
        var view = ShellIcons.Open();
        var origin = Native.Origin();
        view.GetSize(out _, out int size);
        view.Count(2, out int count);
        Pt spacing = new();
        view.Spacing(ref spacing);
        List<DesktopEntry> items = [];
        for (int i=0; i<count; i++)
        {
            view.Item(i, out var pidl);
            if (pidl==0) throw new InvalidDataException();
            try
            {
                view.Position(pidl, out var pos);
                pos.Offset(origin);
                SHGetNameFromIDList(pidl, 0x80028000, out var path);
                SHGetNameFromIDList(pidl, 0, out var label);
                items.Add(new(path,label,pos));
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
        return new(items,spacing,Math.Clamp(size,16,256));
    }
    public static void Probe()
    {
        var raw=Marshal.GetIUnknownForObject(ShellIcons.Open());
        var iid=new Guid("37A378C0-F82D-11CE-AE65-08002B2E1262");
        var hr=Marshal.QueryInterface(raw,in iid,out var ptr);
        if(ptr!=0) Marshal.Release(ptr);
        Marshal.Release(raw);
        Console.WriteLine($"IShellFolderView QI={hr:X8}");
        var map=Read();
        var ordered=map.Items.OrderBy(i=>i.Path,StringComparer.Ordinal).Select(i=>$"{i.Path}|{i.Point.X}|{i.Point.Y}");
        var digest=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",ordered)));
        Console.WriteLine("Layout digest="+Convert.ToHexString(digest));
        Console.WriteLine($"items={map.Items.Count} files={map.Items.Count(x=>System.IO.Path.IsPathFullyQualified(x.Path))} spacing={map.Spacing} size={map.Size} distinct={map.Items.Select(i=>i.Point).Distinct().Count()}");
    }
}
