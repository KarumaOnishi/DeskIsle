using System.Text;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DeskIsle;

class Clip
{
    public string? Text;
    public BitmapSource? Image;
    public Target[]? Files;
    public bool Pin;
    public long Bytes => Image != null ? (long)Image.PixelWidth * Image.PixelHeight * 4 :
        Text?.Length * 2L ?? Files?.Sum(f => 2L * (f.Path.Length + f.Key.Length)) ?? 0;
    public bool Same(Clip other)
    {
        if (Text != null)
            return Text == other.Text;
        if (Files != null)
            return other.Files != null && Files.SequenceEqual(other.Files);
        if (Image is not { } a || other.Image is not { } b || a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight)
            return false;
        var row = new byte[a.PixelWidth * 4];
        var second = new byte[row.Length];
        for (int y = 0; y < a.PixelHeight; y++)
        {
            var rect = new Int32Rect(0, y, a.PixelWidth, 1);
            a.CopyPixels(rect, row, row.Length, 0);
            b.CopyPixels(rect, second, row.Length, 0);
            if (!row.AsSpan().SequenceEqual(second))
                return false;
        }
        return true;
    }
    public string Preview => Text?.ReplaceLineEndings(" ").Trim() ??
        (Files != null ? string.Join("、", Files.Select(f => f.Name)) : $"图片  {Image!.PixelWidth} × {Image.PixelHeight}");
}
class History
{
    public const int Limit = 60;
    public const int MaxImage = 16 * 1024 * 1024;
    public const int MaxBytes = 48 * 1024 * 1024;
    public List<Clip> Items { get; } = [];
    public void Push(Clip clip)
    {
        if (clip.Bytes is 0 or > MaxImage)
            return;
        var old = Items.Find(clip.Same);
        if (old != null)
        {
            clip.Pin = old.Pin;
            Items.Remove(old);
        }
        Items.Insert(0, clip);
        while (Items.Count > Limit || Items.Sum(c => c.Bytes) > MaxBytes)
        {
            var remove = Items.FindLastIndex(c => !c.Pin);
            Items.RemoveAt(remove < 0 ? Items.Count - 1 : remove);
        }
    }
}

