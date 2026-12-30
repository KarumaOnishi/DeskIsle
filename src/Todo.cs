using System.Globalization;
namespace DeskIsle;

partial class Isle
{
    readonly Dictionary<Guid, string> drafts = [];
    partial void WidgetView(Frame f)
    {
        switch (f.Zone.Kind)
        {
            case Kind.Calendar:
                CalendarView(f);
                break;
            case Kind.Todo:
                JobsView(f);
                break;
            case Kind.Clipboard:
                ClipboardView(f);
                break;
        }
    }
    partial void WidgetMenu(Frame f, ContextMenu m)
    {
        var z = f.Zone;
        switch (z.Kind)
        {
            case Kind.Calendar:
                m.Add("所有日历跟随系统时区", () => { state.SystemTime = !state.SystemTime; Save(); RefreshCalendars(); }, state.SystemTime);
                m.Add("新增日程…", () => EditAppointment(f, selected.GetValueOrDefault(z.Id, Dates.Today(LocalZone)), null));
                break;
            case Kind.Todo:
                m.Add("新增待办…", () => EditJob(f, null));
                var sort = m.Add("排序");
                foreach (var order in new[] { Order.Manual, Order.Latest, Order.Name, Order.Modified })
                    sort.Add(new[] { "手动", "优先级", "名称", "截止日期" }[(int)order],
                    () => { z.Sort = order; Save(); Render(f); }, z.Sort == order);
                break;
            case Kind.Clipboard:
                ClipMenu(m);
                break;
        }
    }
    partial void UpdateAttachments()
    {
        foreach (var f in frames.Values.Where(f => f.Zone.Kind == Kind.Todo && !f.Busy))
            Render(f);
    }
    partial void AddJobs(Frame f, List<Target> files)
    {
        foreach (var file in files)
            state.Jobs.Add(new()
            {
                Zone = f.Zone.Id,
                Title = file.Name,
                Attachment = file
            });
        Render(f);
    }
    void JobsView(Frame f)
    {
        var z = f.Zone;
        var panel = new DockPanel { Margin = new(6, 5, 6, 4) };
        var create = new DockPanel { Margin = new(0, 0, 0, 3) };
        var quick = new TextBox { Text = drafts.GetValueOrDefault(z.Id, ""), ToolTip = "输入待办并按回车", MaxLength = 240 };
        quick.TextChanged += (_, _) => drafts[z.Id] = quick.Text;
        void Add()
        {
            if (string.IsNullOrWhiteSpace(quick.Text))
            {
                EditJob(f, null);
                return;
            }
            state.Jobs.Add(new()
            {
                Title = quick.Text.Trim(),
                Zone = z.Id
            });
            drafts.Remove(z.Id);
            Save();
            Render(f);
            if (f.View is DockPanel p && p.Children[0] is DockPanel header)
                header.Children[1].Focus();
        }
        quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Add(); } else if (e.Key == Key.Escape) { Keyboard.ClearFocus(); } };
        create.Add(UI.Button("＋ 添加", Add, "添加待办"), Dock.Right);
        create.Children.Add(quick);
        panel.Add(create, Dock.Top);
        IEnumerable<Job> jobs = state.Jobs.Where(j => j.Zone == z.Id);
        f.SetTitle($"{z.Title}  ·  {jobs.Count(j => !j.Done)}");
        jobs = z.Sort switch
        {
            Order.Modified => jobs.OrderBy(x => x.Due ?? DateOnly.MaxValue),
            Order.Latest => jobs.OrderByDescending(x => x.Priority),
            Order.Name => jobs.OrderBy(x => x.Title),
            _ => jobs
        };
        var stack = new StackPanel();
        foreach (var job in jobs)
        {
            var row = new DockPanel { MinHeight = 27, Opacity = job.Done ? .6 : 1 };
            var check = new CheckBox { IsChecked = job.Done, VerticalAlignment = VerticalAlignment.Center, Margin = new(4, 0, 3, 0) };
            check.Click += (_, _) => { job.Done = check.IsChecked == true; Save(); Render(f); };
            row.Add(check, Dock.Left);
            var options = new ContextMenu();
            f.Protect(options);
            options.Add("编辑…", () => EditJob(f, job));
            foreach (int delta in new[] { -1, 1 })
                options.Add(delta < 0 ? "上移" : "下移", () =>
                {
                    var rows = state.Jobs.Where(j => j.Zone == z.Id).ToList();
                    int i = rows.IndexOf(job) + delta;
                    if (i < 0 || i >= rows.Count)
                        return;
                    Swap(state.Jobs, job, rows[i]);
                    z.Sort = Order.Manual;
                    Save();
                    Render(f);
                });
            options.Add("删除待办", () => { state.Jobs.Remove(job); Save(); Render(f); });
            row.ContextMenu = options;
            row.Add(UI.Button("⋯", () => { options.PlacementTarget = row; options.IsOpen = true; }, "更多操作"), Dock.Right);
            if (job.Attachment is { } file)
            {
                row.Add(UI.Button("附件", () => ShellFiles.Invoke(file), file.Path), Dock.Right);
            }
            if (job.Due is { } date)
            {
                var due = UI.Text(date.ToString("MM/dd"), 11);
                due.ToolTip = date.ToString("yyyy-MM-dd");
                if (!job.Done && date < Dates.Today(LocalZone))
                    due.Foreground = Brushes.LightSalmon;
                row.Add(due, Dock.Right);
            }
            var edit = UI.Button("", () => EditJob(f, job), job.Title);
            var label = UI.Text(new[] { "", "!  ", "!!  " }[job.Priority] + job.Title);
            if (job.Done)
                label.TextDecorations = TextDecorations.Strikethrough;
            edit.Content = label;
            edit.HorizontalContentAlignment = HorizontalAlignment.Left;
            row.Children.Add(edit);
            stack.Children.Add(row);
        }
        panel.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        f.View = panel;
    }
    void EditJob(Frame f, Job? old)
    {
        f.Hold();
        try
        {
            var job = old ?? new Job { Zone = f.Zone.Id };
            var title = new TextBox { Text = job.Title, MaxLength = 240 };
            var due = new TextBox { Text = job.Due?.ToString("yyyy-MM-dd") ?? "" };
            var priority = new ComboBox { ItemsSource = new[] { "普通", "重要", "紧急" }, SelectedIndex = job.Priority, Height = 26 };
            var d = new Dialog("待办");
            d.Field("标题", title);
            d.Field("截止日期（yyyy-MM-dd，可留空）", due);
            d.Field("优先级", priority);
            DateOnly date = default;
            if (!d.Accept(() => !string.IsNullOrWhiteSpace(title.Text) && (string.IsNullOrWhiteSpace(due.Text) ||
                DateOnly.TryParseExact(due.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))))
                return;
            job.Title = title.Text.Trim();
            job.Due = string.IsNullOrWhiteSpace(due.Text) ? null : date;
            job.Priority = priority.SelectedIndex;
            if (old == null)
                state.Jobs.Add(job);
            Save();
            Render(f);
        }
        finally { f.Release(); }
    }
}
