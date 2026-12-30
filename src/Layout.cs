namespace DeskIsle;

[Flags]
enum Edge { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

static class Layout
{
    public const int DaySide = 25;
    public const int CalendarWidth = 12 + 7 * (DaySide + 4);

    public static void SquareColumns(State state, Display[] displays)
    {
        var current = Resolve(state.Zones, displays);
        foreach (var zone in state.Zones.Where(z => z.DefaultSlot && z.Kind >= Kind.Calendar))
        {
            if (zone.Kind == Kind.Todo && zone.Bounds == null) continue;
            var screen = For(zone, displays);
            if (screen.Primary) continue;
            var area = screen.Area;
            var width = (int)Math.Round(CalendarWidth * screen.Scale);
            int left = zone.Kind == Kind.Clipboard ? area.X + area.W - width : area.X;
            Remember(zone, Fit(current[zone.Id] with { X = left, W = width }, screen), screen);
        }
    }
    public static void Balance(State state)
    {
        foreach (var zone in state.Zones.Where(z => z.DefaultSlot))
        {
            zone.Bounds = null;
            zone.OriginalArea = null;
            zone.Monitor = null;
            if (zone.Kind == Kind.Control) zone.Title = Zone.Names[(int)Kind.Control];
        }
    }

    public static Box Resize(Box initial, Display d, Edge edge, int dx, int dy, bool reserveTodo = false)
    {
        var a = d.Area;
        int left = initial.X, right = left + initial.W, top = initial.Y, bottom = top + initial.H;
        int minWidth = Math.Min(a.W, (int)(176 * d.Scale));
        int minHeight = Math.Min(a.H, (int)(104 * d.Scale));
        int limit = a.Y + a.H - (reserveTodo ? Gap(d) + (int)(108 * d.Scale) : 0);
        if (edge.HasFlag(Edge.Left)) left = Math.Clamp(left + dx, a.X, right - minWidth);
        if (edge.HasFlag(Edge.Right)) right = Math.Clamp(right + dx, left + minWidth, a.X + a.W);
        if (edge.HasFlag(Edge.Top)) top = Math.Clamp(top + dy, a.Y, bottom - minHeight);
        if (edge.HasFlag(Edge.Bottom)) bottom = Math.Clamp(bottom + dy, top + minHeight, Math.Max(top + minHeight, limit));
        return new(left, top, right - left, bottom - top);
    }
    static int Gap(Display d) => (int)Math.Round(8 * d.Scale);
    public static Display For(Zone z, Display[] screens) =>
        screens.FirstOrDefault(d => d.Id == z.Monitor) ??
        (z.Monitor == null && z.Kind >= Kind.Calendar ? screens.FirstOrDefault(d => !d.Primary) : null) ??
        screens.First(d => d.Primary);
    public static Box Fit(Box b, Display d, bool snap = false)
    {
        var a = d.Area;
        int w = Math.Clamp(b.W, Math.Min(a.W, (int)(176 * d.Scale)), a.W);
        int h = Math.Clamp(b.H, Math.Min(a.H, (int)(104 * d.Scale)), a.H);
        int x = Math.Clamp(b.X, a.X, a.X + a.W - w), y = Math.Clamp(b.Y, a.Y, a.Y + a.H - h);
        if (snap)
        {
            int gap = (int)(12 * d.Scale);
            if (x - a.X < gap)
                x = a.X;
            else if (a.X + a.W - x - w < gap)
                x = a.X + a.W - w;
            if (y - a.Y < gap)
                y = a.Y;
            else if (a.Y + a.H - y - h < gap)
                y = a.Y + a.H - h;
        }
        return new(x, y, w, h);
    }
    public static void Remember(Zone z, Box b, Display d)
    {
        z.Monitor = d.Id;
        z.OriginalArea = d.Area;
        z.Bounds = b with
        {
            X = b.X - d.Area.X,
            Y = b.Y - d.Area.Y
        };
    }
    public static Dictionary<Guid, Box> Resolve(IList<Zone> zones, Display[] displays)
    {
        Dictionary<Guid, Box> map = [];
        int lost = 0;
        foreach (var z in zones.OrderBy(z => z.Kind))
        {
            var d = For(z, displays);
            var a = d.Area;
            int w = a.W, h = a.H;
            int gap = Gap(d);
            int cal = (int)Math.Min(h * .48, 352 * d.Scale);
            var fallback = d.Primary && z.Kind >= Kind.Calendar;
            int side = (int)Math.Round(CalendarWidth * d.Scale);
            int column = Math.Min(w / 3, Math.Max(w / 5, (int)(280 * d.Scale)));
            int shortHeight = (int)Math.Min(h * .36, 144 * d.Scale);
            int stack = fallback ? h - h / 2 : (int)Math.Round(h * .74);
            int top = fallback ? h / 2 : 0;
            if (fallback)
                cal = h / 4;
            Box b = z.Kind switch
            {
                Kind.Control => new(0, 0, column, shortHeight),
                Kind.Folders => new(w - 2 * column, 0, column, shortHeight),
                Kind.Work => new(w - column, 0, column, (int)Math.Min(h * (displays.Length == 1 ? .48 : .86), 800 * d.Scale)),
                Kind.Calendar => new(0, top, side, cal),
                Kind.Todo => new(0, top + cal + gap, side, stack - cal - gap),
                _ => new(w - side, top, side, stack)
            };
            if (z.Kind == Kind.Todo && z.DefaultSlot && z.Bounds == null &&
                zones.FirstOrDefault(q => q.Kind == Kind.Calendar && q.DefaultSlot && For(q, displays) == d) is { } c)
            {
                var above = map[c.Id];
                b = b with
                {
                    X = above.X - a.X,
                    Y = above.Y - a.Y + above.H + gap,
                    W = above.W
                };
                b = b with
                {
                    H = Math.Min(b.H, h - b.Y)
                };
            }
            if (z.Bounds is { } saved && z.Monitor == d.Id && z.OriginalArea is { W: > 0, H: > 0 } prior)
            {
                double sx = (double)w / prior.W, sy = (double)h / prior.H;
                b = new((int)Math.Round(saved.X * sx), (int)Math.Round(saved.Y * sy),
                    (int)Math.Round(saved.W * sx), (int)Math.Round(saved.H * sy));
            }
            else if (z.Monitor != null && z.Monitor != d.Id && !z.DefaultSlot)
            {
                int offset = ++lost * (int)(28 * d.Scale);
                b = b with
                {
                    X = offset % Math.Max(1, w - b.W),
                    Y = offset % Math.Max(1, h - b.H)
                };
            }
            if (z.Kind == Kind.Calendar && z.DefaultSlot && zones.Any(t => t.Kind == Kind.Todo && t.DefaultSlot && t.Bounds == null && For(t, displays) == d))
            {
                int max = h - gap - (int)(108 * d.Scale);
                b = b with
                {
                    H = Math.Min(b.H, max),
                    Y = Math.Min(b.Y, max - Math.Min(b.H, max))
                };
            }
            map[z.Id] = Fit(b with
            {
                X = b.X + a.X,
                Y = b.Y + a.Y
            }, d);
        }
        return map;
    }
}
static class Screens
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string name, uint index, ref Device device, uint flags);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(System.Drawing.Point point, uint flag);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint handle, int type, out uint x, out uint y);
    public static Display[] All() => Forms.Screen.AllScreens.Select(s =>
    {
        var r = s.WorkingArea;
        var dev = new Device { Size = Marshal.SizeOf<Device>() };
        string id = EnumDisplayDevices(s.DeviceName, 0, ref dev, 1) && !string.IsNullOrEmpty(dev.Id) ? dev.Id : s.DeviceName;
        var m = MonitorFromPoint(new(r.X + r.Width / 2, r.Y + r.Height / 2), 2);
        double scale = GetDpiForMonitor(m, 0, out var x, out _) == 0 ? x / 96.0 : 1;
        return new Display(id, new(r.Left, r.Top, r.Width, r.Height), scale, s.Primary);
    }).ToArray();
}
