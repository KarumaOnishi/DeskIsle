using System.Globalization;
using System.Windows.Controls.Primitives;
namespace DeskIsle;

interface ICalendarSource
{
    IEnumerable<Appointment> Between(Guid zone, DateTimeOffset start, DateTimeOffset end);
}
class LocalCalendar(State state) : ICalendarSource
{
    public IEnumerable<Appointment> Between(Guid zone, DateTimeOffset start, DateTimeOffset end) =>
        state.Events.Where(a => a.Zone == zone && a.Start < end && a.End > start).OrderBy(a => a.Start);
}
static class Dates
{
    public static TimeZoneInfo Zone(bool system) => system ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");
    public static DateTimeOffset? Parse(string input, TimeZoneInfo zone)
    {
        if (!DateTime.TryParseExact(input.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ||
            zone.IsInvalidTime(dt) || dt.Year is < 2 or > 9998)
            return null;
        return new(dt, zone.GetUtcOffset(dt));
    }
    public static DateTimeOffset Start(DateOnly date, TimeZoneInfo zone)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(dt))
            dt = dt.AddMinutes(1);
        return new(dt, zone.GetUtcOffset(dt));
    }
    public static DateOnly Today(TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.Now, zone).DateTime);
}

partial class Isle
{
    readonly Dictionary<Guid, DateOnly> selected = [];
    readonly DispatcherTimer midnight = new();
    TimeZoneInfo LocalZone => Dates.Zone(state.SystemTime);
    void ScheduleMidnight()
    {
        midnight.Stop();
        var midnightAt = Dates.Start(Dates.Today(LocalZone).AddDays(1), LocalZone);
        midnight.Interval = TimeSpan.FromSeconds(Math.Max(1, (midnightAt - DateTimeOffset.Now).TotalSeconds + 1));
        midnight.Start();
    }
    void RefreshCalendars()
    {
        foreach (var frame in frames.Values.Where(f => f.Zone.Kind == Kind.Calendar))
            Render(frame);
        ScheduleMidnight();
    }
    void CalendarView(Frame f)
    {
        var z = f.Zone;
        var zone = LocalZone;
        var today = Dates.Today(zone);
        var day = selected.GetValueOrDefault(z.Id, today);
        var first = new DateOnly(day.Year, day.Month, 1);
        var calendar = new LocalCalendar(state);
        var panel = new StackPanel { Margin = new(6, 3, 6, 4) };
        void Pick(DateOnly next)
        {
            if (next.Year is > 1 and < 9999)
            {
                selected[z.Id] = next;
                Render(f);
            }
        }
        var top = new DockPanel { Height = 27 };
        top.Add(UI.Button("‹", () => Pick(day.AddMonths(-1)), "上个月"), Dock.Left);
        top.Add(UI.Button("›", () => Pick(day.AddMonths(1)), "下个月"), Dock.Right);
        top.Add(UI.Button("今天", () => Pick(today)), Dock.Right);
        var month = UI.Text(day.ToString("yyyy 年 M 月"), 14);
        month.Margin = new(5, 0, 0, 0);
        month.ToolTip = state.SystemTime ? "系统时区" : "日本时间";
        top.Children.Add(month);
        panel.Children.Add(top);
        var grid = new UniformGrid { Columns = 7 };
        foreach (char name in "一二三四五六日")
        {
            var w = UI.Text(name.ToString(), 11);
            w.TextAlignment = TextAlignment.Center;
            w.Opacity = .68;
            w.Height = 20;
            grid.Children.Add(w);
        }
        int offset = ((int)first.DayOfWeek + 6) % 7;
        int count = ((offset + DateTime.DaysInMonth(day.Year, day.Month) + 6) / 7) * 7;
        for (int i = 0; i < count; i++)
        {
            var date = first.AddDays(i - offset);
            var btn = UI.Button(date.Day.ToString(), () => Pick(date));
            btn.Width = btn.Height = Layout.DaySide;
            btn.HorizontalAlignment = HorizontalAlignment.Center;
            btn.VerticalAlignment = VerticalAlignment.Center;
            btn.Padding = new(0);
            if (date.Month != day.Month)
                btn.Opacity = .42;
            if (date == today)
            {
                btn.Foreground = Brushes.LightSkyBlue;
                btn.FontWeight = FontWeights.Bold;
            }
            if (date == day)
                btn.Background = UI.Black(.5);
            bool has = calendar.Between(z.Id, Dates.Start(date, zone), Dates.Start(date.AddDays(1), zone)).Any();
            grid.Children.Add(new Border { Child = btn, BorderThickness = new(0, 0, 0, 2), BorderBrush = has ? Brushes.LightSkyBlue : Brushes.Transparent, Margin = new(2, 0, 2, 0) });
        }
        panel.Children.Add(grid);
        var line = new DockPanel { Margin = new(4, 5, 0, 2) };
        line.Add(UI.Button("＋ 日程", () => EditAppointment(f, day, null)), Dock.Right);
        line.Children.Add(UI.Text(day.ToString("M 月 d 日") + "  ·  " + (state.SystemTime ? "系统时间" : "日本时间"), 12));
        panel.Children.Add(line);
        var events = calendar.Between(z.Id, Dates.Start(day, zone), Dates.Start(day.AddDays(1), zone)).ToList();
        if (events.Count == 0)
        {
            var empty = UI.Text("当日暂无日程", 12);
            empty.Opacity = .65;
            empty.Margin = new(5, 2, 0, 0);
            panel.Children.Add(empty);
        }
        foreach (var a in events)
        {
            var localStart = TimeZoneInfo.ConvertTime(a.Start, zone);
            var localEnd = TimeZoneInfo.ConvertTime(a.End, zone);
            var start = localStart.ToString(localStart.Date == day.ToDateTime(TimeOnly.MinValue) ? "HH:mm" : "MM/dd HH:mm");
            var end = localEnd.ToString(localEnd.Date == day.ToDateTime(TimeOnly.MinValue) ? "HH:mm" : "MM/dd HH:mm");
            var row = new DockPanel();
            row.Add(UI.Button("×", () =>
            {
                if (UI.Confirm("删除这条日程？"))
                {
                    state.Events.Remove(a);
                    Save();
                    Render(f);
                }
            }, "删除日程"), Dock.Right);
            var edit = UI.Button("", () => EditAppointment(f, day, a), "编辑日程");
            edit.Content = UI.Text($"{start} – {end}   {a.Title}", 12);
            edit.HorizontalContentAlignment = HorizontalAlignment.Left;
            row.Children.Add(edit);
            panel.Children.Add(row);
        }
        f.View = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
    void EditAppointment(Frame f, DateOnly day, Appointment? old)
    {
        f.Hold();
        try
        {
            var zone = LocalZone;
            var title = new TextBox { Text = old?.Title ?? "", MaxLength = 240 };
            string Value(DateTimeOffset? value, int hour) => value == null ? day.ToString("yyyy-MM-dd") + " " + hour.ToString("D2") + ":00" :
                TimeZoneInfo.ConvertTime(value.Value, zone).ToString("yyyy-MM-dd HH:mm");
            var start = new TextBox { Text = Value(old?.Start, 9) };
            var end = new TextBox { Text = Value(old?.End, 10) };
            var dialog = new Dialog(old == null ? "新增日程" : "编辑日程");
            dialog.Field("标题", title);
            dialog.Field("开始时间（" + (state.SystemTime ? "系统时间" : "日本时间") + "，yyyy-MM-dd HH:mm）", start);
            dialog.Field("结束时间（可跨日）", end);
            if (!dialog.Accept(() => !string.IsNullOrWhiteSpace(title.Text) && Dates.Parse(start.Text, zone) is { } s && Dates.Parse(end.Text, zone) > s))
                return;
            if (old != null)
                state.Events.Remove(old);
            var a = new Appointment(f.Zone.Id, title.Text.Trim(), Dates.Parse(start.Text, zone)!.Value, Dates.Parse(end.Text, zone)!.Value);
            state.Events.Add(a);
            selected[f.Zone.Id] = DateOnly.FromDateTime(a.Start.DateTime);
            Save();
            Render(f);
        }
        finally { f.Release(); }
    }
}
