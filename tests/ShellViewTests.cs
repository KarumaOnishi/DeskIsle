using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Interop;
using DeskIsle;
partial class Tests
{
    [ComImport, Guid("DFD3B6B5-C10C-4BE9-85F6-A66969F402F6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IExplorerBrowser
    {
        void Initialize(nint hwnd, ref System.Drawing.Rectangle rect, nint settings);
        void Destroy();
        void SetRect(); void SetPropertyBag(); void SetEmptyText(); void SetFolderSettings(); void Advise(); void Unadvise();
        void SetOptions(uint flags); void GetOptions();
        void BrowseToIDList(nint pidl, uint flags);
        void BrowseToObject(); void FillFromObject(); void RemoveAll();
        void GetCurrentView(ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out ShellIcons.IView view);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHParseDisplayName(string path, nint context, out nint pidl, uint mask, out uint attrs);

    // This test never obtains the desktop view for writing. Only the private embedded ExplorerBrowser
    // pointing to a disposable directory receives SetFlags. Do not persist its view state.
    static async Task ShellViewTest(string path)
    {
        using var host = new HwndSource(new HwndSourceParameters("DeskIsle isolated Shell test")
        {
            WindowStyle = unchecked((int)0x80000000),
            Width = 400,
            Height = 260
        });
        var browser = (IExplorerBrowser)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("71F96385-DDD6-48D3-A0C1-AE06E8B055FB"), true)!)!;
        var rect = new System.Drawing.Rectangle(0, 0, 400, 260);
        browser.Initialize(host.Handle, ref rect, 0);
        try
        {
            browser.SetOptions(0x89);
            SHParseDisplayName(path, 0, out var pidl, 0, out _);
            try
            {
                browser.BrowseToIDList(pidl, 0);
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
            await Task.Delay(450);
            Guid iid = typeof(ShellIcons.IView).GUID;
            browser.GetCurrentView(ref iid, out var isolated);
            isolated.GetFlags(out var original);
            Check((original & 0x20) == 0, "private Shell view is not desktop");
            const uint mask = ShellIcons.NoIcons;
            try
            {
                isolated.SetFlags(mask, (original ^ mask) & mask);
                await Task.Delay(180);
                isolated.GetFlags(out uint current);
                Console.WriteLine($"Private Shell flags: {original:X8} -> {current:X8}");
                Check(((current ^ original) & mask) != 0, "real IFolderView2 flag in isolated ExplorerBrowser");
            }
            finally { isolated.SetFlags(mask, original & mask); }
            isolated.GetFlags(out var final);
            Check(((final ^ original) & mask) == 0, "real IFolderView2 flag restored");
            Marshal.ReleaseComObject(isolated);
        }
        finally { browser.Destroy(); Marshal.ReleaseComObject(browser); }
    }
}
