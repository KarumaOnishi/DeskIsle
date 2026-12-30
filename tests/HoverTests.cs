using System;
using DeskIsle;
partial class Tests
{
    static partial void More(string root, string[] args)
    {
        foreach (var name in Zone.Names)
        {
            var h = new Hover(false);
            h.Update(0, true, false);
            h.Update(75, false, false);
            Check(!h.Open && h.Due == null && !h.Toggle(), name + " skim and collapsed double-click");
            h.Update(100, true, false);
            h.Update(180, true, false);
            Check(h.Open, name + " 80ms");
            h.Update(181, false, false);
            h.Update(360, true, false);
            Check(h.Open && h.Due == null, name + " return cancels");
            h.Update(400, false, true);
            h.Update(800, false, true);
            Check(h.Open && h.Due == null, name + " menu/drag/editor");
            h.Update(850, false, false);
            h.Toggle();
            h.Update(1100, false, false);
            Check(h.Fixed && h.Open, name + " pin cancels timer");
            h.Toggle();
            h.Update(1250, true, false);
            h.Update(1520, true, false);
            Check(h.Open && !h.Fixed, name + " unpin while inside");
            h.Update(1600, false, false);
            h.Update(1780, false, false);
            Check(!h.Open, name + " 180ms");
            h.Expand();
            h.Toggle();
            h.Close();
            h.Update(2000, true, false);
            h.Update(2400, true, false);
            Check(!h.Open && h.Fixed, name + " manual close preserves pin");
        }
        Modules(root, args);
    }
    static partial void Modules(string root, string[] args);
}
