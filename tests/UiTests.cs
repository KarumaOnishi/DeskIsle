using DeskIsle;
using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
partial class Tests
{
    static void Capture(Frame f, string file)
    {
        var image = new RenderTargetBitmap((int)f.ActualWidth, (int)f.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render((Visual)f.Content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory("artifacts/qa");
        using var stream = File.Create("artifacts/qa/" + file + ".png");
        encoder.Save(stream);
    }
    static partial void UiTests(string root)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, "desktop")).FullName;
        var config = Path.Combine(root, "uisettings");
        var store = new Store(config);
        var state = new State();
        var lease = new DesktopLease(config, new MemoryIcons());
        var app = new Isle(store, state, lease, dir);
        Exception? failure = null;
        app.Startup += async (_, _) =>
        {
            try
            {
                await Task.Delay(500);
                var windows = app.Windows.OfType<Frame>().ToArray();
                app.TrayMenu();
                app.TrayMenu();
                Check(windows.All(x => !x.Topmost && !x.ShowInTaskbar), "tray rebuild and non-topmost windows");
                Check(windows.Length == 6 && !lease.Pending, "six real frames in isolation");
                foreach (var f in windows)
                {
                    Console.WriteLine($"{f.Zone.Kind} actual {f.Left},{f.Top} {f.ActualWidth}x{f.ActualHeight} expected {f.Area}");
                    var scale = VisualTreeHelper.GetDpi(f).DpiScaleX;
                    Check(f.View != null && Math.Abs(f.ActualWidth * scale - f.Area.W) < 3 && f.ActualHeight >= 25 &&
                        (!f.Zone.Fixed || Math.Abs(f.ActualHeight * scale - f.Area.H) < 3), f.Zone.Title + " dimensions");
                    Check(app.Menu(f).Items.Count >= 4, f.Zone.Title + " menu");
                    Capture(f, f.Zone.Kind + "-initial");
                    f.Hold();
                    f.Expand();
                }
                var file = Path.Combine(dir, "2026-12-31-一份很长很长很长的文档用来测试工作区中间省略效果和扩展名的显示.txt");
                File.WriteAllText(file, "isolated");
                await Task.Delay(850);
                Check(state.Links.Count == 1 && state.Links[0].Zone == state.Zones[2].Id, "real file watcher to work area");
                foreach (var f in windows)
                    Capture(f, f.Zone.Kind + "-open");
                var data = new DataObject(DataFormats.FileDrop, new[] { file });
                var control = windows.Single(f => f.Zone.Kind == Kind.Control);
                var todo = windows.Single(f => f.Zone.Kind == Kind.Todo);
                app.Drop(control, data, null);
                app.Drop(todo, data, null);
                await Task.Delay(500);
                Check(state.Jobs.Single().Attachment!.Live && state.Links.Single().Zone == control.Zone.Id, "drop to control and attach to task");
                Capture(control, "control-file");
                Capture(todo, "todo-file");
                control.ToggleMode();
                Check(store.Load().Zones[0].Fixed, "pin persisted");
                File.Move(file, Path.Combine(dir, "rename.txt"));
                await Task.Delay(750);
                Check(state.Links.Single().File.Name == "rename.txt" && state.Jobs.Single().Attachment!.Live, "watcher renames link and attachment");
                string longName = Path.Combine(dir, "用两行显示的文件名示例.txt");
                File.WriteAllText(longName, "test");
                File.WriteAllText(Path.Combine(dir, "notes.txt"), "test");
                await Task.Delay(750);
                app.Drop(control, new DataObject(DataFormats.FileDrop, new[] { longName }), null);
                await Task.Delay(600);
                var list = ((System.Windows.Controls.DockPanel)control.View!).Children.OfType<System.Windows.Controls.ListBox>().Single();
                var tiles = list.Items.Cast<System.Windows.Controls.ListBoxItem>().Select(i => (System.Windows.Controls.Grid)i.Content).ToList();
                var rows = tiles.Select(t => t.Children[0].TranslatePoint(new Point(), list).Y).ToArray();
                Check(rows.Length == 2 && rows[0] == rows[1], "single and double line names have aligned icons");
                Capture(control, "control-aligned");
                var area = windows.Single(f => f.Zone.Kind == Kind.Work);
                var options = area.SortButtons;
                Check(options.Count == 6 && options.All(i => i.IsVisible && i.ActualWidth > 0), "five sort buttons and direction on expanded bar");
                var calFrame = windows.Single(f => f.Zone.Kind == Kind.Calendar);
                var calendarContent = (System.Windows.Controls.StackPanel)((System.Windows.Controls.ScrollViewer)calFrame.View!).Content;
                var dayGrid = (System.Windows.Controls.Primitives.UniformGrid)calendarContent.Children[1];
                var days = dayGrid.Children.OfType<System.Windows.Controls.Border>().Select(b => (System.Windows.Controls.Button)b.Child).ToArray();
                Check(days.Length >= 28 && days.All(d => d.ActualHeight == d.ActualWidth && d.ActualHeight == Layout.DaySide), "calendar day buttons are square");
                Check(!calFrame.HandlePinClick(days[0],1) && !calFrame.HandlePinClick(days[0],2), "date clicks do not pin");
                foreach(var frame in windows)
                {
                    var rootGrid = (System.Windows.Controls.Grid)frame.Content;
                    var handles = rootGrid.Children.OfType<System.Windows.Controls.Grid>().Single().Children.OfType<System.Windows.Controls.Primitives.Thumb>().ToList();
                    Check(handles.Count == 8 && handles.All(t => t.IsVisible && t.ActualWidth >= 5 && t.ActualHeight >= 5), frame.Zone.Title + " eight resize handles");
                    bool was = frame.Zone.Fixed;
                    Check(!frame.HandlePinClick(rootGrid,1) && frame.HandlePinClick(rootGrid,2) && was!=frame.Zone.Fixed &&
                        !frame.HandlePinClick(rootGrid,1) && frame.HandlePinClick(rootGrid,2) && was==frame.Zone.Fixed, frame.Zone.Title+" blank area toggles pin both ways");
                }
                void Click(int index) => options[index].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Click((int)Order.FileType);
                Check(area.Zone.Sort == Order.FileType && !area.Zone.IsDescending, "select file type on strip");
                Click(5);
                Check(store.Load().Zones.Single(z=>z.Kind==Kind.Work).IsDescending && (string)options[5].Content=="↓","persist descending");
                Click(5);
                Check(!area.Zone.IsDescending && !area.HandlePinClick(options[0],1) && !area.HandlePinClick(options[0],2),"ascending and sort button protected");
                var workList = ((System.Windows.Controls.DockPanel)area.View!).Children.OfType<System.Windows.Controls.ListBox>().Single();
                var row = workList.Items.Cast<System.Windows.Controls.ListBoxItem>().Single();
                Check(!area.HandlePinClick(row,1) && !area.HandlePinClick(row,2),"double click file does not pin");
                row.IsSelected = true;
                var actions = (System.Windows.Controls.StackPanel)((System.Windows.Controls.DockPanel)row.Content).Children[0];
                Check(actions.Visibility == Visibility.Collapsed && actions.Children.Count == 2, "work actions hidden initially");
                row.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
                    { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
                await Task.Delay(120);
                Check(actions.IsVisible && row.IsSelected, "hover exposes rename and recycle without losing selection");
                Capture(area, "work-hover");
                row.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
                    { RoutedEvent = System.Windows.Input.Mouse.MouseLeaveEvent });
                Check(!actions.IsVisible, "hide work buttons after exit");
                var display = Screens.All().First(d=>d.Primary);
                var sample = state.Links[0];
                var pos = new System.Drawing.Point(display.Area.X+113,display.Area.Y+200);
                var map = new DesktopMap([new DesktopEntry(sample.File.Path,sample.Name,pos)],new(75,99),48);
                Check(Isle.ProjectIcons(state,[sample.File],map,[display],"test").Count==0,"grouped item absent from wallpaper");
                state.Links.Remove(sample);
                var restored=Isle.ProjectIcons(state,[sample.File],map,[display],"test");
                Check(restored.Single().Position==pos,"ungrouped icon at exact Shell position");
                var surface = new Isle.IconSurface(app,display);
                surface.Paint(restored,map);
                await Task.Delay(250);
                var canvas=(System.Windows.Controls.Canvas)surface.Content;
                var cell=(System.Windows.Controls.Border)canvas.Children[0];
                var visual=((System.Windows.Controls.StackPanel)cell.Child).Children[0];
                var actual=visual.PointToScreen(new Point());
                Check(Math.Abs(actual.X-pos.X)<=1 && Math.Abs(actual.Y-pos.Y)<=1,"rendered screen coordinates match");
                Check(cell.ContextMenu.Items.Count>=4 && canvas.Background==null,"context menu and transparent blank wallpaper");
                surface.Close();
                state.DesktopPositions["test"+sample.File.Key]=new(pos.X+60,pos.Y+25);
                Check(Isle.ProjectIcons(state,[sample.File],map,[display],"test").Single().Position.X==pos.X+60 &&
                    Isle.ProjectIcons(state,[sample.File],map,[display],"other").Single().Position==pos,"custom coordinates scoped to display topology");
                Check(sample.File.Live,"wallpaper operations leave original intact");
                state.Links.Add(sample);
                await ShellViewTest(dir);
                foreach (var f in windows)
                    f.Release();
            }
            catch (Exception e) { failure = e; }
            finally { app.Shutdown(); }
        };
        int code = app.Run();
        if (failure != null)
            throw failure;
        Check(code == 0 && !lease.Pending, "clean WPF exit");
    }
}
