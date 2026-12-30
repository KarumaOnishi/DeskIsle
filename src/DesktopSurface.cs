using System.Windows.Interop;
using System.Windows.Media.Effects;
using Pt = System.Drawing.Point;

namespace DeskIsle;

record LooseIcon(string Id, string Path, string Label, Pt Position, Target? File);

partial class Isle
{
    readonly List<IconSurface> surfaces = [];
    readonly HashSet<string> picked = [];
    string[] dragging = [];
    string topology = "";
    DesktopMap? lastMap;

    internal static List<LooseIcon> ProjectIcons(State state, List<Target> files, DesktopMap map, Display[] screens, string topology)
    {
        var positions = map.Items.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var result = new List<LooseIcon>();
        int w = Math.Max(48, map.Spacing.X), h = Math.Max(60, map.Spacing.Y);
        var pending = new List<LooseIcon>();
        void Place(string id, DesktopEntry entry, Target? target)
        {
            var p = state.DesktopPositions?.GetValueOrDefault(topology + id) is {} saved
                ? new Pt(saved.X, saved.Y) : entry.Point;
            var icon = new LooseIcon(id,entry.Path,entry.Label,p,target);
            if (screens.Any(d => Contains(d.Area,p))) result.Add(icon);
            else pending.Add(icon);
        }
        foreach (var file in state.Loose(files).OrderByDescending(f=>state.DesktopPositions?.ContainsKey(topology+f.Key)==true))
        {
            var original = positions.GetValueOrDefault(file.Path) ??
                new DesktopEntry(file.Path,file.Name,new Pt(int.MinValue,int.MinValue));
            Place(file.Key,original,file);
        }
        foreach (var item in map.Items.Where(i => i.Path.StartsWith("::{",StringComparison.Ordinal)))
            Place(item.Path,item,null);
        // Reserve real shell positions first. Only items without usable coordinates need a free cell.
        var used = new HashSet<Pt>();
        foreach (var icon in result.ToArray())
            if (!used.Add(icon.Position)) { result.Remove(icon); pending.Add(icon); }
        foreach (var icon in pending)
        {
            Pt? free = null;
            foreach (var d in screens.OrderByDescending(d => d.Primary))
            {
                var a = d.Area;
                for (int x=a.X+Math.Max(0,(w-map.Size)/2); x+map.Size<=a.X+a.W && free==null; x+=w)
                    for (int y=a.Y+2; y+map.Size<=a.Y+a.H; y+=h)
                        if (!used.Any(p=>Math.Abs(p.X-x)<w-1 && Math.Abs(p.Y-y)<h-1))
                        { free=new Pt(x,y);break; }
                if (free!=null) break;
            }
            if(free==null) throw new IOException("桌面没有足够空位，已恢复系统图标。");
            used.Add(free.Value);
            result.Add(icon with { Position=free.Value });
        }
        return result;
    }
    static bool Contains(Box area, Pt p) => p.X>=area.X && p.X<area.X+area.W && p.Y>=area.Y && p.Y<area.Y+area.H;
    void ClearSurface()
    {
        foreach(var layer in surfaces) layer.Close();
        surfaces.Clear();
        picked.Clear();
        lastMap=null;
    }
    internal void LowerSurfaces()
    {
        foreach(var layer in surfaces) layer.Lower();
    }
    internal void UpdateSurface(DesktopMap? snapshot=null)
    {
        if (lease.Active==null || stopping || !visible || screens.Length==0) return;
        try
        {
            var key=string.Join(";",screens.OrderBy(d=>d.Id).Select(d=>$"{d.Id}/{d.Area}/{d.Scale}"))+"|";
            if (key!=topology || surfaces.Count==0)
            {
                ClearSurface();
                topology=key;
                foreach(var screen in screens)
                    surfaces.Add(new IconSurface(this,screen));
            }
            var map = snapshot ?? DesktopMap.Read();
            lastMap=map;
            var icons=ProjectIcons(state,desktop,map,screens,topology);
            picked.IntersectWith(icons.Select(i=>i.Id));
            foreach(var layer in surfaces)
                layer.Paint(icons.Where(i=>Contains(layer.Screen.Area,i.Position)),map);
        }
        catch
        {
            if (snapshot!=null) throw;
            EndLease();
            Notice("读取原始坐标失败，已恢复系统图标。");
        }
    }
    void Highlight()
    {
        foreach(var layer in surfaces) layer.Highlight();
    }
    void DragFiles(UIElement source, string[] paths)
    {
        dragging=paths;
        foreach(var layer in surfaces) layer.Receive(true);
        try { DragDrop.DoDragDrop(source,new DataObject(DataFormats.FileDrop,paths),DragDropEffects.Link|DragDropEffects.Copy); }
        finally
        {
            dragging=[];
            foreach(var layer in surfaces) layer.Receive(false);
        }
    }
    void ReturnToDesktop(Pt drop)
    {
        if(lastMap==null || dragging.Length==0) return;
        var moved=dragging.Select(p=>desktop.FirstOrDefault(t=>string.Equals(t.Path,p,StringComparison.OrdinalIgnoreCase)))
            .OfType<Target>().Where(t=>t.Live).DistinctBy(t=>t.Key).ToList();
        if(moved.Count==0) { Notice("外部引用不会搬到桌面。");return; }
        var area=screens.FirstOrDefault(s=>Contains(s.Area,drop))?.Area;
        if(area==null)return;
        int size=lastMap.Size, step=Math.Max(lastMap.Spacing.Y,size+35);
        int x=Math.Clamp(drop.X-size/2,area.X,area.X+area.W-size);
        int y=Math.Clamp(drop.Y-size/2,area.Y,area.Y+area.H-size-32);
        state.DesktopPositions ??= [];
        foreach(var file in moved)
        {
            state.Links.RemoveAll(l=>l.File.Key==file.Key);
            state.DesktopPositions[topology+file.Key]=new(x,y);
            y+=step;
            if(y+step>area.Y+area.H){y=area.Y+2;x+=Math.Max(size+10,lastMap.Spacing.X);}
        }
        Save(); RenderFiles();
    }

