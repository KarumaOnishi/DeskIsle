using Microsoft.Win32.SafeHandles;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskIsle;

enum Kind
{
    Control, Folders, Work, Calendar, Todo, Clipboard
}
enum Order
{
    Manual, Latest, Name, Modified, FileType
}
record Box(int X, int Y, int W, int H);
record Display(string Id, Box Area, double Scale, bool Primary);
class Zone
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Kind Kind
    {
        get; set;
    }
    public string Title { get; set; } = "";
    public bool Fixed
    {
        get; set;
    }
    public bool Grid
    {
        get; set;
    }
    public bool ShowDate
    {
        get; set;
    }
    public bool? Descending { get; set; }
    [JsonIgnore] public bool IsDescending => Descending ?? Sort is Order.Latest or Order.Modified;
    public Order Sort
    {
        get; set;
    }
    public double Opacity { get; set; } = .41;
    public int Icon { get; set; } = 48;
    public string? Monitor
    {
        get; set;
    }
    public Box? Bounds
    {
        get; set;
    } // Relative to saved work area, in physical pixels.
    public Box? OriginalArea
    {
        get; set;
    }
    public bool DefaultSlot { get; set; } = true;
    public static Zone Create(Kind k) => new()
    {
        Kind = k,
        Title = Names[(int)k],
        Fixed = k >= Kind.Calendar,
        Grid = k == Kind.Control,
        Sort = k == Kind.Work ? Order.Latest : Order.Manual
    };
    public static readonly string[] Names = ["central-area", "Folders", "WORK-AREA", "Calendar", "To-Do", "Clipboard"];
}

record Target(string Path, string Key, bool Directory)
{
    [JsonIgnore] public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\')) is { Length: > 0 } n ? n : Path;
    [JsonIgnore] public bool Live => Read(Path)?.Key == Key;

    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, High, Low, Links, IdHigh, IdLow;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out Info info);

    // No data access. Open the link itself, including directories, with delete sharing.
    public static Target? Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path))
            return null;
        try
        {
            path = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
            using var h = CreateFile(path, 0, 7, 0, 3, 0x02200000, 0);
            if (h.IsInvalid || !GetFileInformationByHandle(h, out var s) || (s.IdHigh | s.IdLow) == 0)
                return null;
            var key = $"{s.Volume:X8}.{s.IdHigh:X8}{s.IdLow:X8}.{s.Creation.dwHighDateTime:X8}{s.Creation.dwLowDateTime:X8}";
            // Multiple hard links require the exact path to disambiguate the directory entries.
            if (s.Links > 1 && (s.Attributes & 16) == 0)
                key += "|" + path;
            return new(path, key, (s.Attributes & 16) != 0);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }
}
class Link
{
    public required Target File
    {
        get; set;
    }
    public Guid Zone
    {
        get; set;
    }
    public string? Alias
    {
        get; set;
    }
    public bool Pinned
    {
        get; set;
    }
    public long Added { get; set; } = DateTime.UtcNow.Ticks;
    [JsonIgnore] public string Name => string.IsNullOrWhiteSpace(Alias) ? File.Name : Alias;
}
class Job
{
    public Guid Zone
    {
        get; set;
    }
    public string Title { get; set; } = "";
    public bool Done
    {
        get; set;
    }
    public DateOnly? Due
    {
        get; set;
    }
    public int Priority
    {
        get; set;
    }
    public Target? Attachment
    {
        get; set;
    }
}
record Appointment(Guid Zone, string Title, DateTimeOffset Start, DateTimeOffset End);

