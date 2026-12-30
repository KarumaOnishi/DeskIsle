using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using DeskIsle;

class MemoryIcons : IIcons
{
    public bool Hidden
    {
        get; set;
    }
}
partial class Tests
{
    static int count;
    static void Check(bool ok, string message)
    {
        if (!ok)
            throw new Exception(message);
        Console.WriteLine($"OK {++count} {message}");
    }
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--probe"])
        {
            Console.WriteLine($"Shell hidden={new ShellIcons().Hidden}, view visible={Native.ListVisible()}");
            DesktopMap.Probe();
            return;
        }
        if (args is ["--lifetime", var name])
        {
            using var signal = System.Threading.EventWaitHandle.OpenExisting(name);
            if (!signal.WaitOne(10000))
                Environment.Exit(1);
            return;
        }
        string root = Path.Combine(Path.GetTempPath(), "DeskIsleTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Core(root);
            More(root, args);
            Console.WriteLine($"PASS {count}");
        }
        finally { Directory.Delete(root, true); }
    }
    static partial void More(string root, string[] args);
    static void Core(string root)
    {
        string user = Directory.CreateDirectory(Path.Combine(root, "user")).FullName;
        string shared = Directory.CreateDirectory(Path.Combine(root, "shared")).FullName;
        string[] dirs = [user, shared];
        var p = Path.Combine(user, "test.txt");
        File.WriteAllText(Path.Combine(shared, "test.txt"), "history");
        var s = new State();
        var control = s.Zones[0];
        var work = s.Zones[2];
        void Scan()
        {
            var r = DesktopFiles.Read(dirs);
            s.Scan(r.Files, r.Complete);
        }
        Scan();
        Check(s.Links.Count == 0, "preserve existing desktop");
        File.WriteAllText(p, "content");
        var attributes = File.GetAttributes(p);
        Scan();
        Check(s.Links.Single().Zone == work.Id, "auto capture new file");
        var orig = s.Links.Single().File;
        s.Assign(control, [orig, orig]);
        Check(s.Links.Single().Zone == control.Id && s.Loose(DesktopFiles.Read(dirs).Files).Single().Path.StartsWith(shared), "move, deduplicate and distinguish public names");
        s.Jobs.Add(new()
        {
            Attachment = orig,
            Zone = s.Zones[4].Id
        });
        var renamed = Path.Combine(user, "renamed.txt");
        File.Move(p, renamed);
        Scan();
        Check(s.Links.Single().File.Path == renamed && s.Jobs[0].Attachment?.Path == renamed, "rename tracked by ID");
        s.Remove(control);
        Scan();
        Check(s.Links.Count == 0 && File.ReadAllText(renamed) == "content" && File.GetAttributes(renamed) == attributes, "removing zone preserves file and attributes");
        File.Move(renamed, Path.Combine(root, "archive.txt"));
        File.WriteAllText(renamed, "different");
        Scan();
        Check(!s.Jobs[0].Attachment!.Live && s.Links.Single().File.Key != orig.Key, "same name replacement never inherits attachment");
        var store = new Store(root);
        store.Save(s);
        store.Save(s);
        File.WriteAllText(store.FileName, "{");
        var saved = store.Load();
        Check(store.Recovered && saved.Links.Count == 1 && Directory.GetFiles(root, "*.bad-*").Length == 1, "config backup and recovery");
        foreach (bool initial in new[] { true, false })
        {
            var icons = new MemoryIcons { Hidden = initial };
            var lease = new DesktopLease(root, icons);
            lease.Begin(l => Check(lease.Pending && icons.Hidden == initial, "journal before toggle"));
            Check(icons.Hidden, "takeover");
            new DesktopLease(root, icons).Restore();
            Check(!lease.Pending && icons.Hidden == initial, "restore original after simulated crash");
            try
            {
                lease.Begin(l => throw new IOException());
            }
            catch (IOException) { }
            Check(!lease.Pending && icons.Hidden == initial, "guard startup failure");
        }
        var primary = new Display("A", new(0, 0, 1920, 1030), 1, true);
        var secondary = new Display("B", new(-2560, -350, 2560, 1400), 1.5, false);
        var zones = new State().Zones;
        var b = Layout.Resolve(zones, [primary, secondary]);
        Check(b[zones[1].Id].X + b[zones[1].Id].W == b[zones[2].Id].X && b[zones[2].Id].X + b[zones[2].Id].W == 1920, "folders flush left of work");
        Check(b[zones[3].Id].X == -2560 && b[zones[5].Id].X + b[zones[5].Id].W == 0, "negative coordinates");
        var cal = new Box(-2480, -300, 570, 700);
        Layout.Remember(zones[3], cal, secondary);
        Check(Layout.Resolve(zones, [primary, secondary])[zones[4].Id] == new Box(-2480, 412, 570, 496), "calendar follows resize");
        Check(b[zones[0].Id].W == b[zones[2].Id].W && b[zones[0].Id].H == b[zones[1].Id].H, "balanced primary");
        Check(b[zones[4].Id].Y + b[zones[4].Id].H == b[zones[5].Id].Y + b[zones[5].Id].H, "aligned secondary");
        Check(Layout.Resize(cal, secondary, Edge.Left, 35, 13) == new Box(-2445,-300,535,700), "left fixes right");
        Check(Layout.Resize(cal, secondary, Edge.Right, 35, 13) == new Box(-2480,-300,605,700), "right fixes left");
        Check(Layout.Resize(cal, secondary, Edge.Top, 35, 13) == new Box(-2480,-287,570,687), "top fixes bottom");
        Check(Layout.Resize(cal, secondary, Edge.Bottom, 35, 13) == new Box(-2480,-300,570,713), "bottom fixes top");
        Check(Layout.Resize(cal, secondary, Edge.Left|Edge.Top, -500, -500) == new Box(-2560,-350,650,750), "corner clamps to work area");
        Check(Layout.Resize(cal, secondary, Edge.Left, 5000, 0).W == 264, "DPI minimum width");
        Check(Layout.Resolve(zones, [primary]).Values.All(r => r.X >= 0 && r.Y >= 0) && Layout.Resolve(zones, [secondary, primary])[zones[3].Id] == cal, "reconnect after fallback");
        Check(Layout.Resolve(new State().Zones, [secondary with { Primary = true }, primary with { Primary = false }]).First().Value.X < 0, "switch primary");
        var setup = new State();
        var right = new Display("right",new(2560,0,1920,1032),1,false);
        Layout.Remember(setup.Zones[3],new(2560,0,233,352),right);
        Layout.Remember(setup.Zones[5],new(4218,0,262,764),right);
        Layout.SquareColumns(setup,[primary,right]);
        var fitted = Layout.Resolve(setup.Zones,[primary,right]);
        Check(fitted[setup.Zones[3].Id] == new Box(2560,0,215,352) &&
              fitted[setup.Zones[4].Id] == new Box(2560,360,215,404) &&
              fitted[setup.Zones[5].Id] == new Box(4265,0,215,764),"manual heights retained and sides equal");
        try
        {
            Console.WriteLine("Observed displays: " + string.Join("; ", Screens.All().Select(d => $"{d.Area} @{d.Scale} primary={d.Primary}")));
        }
        catch (Exception e) { Console.WriteLine(e.Message); }
        try
        {
            Console.WriteLine("Read-only Shell probe, hidden=" + new ShellIcons().Hidden + ", view visible=" + Native.ListVisible());
        }
        catch (Exception e) { Console.WriteLine($"Shell unavailable {e.Message} {e.HResult:X}"); }
        var testIcons = new MemoryIcons();
        var guard = new DesktopLease(root, testIcons);
        guard.Begin(_ => { });
        var token = guard.Active!.Token;
        guard.Restore(Guid.NewGuid());
        Check(guard.Pending && testIcons.Hidden, "stale watcher cannot undo a new lease");
        var eventName = @"Local\DeskIsle-" + token;
        using var ready = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.ManualReset, eventName);
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Tests).Assembly.Location);
        start.ArgumentList.Add("--lifetime");
        start.ArgumentList.Add(eventName);
        using var child = System.Diagnostics.Process.Start(start)!;
        Check(guard.Watch(child.Id, token) == 0 && child.ExitCode == 0 && !guard.Pending && !testIcons.Hidden, "guard detects owner exit and restores isolated state");
    }
}
