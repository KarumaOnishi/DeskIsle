using System.ComponentModel;
using System.Windows.Interop;

namespace DeskIsle;

static class WorkFiles
{
    public static IEnumerable<Link> ByType(IEnumerable<Link> links) => links
        .OrderByDescending(l => l.File.Directory)
        .ThenBy(l => l.File.Directory ? "" : Path.GetExtension(l.File.Name), StringComparer.OrdinalIgnoreCase)
        .ThenBy(l => l.File.Name, StringComparer.CurrentCultureIgnoreCase);

    public static DataObject Transfer(IEnumerable<Target> files, bool cut)
    {
        var data = new DataObject(DataFormats.FileDrop, files.Select(t => t.Path).ToArray());
        // CFSTR_PREFERREDDROPEFFECT is a DWORD. Explorer carries out the operation on paste.
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 1)), false);
        return data;
    }

    public static bool ValidName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.EndsWith('.') ||
            name.EndsWith(' ') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") return false;
        return !(stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
                 "0123456789¹²³".Contains(stem[3]));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileEx(string oldPath, string newPath, uint flags);

    public static Target Rename(Target original, string name)
    {
        if (!ValidName(name) || Path.GetDirectoryName(original.Path) is not { } parent)
            throw new IOException("请输入有效的文件名，不能使用路径或系统保留名称。");
        string path = Path.Combine(parent, name);
        if (!original.Live) throw new IOException("原项目已被移动或替换，已取消重命名。");
        if (original.Path == path) return original;
        // Zero flags disallow replacing an existing item or copying across volumes.
        if (!MoveFileEx(original.Path, path, 0)) throw new Win32Exception();
        return Target.Read(path) ?? throw new IOException("已改名，但暂时无法读取新名称。请刷新区域。");
    }

    public static void Relink(State state, Target old, Target current)
    {
        foreach (var l in state.Links.Where(l => l.File.Key == old.Key)) l.File = current;
        foreach (var j in state.Jobs.Where(j => j.Attachment?.Key == old.Key)) j.Attachment = current;
        if (state.Known?.Remove(old.Key) == true) state.Known.Add(current.Key);
    }
}

partial class Isle
{
    bool fileCommandBusy;
    async void RunWorkCommand(Frame f, Key key, IReadOnlyList<Link> links)
    {
        if (fileCommandBusy || f.Zone.Kind != Kind.Work || links.Count == 0) return;
        var targets = links.Select(l => l.File).DistinctBy(t => t.Key).ToArray();
        fileCommandBusy = true;
        f.Hold();
        try
        {
            if (!await Task.Run(() => targets.All(t => t.Live)))
            {
                UI.Warn("选中项目中有失效或已被替换的文件，操作已取消。");
                return;
            }
            if (stopping || !state.Zones.Contains(f.Zone)) return;
            switch (key)
            {
                case Key.X:
                case Key.C:
                    Clipboard.SetDataObject(WorkFiles.Transfer(targets, key == Key.X), true);
                    break;
                case Key.F2 when targets.Length == 1:
                    var old = targets[0];
                    var edit = new TextBox { Text = old.Name, MaxLength = 255 };
                    var dialog = new Dialog("重命名");
                    dialog.Field("新名称（含扩展名）", edit);
                    dialog.Loaded += (_, _) => edit.Select(0, old.Directory ? old.Name.Length : Math.Max(1, Path.GetFileNameWithoutExtension(old.Name).Length));
                    if (!dialog.Accept(() => WorkFiles.ValidName(edit.Text)) || old.Name == edit.Text) return;
                    var name = edit.Text;
                    if (!old.Directory && !Path.GetExtension(name).Equals(Path.GetExtension(old.Name), StringComparison.OrdinalIgnoreCase)
                        && !UI.Confirm("更改扩展名可能影响打开方式。继续重命名？")) return;
                    var current = await Task.Run(() => WorkFiles.Rename(old, name));
                    WorkFiles.Relink(state, old, current);
                    Save();
                    await RefreshFiles();
                    break;
                case Key.Delete:
                    string paths = string.Join("\n", targets.Take(5).Select(t => t.Path));
                    if (targets.Length > 5) paths += $"\n…另有 {targets.Length - 5} 项";
                    if (!UI.Confirm($"将以下 {targets.Length} 个原项目移到回收站？\n\n{paths}\n\n若只想取消分组，请选右键菜单的“移出区域”。")) return;
                    var recycled = new HashSet<string>();
                    try
                    {
                        foreach (var t in targets)
                        {
                            if (stopping) break;
                            if (!RecycleBin.Send(t, new WindowInteropHelper(f).Handle))
                                throw new IOException("回收操作取消或该位置不支持回收。未处理的项目已保留。");
                            recycled.Add(t.Key);
                        }
                    }
                    finally
                    {
                        state.Links.RemoveAll(l => recycled.Contains(l.File.Key));
                        Save();
                        await RefreshFiles();
                    }
                    break;
            }
        }
        catch (Exception e)
        {
            UI.Warn("文件操作未完成。" + e.Message);
        }
        finally
        {
            fileCommandBusy = false;
            f.Release();
        }
    }

    UIElement WithActions(ListBoxItem item, Link link, Frame f, UIElement contents)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        };
        void AddAction(string glyph, string hint, Key key)
        {
            var button = UI.Button(glyph, () => RunWorkCommand(f, key, [link]), hint);
            button.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            button.Width = 25;
            button.Height = 23;
            button.FontSize = 13;
            button.Padding = new Thickness(0);
            System.Windows.Automation.AutomationProperties.SetName(button, hint);
            actions.Children.Add(button);
        }
        AddAction("\uE8AC", "重命名", Key.F2);
        AddAction("\uE74D", "移到回收站", Key.Delete);
        item.MouseEnter += (_, _) => actions.Visibility = Visibility.Visible;
        item.MouseLeave += (_, _) => actions.Visibility = Visibility.Collapsed;
        if (f.Zone.Grid)
        {
            var grid = new Grid();
            grid.Children.Add(contents);
            actions.VerticalAlignment = VerticalAlignment.Top;
            actions.Background = UI.Black(.8);
            grid.Children.Add(actions);
            return grid;
        }
        var row = new DockPanel();
        row.Add(actions, Dock.Right);
        row.Children.Add(contents);
        return row;
    }
}
