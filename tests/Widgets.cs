using System;
using System.Linq;
using System.IO;
using DeskIsle;
partial class Tests
{
    static partial void Widgets(string root, string[] args)
    {
        var s = new State();
        var id = s.Zones[3].Id;
        var tz = Dates.Zone(false);
        var local = new LocalCalendar(s);
        var start = Dates.Parse("2026-12-31 23:30", tz)!.Value;
        var end = Dates.Parse("2027-01-01 00:15", tz)!.Value;
        s.Events.Add(new(id, "cross", start, end));
        Check(start.Offset.TotalHours == 9 && Dates.Parse("2026-02-29 12:00", tz) == null, "Japan time and invalid date");
        Check(Dates.Parse("2028-02-29 12:00", tz) != null, "leap day");
        var jan = Dates.Start(new DateOnly(2027, 1, 1), tz);
        Check(local.Between(id, jan.AddDays(-1), jan).Any() && local.Between(id, jan, jan.AddDays(1)).Any(), "cross midnight and year");
        Check(!local.Between(id, end, end.AddDays(1)).Any() && !local.Between(Guid.NewGuid(), jan, jan.AddDays(1)).Any(), "end exclusive and zone scope");
        var attachment = Target.Read(Path.Combine(root, "do-not-run.bat"))!;
        var job = new Job { Title = "file", Attachment = attachment, Zone = s.Zones[4].Id, Priority = 2, Due = new DateOnly(2027, 1, 1) };
        s.Jobs.Add(job);
        var store = new Store(Path.Combine(root, "tasks"));
        store.Save(s);
        var saved = store.Load();
        Check(saved.Jobs.Single().Attachment == attachment && saved.Jobs.Single().Due == job.Due && saved.Events.Single() == s.Events.Single(), "persist tasks and events");
        job.Done = true;
        s.Jobs.Remove(job);
        Check(attachment.Live, "complete and remove leaves attachment intact");
        var h = new History();
        h.Push(new()
        {
            Text = "synthetic",
            Pin = true
        });
        h.Push(new()
        {
            Text = "again"
        });
        h.Push(new()
        {
            Text = "synthetic"
        });
        Check(h.Items.Count == 2 && h.Items[0].Pin, "pinned duplicate");
        for (int i = 0; i < 100; i++)
            h.Push(new()
            {
                Text = i.ToString()
            });
        Check(h.Items.Count == History.Limit && h.Items[0].Text == "99" && h.Items.Any(x => x.Pin), "limit with pin");
        Check(!ClipboardListener.Allowed(true, false, false, null) && !ClipboardListener.Allowed(false, false, true, 0) &&
            !ClipboardListener.Allowed(false, true, false, null) && !ClipboardListener.Allowed(false, false, true, null) &&
            ClipboardListener.Allowed(false, false, false, null), "respect exclusion markers");
        var dib = new byte[44];
        dib[0] = 40;
        dib[4] = 1;
        dib[8] = 1;
        dib[12] = 1;
        dib[14] = 32;
        dib[40] = 240;
        var image = ClipboardListener.Decode(dib);
        Check(image is { PixelWidth: 1, PixelHeight: 1 } && image.IsFrozen, "synthetic bitmap");
        h.Push(new()
        {
            Image = image
        });
        h.Push(new()
        {
            Image = ClipboardListener.Decode(dib)
        });
        Check(h.Items.Count(c => c.Image != null) == 1, "bitmap deduplication");
        dib[6] = 1;
        Check(ClipboardListener.Decode(dib) == null, "oversized image rejected");
        h.Push(new()
        {
            Files = [attachment]
        });
        h.Push(new()
        {
            Files = [attachment]
        });
        Check(h.Items.Count(c => c.Files != null) == 1, "file references deduplicated");
        h.Items.Clear();
        Check(h.Items.Count == 0, "clear history");
        if (args.Contains("--ui"))
            UiTests(root);
    }
    static partial void UiTests(string root);
}