class ClipboardListener(Action<Clip> receive) : IDisposable
{
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(nint h);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(nint h);
    [DllImport("user32.dll")] static extern bool OpenClipboard(nint h);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(nint handle);
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint handle);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(nint h, uint index, StringBuilder? text, uint capacity);
    readonly uint exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    readonly uint include = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    readonly uint ignore = RegisterClipboardFormat("Clipboard Viewer Ignore");
    HwndSource? source;
    uint last;
    int generation;
    public bool Enabled => source != null;
    public void Start()
    {
        if (Enabled)
            return;
        var options = new HwndSourceParameters("DeskIsle.Clipboard") { ParentWindow = -3, WindowStyle = 0, Width = 0, Height = 0 };
        var target = new HwndSource(options);
        last = GetClipboardSequenceNumber();
        target.AddHook(Hook);
        if (!AddClipboardFormatListener(target.Handle))
        {
            target.Dispose();
            throw new InvalidOperationException("无法注册剪贴板通知。");
        }
        source = target;
    }
    public void Dispose()
    {
        generation++;
        if (source == null)
            return;
        RemoveClipboardFormatListener(source.Handle);
        source.RemoveHook(Hook);
        source.Dispose();
        source = null;
    }
    public void Invalidate()
    {
        generation++;
    }
    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x31D && Enabled)
            ReadAsync(++generation);
        return 0;
    }
    public static bool Allowed(bool excluded, bool ignored, bool hasFlag, int? flag) => !excluded && !ignored && (!hasFlag || flag == 1);
    static byte[]? Data(uint format, int limit)
    {
        var handle = GetClipboardData(format);
        if (handle == 0)
            return null;
        long size = (long)GlobalSize(handle);
        if (size < 1 || size > limit)
            return null;
        var p = GlobalLock(handle);
        if (p == 0)
            return null;
        try
        {
            var bytes = new byte[(int)size];
            Marshal.Copy(p, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { GlobalUnlock(handle); }
    }
    static string[]? FileList()
    {
        var h = GetClipboardData(15);
        if (h == 0)
            return null;
        uint count = DragQueryFile(h, uint.MaxValue, null, 0);
        if (count is < 1 or > 128)
            return null;
        var files = new List<string>();
        var buffer = new StringBuilder(32768);
        for (uint i = 0; i < count; i++)
        {
            buffer.Clear();
            if (DragQueryFile(h, i, buffer, 32768) == 0)
                return null;
            files.Add(buffer.ToString());
        }
        return files.ToArray();
    }
    public static BitmapSource? Decode(byte[] dib)
    {
        if (dib.Length < 40)
            return null;
        int header = BitConverter.ToInt32(dib, 0), width = BitConverter.ToInt32(dib, 4), height = BitConverter.ToInt32(dib, 8);
        int bits = BitConverter.ToUInt16(dib, 14), compression = BitConverter.ToInt32(dib, 16);
        if (header is not (40 or 108 or 124) || bits is not (24 or 32) || compression is not (0 or 3) ||
            width is < 1 or > 16384 || height is 0 or < -16384 or > 16384 || (long)width * Math.Abs(height) * 4 > History.MaxImage)
            return null;
        int stride = ((bits * width + 31) / 32) * 4;
        int offset = header + (compression == 3 && header == 40 ? 12 : 0);
        if (dib.Length < offset + stride * Math.Abs(height))
            return null;
        var pixels = new byte[stride * Math.Abs(height)];
        for (int y = 0; y < Math.Abs(height); y++)
        {
            int line = height < 0 ? y : height - y - 1;
            Buffer.BlockCopy(dib, offset + line * stride, pixels, y * stride, stride);
        }
        var image = BitmapSource.Create(width, Math.Abs(height), 96, 96, bits == 32 ? PixelFormats.Bgr32 : PixelFormats.Bgr24, null, pixels, stride);
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        converted.Freeze();
        return converted;
    }
    async void ReadAsync(int ticket)
    {
        try
        {
            for (int retry = 0; retry < 5; retry++)
            {
                await Task.Delay(35 + retry * 30);
                if (source == null || ticket != generation)
                    return;
                uint seq = GetClipboardSequenceNumber();
                if (seq == last)
                    return;
                if (!OpenClipboard(source.Handle))
                    continue;
                string[]? paths = null;
                byte[]? image = null;
                string? text = null;
                try
                {
                    last = GetClipboardSequenceNumber();
                    bool has = IsClipboardFormatAvailable(include);
                    int? value = has && Data(include, 64) is { Length: >= 4 } b ? BitConverter.ToInt32(b) : null;
                    if (!Allowed(IsClipboardFormatAvailable(exclude), IsClipboardFormatAvailable(ignore), has, value))
                        return;
                    if (IsClipboardFormatAvailable(15))
                        paths = FileList();
                    else if (IsClipboardFormatAvailable(8))
                        image = Data(8, History.MaxImage + 256);
                    else if (IsClipboardFormatAvailable(13) && Data(13, 2 * 1024 * 1024) is { } data)
                    {
                        text = Encoding.Unicode.GetString(data);
                        int end = text.IndexOf('\0');
                        if (end >= 0)
                            text = text[..end];
                    }
                }
                finally { CloseClipboard(); }
                var clip = await Task.Run(() =>
                {
                    if (paths != null)
                    {
                        var files = paths.Select(Target.Read).OfType<Target>().ToArray();
                        return files.Length == paths.Length ? new Clip { Files = files } : null;
                    }
                    if (image != null && Decode(image) is { } picture)
                        return new Clip { Image = picture };
                    return string.IsNullOrEmpty(text) ? null : new Clip { Text = text };
                });
                if (ticket == generation && Enabled && clip != null)
                    receive(clip);
                return;
            }
        }
        catch (Exception) { /* Skip inaccessible formats. Never log clipboard content. */ }
    }
    public async Task<bool> Copy(Clip clip)
    {
        if (clip.Files is { } files)
        {
            if (!await Task.Run(() => files.All(t => t.Live)))
                return false;
            var paths = new System.Collections.Specialized.StringCollection();
            paths.AddRange(files.Select(t => t.Path).ToArray());
            Clipboard.SetFileDropList(paths);
        }
        else if (clip.Image != null)
            Clipboard.SetImage(clip.Image);
        else
            Clipboard.SetText(clip.Text!);
        last = GetClipboardSequenceNumber();
        generation++;
        return true;
    }
}