class State
{
    [JsonRequired] public List<Zone> Zones { get; set; } = Enum.GetValues<Kind>().Select(Zone.Create).ToList();
    public List<Link> Links { get; set; } = [];
    public List<Job> Jobs { get; set; } = [];
    public List<Appointment> Events { get; set; } = [];
    public bool Deduplicate { get; set; }
    public Dictionary<string, IconPlace> DesktopPositions { get; set; } = [];
    public HashSet<string>? Known
    {
        get; set;
    }
    public bool SystemTime
    {
        get; set;
    }
    public void Remove(Zone z)
    {
        Links.RemoveAll(x => x.Zone == z.Id);
        Jobs.RemoveAll(x => x.Zone == z.Id);
        Events.RemoveAll(x => x.Zone == z.Id);
        Zones.Remove(z);
    }
    public void Assign(Zone z, IEnumerable<Target> files, Link? before = null)
    {
        var batch = new List<Link>();
        foreach (var f in files.DistinctBy(x => x.Key))
        {
            if (z.Kind > Kind.Work || (z.Kind == Kind.Folders && !f.Directory))
                continue;
            var old = Links.Find(x => x.File.Key == f.Key);
            if (old == before && before != null)
                continue;
            if (old != null)
                Links.Remove(old);
            if (old?.Zone == z.Id)
            {
                old.File = f;
                batch.Add(old);
            }
            else
                batch.Add(new()
                {
                    File = f,
                    Zone = z.Id
                });
        }
        Links.InsertRange(before != null && Links.Contains(before) ? Links.IndexOf(before) : Links.Count, batch);
    }
    public void RefreshTargets(IEnumerable<Target> live)
    {
        var found = live.DistinctBy(x => x.Key).ToDictionary(x => x.Key);
        foreach (var l in Links)
        if (found.TryGetValue(l.File.Key, out var f))
            l.File = f;
        foreach (var j in Jobs)
        if (j.Attachment is { } a && found.TryGetValue(a.Key, out var f))
            j.Attachment = f;
    }
    public void Scan(IReadOnlyList<Target> desktop, bool complete)
    {
        RefreshTargets(desktop);
        var group = Zones.Find(z => z.Kind == Kind.Work);
        if (Known != null && group != null)
        {
            var owned = Links.Select(x => x.File.Key).ToHashSet();
            Assign(group, desktop.Where(x => !x.Directory && !Known.Contains(x.Key) && !owned.Contains(x.Key)));
        }
        if (complete)
            Known = desktop.Select(f => f.Key).ToHashSet();
    }
    public IEnumerable<Target> Loose(IEnumerable<Target> desktop)
        => desktop.ExceptBy(Links.Select(l => l.File.Key), f => f.Key);
}

class Store(string folder)
{
    public string FileName => Path.Combine(folder, "layout.json");
    public bool Recovered
    {
        get; private set;
    }
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public State Load()
    {
        if (!File.Exists(FileName))
            return new();
        try
        {
            return Read(FileName);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or NotSupportedException)
        {
            File.Copy(FileName, FileName + $".bad-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}");
            Recovered = true;
            try
            {
                return Read(FileName + ".bak");
            }
            catch { return new(); }
        }
    }
    static State Read(string path)
    {
        var s = JsonSerializer.Deserialize<State>(File.ReadAllBytes(path), Json);
        if (s?.Zones == null || s.Links == null || s.Jobs == null || s.Events == null ||
           s.Zones.Any(z => z == null || z.Id == Guid.Empty || !Enum.IsDefined(z.Kind) || !Enum.IsDefined(z.Sort) ||
           string.IsNullOrWhiteSpace(z.Title) || z.Icon is < 16 or > 128 || z.Opacity is < .05 or > 1 ||
           z.Bounds is { W: <= 0 } or { H: <= 0 }) ||
           s.Zones.DistinctBy(z => z.Id).Count() != s.Zones.Count ||
           s.Links.Any(l => l?.File == null || !Valid(l.File) || !s.Zones.Any(z => z.Id == l.Zone && z.Kind <= Kind.Work)) ||
           s.Links.DistinctBy(l => l.File.Key).Count() != s.Links.Count ||
           s.Jobs.Any(j => j == null || j.Priority is < 0 or > 2 || j.Title == null || j.Attachment != null && !Valid(j.Attachment)) ||
           s.Events.Any(a => a == null || a.Title == null || a.End <= a.Start))
            throw new InvalidDataException();
        return s;
    }
    static bool Valid(Target t) => !string.IsNullOrWhiteSpace(t.Key) && Path.IsPathFullyQualified(t.Path ?? "");
    public void Save(State s)
    {
        Directory.CreateDirectory(folder);
        var tmp = FileName + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, s, Json);
            stream.Flush(true);
        }
        if (File.Exists(FileName))
            File.Replace(tmp, FileName, Recovered ? null : FileName + ".bak");
        else
            File.Move(tmp, FileName);
        Recovered = false;
    }
}