    internal sealed class IconSurface : Window
    {
        readonly Isle owner;
        public readonly Display Screen;
        readonly Canvas canvas=new(){ClipToBounds=true};
        readonly nint hwnd;
        readonly Dictionary<LooseIcon,Border> cells=[];
        static readonly Brush hit=UI.Black(1.0/255);
        static readonly Brush highlight=new SolidColorBrush(Color.FromArgb(110,60,136,200));
        public IconSurface(Isle owner,Display screen)
        {
            this.owner=owner; Screen=screen;
            WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true; Background=Brushes.Transparent;
            ShowInTaskbar=false; ShowActivated=false; UseLayoutRounding=true;
            Content=canvas; FontFamily=new("Microsoft YaHei UI"); AllowDrop=true;
            var a=screen.Area;
            Width=a.W/screen.Scale; Height=a.H/screen.Scale;
            hwnd=new WindowInteropHelper(this).EnsureHandle();
            Native.Tool(hwnd);
            Show();
            Native.SetWindowPos(hwnd,0,a.X,a.Y,a.W,a.H,0x14);
            Lower();
            Activated+=(_,_)=>Dispatcher.InvokeAsync(()=>{ if(IsVisible) Lower(); });
            PreviewDragOver+=(_,e)=>{e.Effects=owner.dragging.Length==0?DragDropEffects.None:DragDropEffects.Link;e.Handled=true;};
            PreviewDrop+=(_,e)=>{
                e.Handled=true;e.Effects=DragDropEffects.Link;
                if(Native.GetCursorPos(out var p)) owner.ReturnToDesktop(p);
            };
            if(screen.Primary && !owner.checking) ListenForMarquee();
        }
        public void Lower()=>Native.Lower(hwnd);
        public void Receive(bool on)=>canvas.Background=on?hit:null;
        public void Highlight()
        {
            foreach(var (icon,cell) in cells)
                cell.Background=owner.picked.Contains(icon.Id)?highlight:cell.IsMouseOver?UI.Black(.2):hit;
        }
        void Open(LooseIcon icon)
        {
            if(icon.File!=null) ShellFiles.Invoke(icon.File);
            else ShellFiles.Explore("shell:"+icon.Path);
        }
        public void Paint(IEnumerable<LooseIcon> icons, DesktopMap map)
        {
            Lower();
            cells.Clear();canvas.Children.Clear();
            double scale=Screen.Scale;
            double width=Math.Max(map.Size+4,map.Spacing.X-2)/scale;
            foreach(var icon in icons)
            {
                var img=new Image{Width=map.Size/scale,Height=map.Size/scale};
                img.Loaded+=async (_,_)=>{
                    try {img.Source=await ShellFiles.ImageFor(icon.Path,map.Size,icon.File,null);}
                    catch { /* Keep the clickable label for unsupported namespace items. */ }
                };
                var label=UI.Text(icon.Label,12);
                label.TextAlignment=TextAlignment.Center;
                label.TextWrapping=TextWrapping.Wrap;
                label.MaxHeight=34;
                label.Effect=new DropShadowEffect{ShadowDepth=1,BlurRadius=3,Opacity=.95};
                var stack=new StackPanel();
                stack.Children.Add(img);stack.Children.Add(label);
                var cell=new Border{Width=width,Child=stack,ToolTip=icon.File?.Path??icon.Label};
                Canvas.SetLeft(cell,(icon.Position.X-Screen.Area.X)/scale-(width-img.Width)/2);
                Canvas.SetTop(cell,(icon.Position.Y-Screen.Area.Y)/scale);
                cells[icon]=cell;
                canvas.Children.Add(cell);
                cell.MouseEnter+=(_,_)=>Highlight();cell.MouseLeave+=(_,_)=>Highlight();
                Point? pressed=null;
                cell.MouseLeftButtonDown+=(_,e)=>{
                    e.Handled=true;
                    if(e.ClickCount==2){pressed=null;Open(icon);return;}
                    if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){
                        if(!owner.picked.Add(icon.Id))owner.picked.Remove(icon.Id);
                    }else{
                        if(!owner.picked.Contains(icon.Id))owner.picked.Clear();
                        owner.picked.Add(icon.Id);
                    }
                    owner.Highlight();
                    pressed=e.GetPosition(canvas);cell.CaptureMouse();
                };
                cell.MouseLeftButtonUp+=(_,_)=>{pressed=null;cell.ReleaseMouseCapture();};
                cell.MouseMove+=(_,e)=>{
                    if(pressed==null || e.LeftButton!=MouseButtonState.Pressed || (e.GetPosition(canvas)-pressed.Value).Length<5)return;
                    pressed=null;cell.ReleaseMouseCapture();
                    var files=owner.desktop.Where(f=>owner.picked.Contains(f.Key) && f.Live).Select(f=>f.Path).ToArray();
                    if(files.Length>0)owner.DragFiles(cell,files);
                };
                var menu=new ContextMenu();
                menu.Add("打开",()=>Open(icon));
                if(icon.File is {} t)
                {
                    menu.Add("在资源管理器中定位",()=>ShellFiles.Invoke(t,"select"));
                    menu.Add("复制",()=>{if(t.Live)Clipboard.SetDataObject(WorkFiles.Transfer([t],false),true);});
                    var move=menu.Add("移到区域");
                    foreach(var zone in owner.state.Zones.Where(z=>z.Kind<=Kind.Work && (z.Kind!=Kind.Folders || t.Directory)))
                        move.Add(zone.Title,()=>{if(t.Live){owner.state.Assign(zone,[t]);owner.Save();owner.RenderFiles();}});
                    menu.Add("属性",()=>ShellFiles.Invoke(t,"properties"));
                }
                cell.ContextMenu=menu;
            }
            Highlight();
        }

