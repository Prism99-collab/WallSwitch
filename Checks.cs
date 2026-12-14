using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
namespace WallSwitch;

public partial class MainWindow
{
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetParent")]
    static extern nint NativeParent(nint child);
    static bool testing;
    static void CheckStartup()
    {
        testing = true;
        Library.Root = Path.Combine(Path.GetTempPath(), "WallSwitchTest-" + Guid.NewGuid());
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        const string report = "Tools/startup-test.txt";
        try
        {
            var w = new MainWindow { ShowActivated = false, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
            var l = w.lib;
            l.Glass = true; l.Current = l.Files[0]; l.Selected = l.Files[1]; w.Palette();
            var handle = new System.Windows.Interop.WindowInteropHelper(w);
            bool shown = false;
            w.IsVisibleChanged += (_, _) => shown |= w.IsVisible;
            w.Dispatcher.InvokeAsync(async () =>
            {
                static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
                static async Task Until(Func<bool> ready, string why)
                {
                    var timeout = System.Diagnostics.Stopwatch.StartNew();
                    while (!ready() && timeout.ElapsedMilliseconds < 8000) await Task.Delay(20);
                    Check(ready(), why);
                }
                try
                {
                    Check(!shown && !w.IsVisible && handle.Handle != 0 && !IsWindowVisible(handle.Handle),
                        "Tray launch exposed the window before Open");
                    Check(w.timer.IsEnabled && !w.waitingForDesktop && w.stillCover == null && w.live == null &&
                        w.Poster.Source == null && w.Backdrop.Source == null, "Unexpected work on hidden startup");
                    var due = l.Due;
                    w.OpenWindow();
                    await Until(() => w.IsLoaded && w.Poster.Source != null && w.Backdrop.Source != null, "First preview and Glass");
                    Check(w.IsVisible && IsWindowVisible(handle.Handle) && w.Shell.ActualWidth > 0 && l.Due == due,
                        "Opening must render without resetting playback");
                    w.Hide(); w.OpenWindow();
                    Check(w.IsVisible && IsWindowVisible(handle.Handle) && l.Due == due, "Reopen from tray");
                    l.ShowTray = false; l.Tray = false;
                    w.Close();
                    Check(!w.IsVisible && !w.exiting && w.NeedsTray && w.timer.IsEnabled && !w.glassTimer.IsEnabled &&
                          !w.ringTimer.IsEnabled && w.Movie.Source == null && w.previewRequest == null, "Close idle app to tray");
                    var snapshots = Enumerable.Range(1, 32).Select(i => { l.Volume = i; return l.SaveAsync(); }).ToArray();
                    l.Volume = 0; l.Save();
                    await Task.WhenAll(snapshots);
                    Check(Library.Load().Volume == 0 && !File.Exists(Path.Combine(Library.Root, "library.json.tmp")), "Ordered exit save");
                    w.OpenWindow();
                    Check(w.IsVisible && !w.NeedsTray && l.Due == due, "Hidden icon preference on reopen");
                    l.ShowTray = true;

                    // Simulate a missing shell, then restore to our own off-screen
                    // HWND. Never parent a test surface to the user's desktop.
                    w.isolatedHost = -1;
                    l.Span = true; l.Animate = false;
                    await w.RestoreSessions();
                    Check(w.waitingForDesktop && w.stillCover == null, "Defer until desktop exists");
                    w.isolatedHost = handle.Handle;
                    Check(w.isolatedHost != 0, "Missing isolated test host");
                    w.CheckExplorer();
                    await Until(() => w.stillCover != null && !l.Busy, "Resume deferred layer");
                    var prior = w.stillCover;
                    Check(!w.waitingForDesktop && NativeParent((nint)prior!.Tag) == handle.Handle, "Isolated layer");
                    w.CheckExplorer();
                    Check(!l.Busy && w.stillCover == prior, "No duplicate restore");
                    Check(!await w.Change("", Path.Combine(Library.Root, "missing.png"), false) &&
                        w.stillCover == prior && l.Current == l.Files[0], "Missing media must preserve wallpaper");
                    var clip = Path.Combine(AppContext.BaseDirectory, "Northern Drift.mp4");
                    l.Files.Add(clip); l.Running = true; l.Animate = true; l.Reset();
                    Check(await w.Change("", clip), "video before close");
                    var host = w.live!;
                    var surface = (VideoSurface)host.Content;
                    w.sessionLocked = true; w.Playback();
                    Check(surface.Paused && !w.glassTimer.IsEnabled, "Locked session must pause wallpaper and Glass");
                    w.sessionLocked = false; w.Playback();
                    Check(!surface.Paused, "Unlocked session must resume playback");
                    w.Choose(clip);
                    due = l.Due;
                    w.Close();
                    var position = surface.Player.Position;
                    await Until(() => surface.Player.Position > position, "playback continued while hidden");
                    Check(w.NeedsTray && !w.IsVisible && !w.exiting && w.live == host && !w.ringTimer.IsEnabled &&
                        !w.glassTimer.IsEnabled && w.Movie.Source == null && w.Poster.Source == null, "Close live session to tray");
                    w.OpenWindow();
                    Check(w.IsVisible && l.Due == due && w.live == host, "Restore live session without restarting playback");
                    Check(w.Poster.Source is DrawingImage, "Restore shared live preview");
                    Check(w.glassPlayer == surface.Player, "Restore Glass player");
                    w.Close();
                    var menu = w.tray.ContextMenuStrip!;
                    Check(menu.Items[menu.Items.Count - 1].Text == "Exit WallSwitch", "Tray menu exit");
                    menu.Items[menu.Items.Count - 1].PerformClick();
                    Check(w.exiting && !w.timer.IsEnabled && host.Content == null && w.spareHost == null, "Tray exit cleanup");
                    File.WriteAllText(report, "PASS hidden startup, idle and live Close, tray icon recovery, background playback, reopen, tray Exit, Glass, delayed desktop and missing media");
                }
                catch (Exception e) { File.WriteAllText(report, e.ToString()); Environment.ExitCode = 1; }
                finally { if (!w.exiting) w.Quit(); }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            w.RunWindow(app, true);
        }
        catch (Exception e) { File.WriteAllText(report, e.ToString()); Environment.ExitCode = 1; }
    }
    static void RunChecks()
    {
        testing = true;
        Library.Root = Path.Combine(Path.GetTempPath(), "WallSwitchTest-" + Guid.NewGuid());
        var app = new Application();
        try
        {
            var w = new MainWindow { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
            w.Loaded += async (_, _) =>
            {
                try
                {
                    void Check(bool ok, string msg) { if (!ok) throw new Exception(msg); }
                    await Task.Delay(1100);
                    var l = w.lib;
                    foreach (var extension in new[] { "gif", "mkv", "webm", "av1", "hevc", "wmv", "avi", "mp4" }) Check(Library.Video("test." + extension) && Library.Supported("test." + extension), "video classification " + extension);
                    Check(l.Files.Count == 4 && w.Poster.Source != null, "default preview");
                    void Snapshot(string name)
                    {
                        w.UpdateLayout();
                        var img = new RenderTargetBitmap(1240, 854, 96, 96, PixelFormats.Pbgra32);
                        img.Render(w);
                        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(img));
                        using (var stream = File.Create("Tools/" + name + ".png")) enc.Save(stream);
                    }
                    if (Environment.GetCommandLineArgs().Contains("--screenshots"))
                    {
                        w.timer.Stop();
                        l.Glass = true; l.Style = 1; l.Randomize = true; l.Running = true;
                        l.Selected = l.Current = "Ember Ridge.jpg";
                        l.Minutes = 5; l.Reset(); l.Due = DateTime.UtcNow.AddSeconds(184);
                        l.QueueNext("Jade Valley.jpg");
                        l.Remaining = new() { "Blue Hour.jpg", "Jade Valley.jpg", "Orchid Haze.jpg" };
                        l.Buttons = "#FFB895"; l.Highlights = "#FFC197"; l.Hearts.Add(l.Current);
                        w.Palette(); w.Refresh(); w.Say("All displays   ·   Ember Ridge");
                        Directory.CreateDirectory("docs/images");
                        async Task Capture(string name)
                        {
                            await Task.Delay(1400);
                            w.UpdateLayout();
                            var photo = new RenderTargetBitmap(2480, 1708, 192, 192, PixelFormats.Pbgra32);
                            photo.Render(w);
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(photo));
                            using var output = File.Create($"docs/images/{name}.png");
                            encoder.Save(output);
                        }
                        await Capture("library");
                        w.Studio("Jade Valley.jpg", new Grade { Contrast = 1.1, Saturation = 1.25 });
                        await Capture("studio");
                        w.Back(w, new());
                        var monitors = w.connected.Keys.ToArray();
                        if (monitors.Length == 2)
                        {
                            var other = l.Displays[monitors[0]];
                            other.Independent = true; other.Current = "Blue Hour.jpg";
                            w.Displays(w, new());
                            await Capture("displays");
                        }
                        return;
                    }
                    Snapshot("preview");
                    Check(w.thumbs.Count == 4, "initial visible thumbnails");
                    Check(w.TargetStrip.Children.Count == 1 + w.connected.Count, "display selector");
                    for (int i = 0; i < 20; i++) w.ChangedDisplays(null, EventArgs.Empty);
                    await Task.Delay(150);
                    Check(w.displayEvent == 0, "redundant display updates");
                    w.EditPlaylist(w, new()); Check(w.Rows.Children.Count > 1, "playlist editor"); w.Back(w, new()); w.Preferences(5); await Task.Delay(400); Snapshot("appearance"); w.Preferences(0); await Task.Delay(450); Snapshot("prefs");
                    for (int i = 1; i <= 4; i++) w.Preferences(i);
                    Check(l.AutomaticUpdates && w.updateAction?.Content as string == "Check for updates", "update preferences");
                    w.offer = new(new Version(2, 0, 0), "example", 100, [], "New features", []);
                    w.PaintUpdate(); w.UpdateLayout();
                    Check(w.UpdateNotice.IsVisible && w.updateAction?.Content as string == "Install & restart" &&
                        w.updateNotes!.IsVisible && w.updateProgress!.Visibility == Visibility.Collapsed, "update offer");
                    w.offer = null; w.PaintUpdate();
                    Check(!w.UpdateNotice.IsVisible, "dismiss offer");
                    w.Displays(w, new()); await Task.Delay(450); Snapshot("displays"); w.Back(w, new()); await Task.Delay(400);
                    Check(w.Scroll.ScrollableHeight == 0, "card sizing");
                    var f = l.Files[0];
                    l.Running = true; l.Current = f; l.Minutes = 1; l.Randomize = true; w.ResetTimer(); w.Controls();
                    Check(w.ClockBox.IsVisible && w.Countdown.Text == "01:00", "countdown");
                    l.Countdown = false; w.UpdateClock(); Check(!w.ClockBox.IsVisible, "hidden countdown");
                    l.Countdown = true; l.Running = false; w.Controls();
                    var pin = await DesktopHost.Play(Library.Resolve(f), 1, () => { }, new System.Windows.Interop.WindowInteropHelper(w).Handle, 350);
                    Check(((VideoSurface)pin.Content).Still?.PixelWidth == 3840, "still transition");
                    pin.Close();
                    w.Star(f); w.Move(f, 3);
                    Check(Library.Load().Files[3] == f && Library.Load().Hearts.Contains(f), "persistence");
                    l.Randomize = false; l.Current = f; Check(l.Next(l.Pool()) == l.Files[0], "order wrap");
                    l.Randomize = true;
                    var seen = new System.Collections.Generic.HashSet<string> { f };
                    for (int j = 0; j < 3; j++) { l.Current = l.Next(l.Pool()); Check(seen.Add(l.Current!), "shuffle cycle"); }
                    l.Current = f;
                    for (int i = 0; i < 50; i++) Check(l.Next(l.Pool()) != f, "shuffle");
                    l.OnlyStars = true; Check(l.Pool().Count == 1, "favorites");
                    Check(Library.Read(Library.Export(f), 0).PixelWidth == 3840, "export");
                    var v = Path.GetFullPath("Tools/sample.mp4");
                    await w.ImportFiles(new[] { v, v }, true, rule: Decision.Skip);
                    for (int i = 0; i < 80 && w.Movie.NaturalVideoWidth == 0; i++) await Task.Delay(100);
                    Check(l.Files.Count == 5 && w.Movie.NaturalVideoWidth == 640, "video import " + w.Status.Text);
                    var host = await DesktopHost.Play(v, 0, () => throw new Exception("Playback failed"), new System.Windows.Interop.WindowInteropHelper(w).Handle);
                    await Task.Delay(2800);
                    var video = ((VideoSurface)host.Content).Player;
                    Check(video.NaturalVideoWidth == 640, "original video resolution");
                    var desktop = new Rect(-1920, 0, 3840, 1080);
                    foreach (int left in new[] { -1920, 0 })
                    {
                        var screen = new Rect(left, 0, 1920, 1080);
                        var view = VideoSurface.Viewport(screen, desktop, desktop.Size);
                        Check(view == new Rect(left + 1920, 0, 1920, 1080), "display offset");
                        Check(VideoSurface.Frame(view, 3840, 2160, l.VideoFit) == view, "4K display fit");
                    }
                    Check(VideoSurface.Frame(new Rect(0, 0, 1080, 1920), 3840, 2160, l.VideoFit) ==
                        new Rect(0, 656.25, 1080, 607.5), "portrait display fit");
                    Check(host.ActualWidth > 500 && video.Position.TotalSeconds is > 0 and < 2, "video loop and resize " + host.ActualWidth + " " + video.Position);
                    var child = new System.Windows.Interop.WindowInteropHelper(host).Handle;
                    var layer = NativeParent(child);
                    Check(layer != 0 && NativeParent(layer) == new System.Windows.Interop.WindowInteropHelper(w).Handle, "video layer missing");
                    w.live = host; l.Current = v; w.SyncPreview();
                    Check(w.Movie.Source == null && w.Poster.Source is DrawingImage, "preview must reuse desktop decoder");
                    w.ReleasePreview(); w.live = null;
                    host.Close();
                    Check(NativeParent(layer) == 0, "video layer leaked");
                    l.Glass = true; l.Tint = "#213344"; l.Buttons = "#F8AC99"; l.Highlights = "#FFBE94";
                    l.Current = f; w.Palette(); await Task.Delay(600); Check(w.Backdrop.Source != null, "glass image");
                    l.Animate = false; w.SelectTarget(System.Linq.Enumerable.First(w.connected.Keys)); w.Mode(w.Shuffle, new()); Check(w.ModeX.X == 125, "reduced motion"); w.SelectTarget("");
                    l.OnlyStars = false; l.Animate = true;
                    l.Running = true; l.Current = f; l.Selected = f; l.Minutes = 1; w.ResetTimer(); w.Refresh(); await Task.Delay(650); Snapshot("active"); l.Running = false;
                    var ordered = new Rotation { Current = l.Files[1], Playlist = l.Files.Take(3).ToList() };
                    ordered.QueueNext(v);
                    Check(ordered.Upcoming(ordered.Candidates(l)) == v, "one-off choice");
                    ordered.CommitWallpaper(v, l);
                    Check(ordered.Queued == null && ordered.Upcoming(ordered.Candidates(l)) == l.Files[2], "resume ordered list");
                    ordered.QueueNext(f); ordered.History.Push(v); ordered.History.Push(f); ordered.History.Push(v);
                    ordered.Remaining.Add(f); ordered.Forget(f);
                    Check(ordered.Queued == null && !ordered.Remaining.Contains(f) && ordered.History.SequenceEqual(new[] { v, v }), "forget removed wallpaper");
                    w.SetNext(l, v);
                    Check(Library.Load().Queued == v && w.DismissNext.IsVisible && (string)w.NextImage.Tag == v, "queued item saved");
                    w.Stop.Visibility = Visibility.Visible;
                    foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 3 })
                    {
                        w.Width = Math.Min(1240, 1920 / scale); w.Height = Math.Min(854, 1032 / scale);
                        await Task.Delay(160); w.UpdateLayout();
                        var target = new RenderTargetBitmap((int)(w.Width * scale), (int)(w.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                        target.Render(w);
                        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(target));
                        using (var stream = File.Create($"Tools/layout-{scale * 100:0}.png")) png.Save(stream);
                        Check(w.ActualWidth <= 1920 / scale + 1 && w.ActualHeight <= 1032 / scale + 1, "window exceeds work area " + scale);
                        Check(!w.ShortWindow || w.Scroll.ScrollableHeight == 0, "nested scroll range");
                        Check(w.Auto.ActualHeight >= 28 && w.NextButton.FontSize >= 14 && w.FolderLabel.FontSize >= 12, "compact sizing");
                        Check(w.MenuButton.IsVisible == w.CompactWindow, "library navigation " + scale);
                        if (w.CompactWindow) { w.ShowRail(true); w.UpdateLayout(); Check(w.Sidebar.IsVisible, "drawer"); }
                        foreach (FrameworkElement el in new FrameworkElement[] { w.Apply, w.Lock, w.PlayPause, w.Scroll, w.Filter, w.EditList, w.Auto, w.Heart, w.Nav, w.Stop, w.AddFolderButton, w.DismissNext, w.NextButton, w.TransportPanel })
                        {
                            var rect = el.TransformToAncestor(w).TransformBounds(new Rect(el.RenderSize));
                            var limit = w.Sidebar.IsAncestorOf(el) ? Math.Max(742, w.ActualHeight) : w.BodyScroll.ExtentHeight + 65;
                            Check(rect.Left >= -1 && rect.Top >= -1 && rect.Right <= w.ActualWidth + 1 && rect.Bottom <= limit + 1 && rect.Height > 0, $"{el.Name} at {scale} {rect}");
                        }
                        Check(w.AddFolderButton.TranslatePoint(new Point(0, w.AddFolderButton.ActualHeight), w.TransportPanel).Y <= 1, "sidebar overlap " + scale);
                        Check(w.Filter.TranslatePoint(new Point(w.Filter.ActualWidth, 0), w.StudioButton).X <= 1, "collection overlap " + scale);
                        Check(w.NextTitle.TranslatePoint(new Point(w.NextTitle.ActualWidth, 0), w.DismissNext).X <= 1, "queued label overlap " + scale);
                        if (w.CompactWindow) w.ShowRail(false);
                        Check(w.Apply.TranslatePoint(new Point(0, w.Apply.ActualHeight), w.Lock).Y <= 0, "overlapping apply at " + scale);
                    }
                    w.Width = 1020; w.Height = 752; await Task.Delay(200); w.UpdateLayout();
                    Check(w.NextTitle.Text == "sample" && w.NextTitle.ActualWidth > 65, "queued filename space");
                    w.ClearNext(w, new());
                    Check(!w.DismissNext.IsVisible && Library.Load().Queued == null, "clear queued wallpaper");
                    for (int tab = 0; tab < 6; tab++)
                    {
                        w.Preferences(tab); w.UpdateLayout();
                        Check(w.Tabs.Children.Cast<FrameworkElement>().All(c => c.TranslatePoint(new Point(c.ActualWidth, 0), w.Tabs).X <= w.Tabs.ActualWidth + 1), "settings tabs " + tab);
                        foreach (var row in w.Rows.Children.OfType<Border>().Where(b => b.Child is DockPanel))
                        {
                            var dock = (DockPanel)row.Child;
                            var control = (FrameworkElement)dock.Children[0];
                            var copy = (FrameworkElement)dock.Children[dock.Children.Count - 1];
                            Check(copy.ActualWidth >= 100 && control.TranslatePoint(new Point(control.ActualWidth, 0), dock).X <= dock.ActualWidth + 1, "settings row clipped " + tab + " " + copy.ActualWidth);
                        }
                    }
                    w.Back(w, new());
                    w.Width = 1240; w.Height = 854; await Task.Delay(200);
                    var duplicate = Path.Combine(Library.Root, "copy.jpg");
                    var filename = Path.Combine(Library.Root, f.ToUpperInvariant());
                    File.Copy(Library.Resolve(f), duplicate);
                    File.Copy(Library.Resolve(l.Files[0]), filename);
                    Check(w.Match(duplicate, l.Files).reason == "Identical contents", "byte comparison");
                    Check(w.Match(filename, new() { f }).reason == "Matching filename", "filename");
                    Check(w.Match(Library.Resolve(f), l.Files).reason == "Same location", "path");
                    var close = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                    bool shown = false;
                    close.Tick += (_, _) =>
                    {
                        if (w.OwnedWindows.Count == 0) return;
                        close.Stop(); var dialog = w.OwnedWindows[0];
                        var bitmap = new RenderTargetBitmap((int)dialog.ActualWidth, (int)dialog.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(dialog); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bitmap));
                        using (var stream = File.Create("Tools/compare.png")) enc.Save(stream);
                        shown = true; dialog.Close();
                    };
                    close.Start(); await w.ImportFiles(new[] { duplicate }); close.Stop();
                    Check(shown && !l.Files.Contains(duplicate), "duplicate cancellation " + w.Status.Text);
                    l.Playlist = new() { v, f }; l.Remaining = new() { v }; l.History.Push(f); l.QueueNext(f);
                    var r = l.Displays.Values.First(); r.Current = f; r.Remaining = new() { f }; r.Playlist = new() { f, v }; r.Independent = true;
                    await w.ImportFiles(new[] { duplicate }, rule: Decision.Replace);
                    Check(l.Queued == duplicate && l.Files.Count == 5 && l.Hearts.Contains(duplicate) && l.History.Peek() == duplicate && r.Remaining.Contains(duplicate) && l.Remaining.Contains(v) && r.Playlist[0] == duplicate && r.Current == duplicate && l.Playlist[1] == duplicate && l.Current == duplicate && File.Exists(duplicate) && File.Exists(Library.Resolve(f)), "replace references");
                    l.QueueNext(null);
                    w.Diagnostics(); w.Back(w, new());
                    Check(Obscured(new(0, 0, 100, 100), new() { new(0, 0, 50, 100), new(50, 0, 50, 100) }) && !Obscured(new(0, 0, 100, 100), new() { new(0, 0, 99, 100) }), "covered windows");
                    w.Workspace(w, new()); await Task.Delay(300); Snapshot("workspace");
                    w.Collections(); w.Explore();
                    w.Quick(); await Task.Delay(400); Check(w.flyout?.IsVisible == true, "Quick controls"); w.flyout!.Close();

                    w.Preferences(2); w.Preferences(4);
                    l.Scenes["Work"] = w.CaptureScene(); w.Profiles(); await Task.Delay(300); Snapshot("profiles");
                    var monday = new DateTime(2026, 12, 14, 9, 30, 0);
                    Rule[] rules = { new("Morning", 0, "08:00", 1), new("Work", 4, "editor", 0), new("Night", 2, "", 0), new("Weekend", 0, "08:00", 2) };
                    Check(ResolveRule(rules, monday, "other", null, 420, 1110, "") == "Morning" && ResolveRule(rules, monday, "editor", null, 420, 1110, "") == "Work" && ResolveRule(rules, monday.AddDays(-1), "", null, 420, 1110, "") == "Weekend" && ResolveRule(rules, monday.AddHours(10), "", null, 420, 1110, "") == "Night", "schedule");
                    w.WidgetsPage();
                    for (int kind = 0; kind <= 8; kind++) l.Widgets.Add(new Gadget(kind));
                    w.widgets.Items = l.Widgets;
                    var drawing = new DrawingVisual(); using (var dc = drawing.RenderOpen()) w.widgets.Draw(dc, new Rect(0, 0, 1280, 720));
                    Check(!drawing.ContentBounds.IsEmpty, "widget drawing");
                    l.Widgets.Clear();
                    w.Studio(duplicate); await Task.Delay(1200); Snapshot("studio");
                    w.Back(w, new());
                    l.Style = 3; l.Glass = false; w.Palette(); w.Translate(); await Task.Delay(320); Snapshot("light");
                    w.Preferences(5); await Task.Delay(280); Snapshot("light-settings");
                    static double Luminance(Brush brush) => Light(((SolidColorBrush)brush).Color);
                    Check(Luminance(w.Background) > .8 && Luminance(w.PanelBrush) > .95 &&
                        Luminance((Brush)w.Resources["Rail"]) > .9 && Luminance(w.PageTitle.Foreground) < .1 &&
                        Luminance(w.ControlFill) > .75 && Luminance(w.Muted) < .17 &&
                        Luminance(w.Accent) < .1 && Luminance(w.Query.Foreground) < .1, "Light theme contrast");
                    w.Preferences(4); await Task.Delay(240); Snapshot("light-system");
                    Check(Luminance(w.updateHeading!.Foreground) < .1, "Light update text");
                    l.Style = 0; w.Palette(); w.Preferences(0);
                    Check(Luminance(w.PanelBrush) < .1 && Luminance(w.Muted) > .5 && Luminance(w.PageTitle.Foreground) > .8,
                        "Restoring dark theme");
                    w.Back(w, new());
                    l.Language = 2; w.Translate(); Check(w.SectionName.Text == "المجموعة", "language");
                    var details = await w.Inspect(duplicate); Check(details.Height == 2160, "metadata");
                    var preset = new Grade { Zoom = 1.5, Mirror = true, Flip = true, Warmth = .2, Blur = 2, Vignette = true, Light = .1 };
                    var proof = await Workshop.Render(duplicate, preset, 0, false, default, 360);
                    Check(Library.Read(proof, 0).PixelWidth == 360, "Studio render");
                    var clip = await Workshop.Render(v, new Grade { Start = .1, End = .9, Mirror = true }, 24, true, default);
                    Check(File.Exists(clip) && clip != v, "video trim and fps");
                    var testParent = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                    for (int effect = 0; effect < 7; effect++)
                    {
                        var win = await DesktopHost.Play(clip, 1, () => { }, testParent, 100, options: new Rotation { Transition = effect }, speed: 1.25);
                        Check(((VideoSurface)win.Content).Player.NaturalVideoWidth == 640, "transition " + effect); win.Close();
                    }
                    l.Albums["Test"] = new() { v, duplicate }; l.Edits[duplicate] = preset; w.Save();
                    Validate(Library.Load()); Check(Library.Load().Edits[duplicate] == preset, "preset persistence");
                    var config = Path.Combine(Library.Root, "library.json"); File.WriteAllText(config, "{");
                    Check(Library.Load().Files.Count > 0 && File.Exists(config + ".damaged"), "recovery");
                    File.WriteAllText("Tools/rc-checks.txt", "PASS schedule, app override, widgets, languages, metadata, Studio photo/video, transitions, backup recovery");

                    File.WriteAllText("Tools/test.txt", "PASS UI, video, rotation, queued playback, compact window and simulated 100–300% layouts, six settings tabs, dialog cancellation, duplicate path/name/hash, replacement and diagnostics");
                }
                catch (Exception e) { File.WriteAllText("Tools/test.txt", e.ToString()); }
                finally { w.Quit(); }
            };
            app.Run(w);
        }
        catch (Exception e) { File.WriteAllText("Tools/test.txt", e.ToString()); }
    }
}
