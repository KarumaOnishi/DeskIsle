using System;
using System.IO;
using System.Linq;
using DeskIsle;

partial class Tests
{
    static partial void Modules(string root, string[] args)
    {
        var state = new State();
        var file = Path.Combine(root, "do-not-run.bat");
        File.WriteAllText(file, "@echo off\r\necho Executed>\"" + Path.Combine(root, "executed") + "\"");
        var target = Target.Read(file)!;
        var folder = Target.Read(root)!;
        state.Assign(state.Zones[1], [folder, target]);
        Check(state.Links.Single().File.Directory, "folders reject non-directory");
        state.Assign(state.Zones[0], [target]);
        state.Assign(state.Zones[2], [folder, target]);
        Check(state.Links.Count == 2 && state.Links.All(l => l.Zone == state.Zones[2].Id), "cross zone batch references");
        Check(state.Loose([target, folder]).Count() == 0 && Directory.Exists(root) && File.Exists(file), "single membership");
        Check(Names.Shorten("2026-12-31-用户的测试计划书.pdf", 12).EndsWith(".pdf"), "middle truncation keeps extension");
        var image = ShellFiles.ImageFor(target, 32, null).GetAwaiter().GetResult();
        Console.WriteLine(image != null ? "Icon extracted" : "Shell image unavailable");
        Check(!File.Exists(Path.Combine(root, "executed")), "script remains inert");
        var store = new Store(Path.Combine(root, "layout"));
        state.Zones[0].Fixed = true;
        Check(!state.Deduplicate, "default requires opt-in");
        state.Deduplicate = true;
        state.Zones[2].ShowDate = true;
        store.Save(state);
        var saved = store.Load();
        Check(saved.Deduplicate, "remember desktop deduplication");
        Check(LoginStart.Command(@"C:\Desk Isle\a.exe") == "\"C:\\Desk Isle\\a.exe\" --startup", "quoted startup path");
        Check(saved.Zones[0].Fixed && saved.Zones[2].ShowDate && !saved.Zones[1].Fixed, "independent state persistence");
        var sortDir = Directory.CreateDirectory(Path.Combine(root, "work-files")).FullName;
        Target Create(string name)
        {
            var p = Path.Combine(sortDir, name);
            File.WriteAllText(p, "isolated");
            return Target.Read(p)!;
        }
        var originals = new[] { Create("b.TxT"), Create("z.csv"), Create("a.txt"), Create("README") };
        var work = new State();
        work.Assign(work.Zones[2], originals);
        work.Zones[2].Sort = Order.FileType;
        store.Save(work);
        Check(store.Load().Zones[2].Sort == Order.FileType, "type sort survives a restart");
        var zone = work.Zones[2];
        work.Links[0].Pinned = true;
        foreach(var order in new[]{Order.Latest,Order.Name,Order.Modified,Order.FileType})
        {
            zone.Sort=order;
            var stamps=work.Links.Select((l,i)=>(l,i)).ToDictionary(x=>x.l.File.Key,x=>(DateTime?)DateTime.Today.AddMinutes(x.i));
            zone.Descending=false;
            var asc=Isle.Sorted(work.Links,zone,stamps).ToList();
            zone.Descending=true;
            var desc=Isle.Sorted(work.Links,zone,stamps).ToList();
            Check(asc.First().Pinned && desc.First().Pinned && desc.Skip(1).SequenceEqual(asc.Skip(1).Reverse()),order+" direction keeps pins");
        }
        work.Links[0].Pinned=false;
        Check(WorkFiles.ByType(work.Links).Select(x => x.File.Name).SequenceEqual(new[] { "README", "z.csv", "a.txt", "b.TxT" }), "extension grouping is case insensitive");
        foreach (bool cut in new[] { false, true })
        {
            var data = WorkFiles.Transfer(originals, cut);
            var effect = (MemoryStream)data.GetData("Preferred DropEffect")!;
            var paths = (string[])data.GetData(System.Windows.DataFormats.FileDrop)!;
            Check(BitConverter.ToInt32(effect.ToArray()) == (cut ? 2 : 1) &&
                paths.SequenceEqual(originals.Select(x => x.Path)) && originals.All(t => t.Live), cut ? "cut metadata, no move" : "copy files, not paths");
        }
        Check(new[] { "test.txt", "工作文档 1.md", ".env" }.All(WorkFiles.ValidName) &&
            new[] { "", "..", "NUL.txt", @"..\bad.txt", "C:bad", "a/b", "bad.", "a?" }.All(n => !WorkFiles.ValidName(n)), "safe file names");
        var first = originals[0];
        work.Jobs.Add(new() { Title = "linked", Attachment = first, Zone = work.Zones[4].Id });
        var current = WorkFiles.Rename(first, "after.txt");
        WorkFiles.Relink(work, first, current);
        Check(!first.Live && current.Live && work.Jobs[0].Attachment == current && work.Links.Any(l => l.File == current), "actual rename follows task and group");
        bool refused = false;
        try { WorkFiles.Rename(current, "a.txt"); } catch (System.ComponentModel.Win32Exception) { refused = true; }
        Check(refused && current.Live && originals[2].Live, "rename cannot overwrite another file");
        Create(first.Name);
        refused = false;
        try { WorkFiles.Rename(first, "wrong.txt"); } catch (IOException) { refused = true; }
        Check(refused, "refuse same-name replacement");
        Check(new RecycleCheck(first).PreDeleteItem(0x80, 0) < 0 && new RecycleCheck(current).PreDeleteItem(0, 0) < 0 &&
              new RecycleCheck(current).PreDeleteItem(0x80, 0) == 0, "refuse permanent delete and stale targets");
        if (args.Contains("--recycle"))
        {
            var disposable = Create("DeskIsle-recycle-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            Check(RecycleBin.Send(disposable, 0) && !disposable.Live, "Windows Shell recycled the isolated test file");
        }
        Widgets(root, args);
    }
    static partial void Widgets(string root, string[] args);
}