        // Observe only mouse button transitions to start a selection on empty wallpaper.
        // The transparent pixels otherwise leave Explorer's desktop and context menu usable.
        [StructLayout(LayoutKind.Sequential)]
        struct Device {public ushort Page,Usage;public uint Flags;public nint Target;}
        [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(Device[] devices,uint count,uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(nint h,uint cmd,byte[] data,ref uint size,uint header);
        [DllImport("user32.dll")] static extern nint WindowFromPoint(Pt p);
        Pt? origin;
        readonly byte[] packet=new byte[64];
        readonly System.Windows.Shapes.Rectangle marquee=new(){IsHitTestVisible=false,Stroke=Brushes.LightSkyBlue,Fill=highlight,StrokeThickness=1};
        void ListenForMarquee()
        {
            var source=HwndSource.FromHwnd(hwnd)!;
            source.AddHook(Input);
            bool Register(uint flags,nint handle)=>RegisterRawInputDevices([new Device{Page=1,Usage=2,Flags=flags,Target=handle}],1,(uint)Marshal.SizeOf<Device>());
            if(Register(0x100,hwnd)) Closed+=(_,_)=>Register(1,0);
        }
        nint Input(nint window,int msg,nint w,nint l,ref bool handled)
        {
            if(msg!=0xff || owner.dragging.Length!=0)return 0;
            uint length=(uint)packet.Length;
            if(GetRawInputData(l,0x10000003,packet,ref length,24)!=48 || BitConverter.ToUInt32(packet)!=0)return 0;
            int flags=BitConverter.ToUInt16(packet,28);
            if(origin==null && ((flags&1)==0 || !owner.surfaces.Any(layer=>layer.cells.Count>0)))return 0;
            if(!Native.GetCursorPos(out var p))return 0;
            if((flags&1)!=0 && Native.DesktopActivated(WindowFromPoint(p)))
            {
                origin=p;
                owner.picked.Clear();
            }
            if(origin is not {} start)return 0;
            var rect=new Rect(new Point(start.X,start.Y),new Point(p.X,p.Y));
            owner.picked.Clear();
            foreach(var layer in owner.surfaces)
            {
                var a=layer.Screen.Area;var s=layer.Screen.Scale;
                layer.canvas.Children.Remove(layer.marquee);
                if((flags&2)==0 && rect.Width>3 && rect.Height>3)
                {
                    Canvas.SetLeft(layer.marquee,(rect.X-a.X)/s);Canvas.SetTop(layer.marquee,(rect.Y-a.Y)/s);
                    layer.marquee.Width=rect.Width/s;layer.marquee.Height=rect.Height/s;
                    layer.canvas.Children.Add(layer.marquee);
                }
                foreach(var (icon,cell) in layer.cells)
                    if(rect.IntersectsWith(new Rect(Canvas.GetLeft(cell)*s+a.X,Canvas.GetTop(cell)*s+a.Y,cell.ActualWidth*s,cell.ActualHeight*s)))
                        owner.picked.Add(icon.Id);
                layer.Highlight();
            }
            if((flags&2)!=0)origin=null;
            return 0;
        }
    }
}
