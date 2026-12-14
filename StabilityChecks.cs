using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace WallSwitch;

public partial class MainWindow
{
    static void CheckStability()
    {
        testing = true;
        Library.Root = Directory.CreateTempSubdirectory("WallSwitch-Stability-").FullName;
        var app = new Application();
        var w = new MainWindow { ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        w.Loaded += async (_, _) =>
        {
            using var log = new StreamWriter("Tools/stability.txt") { AutoFlush = true };
            static void Require(bool ok, string label) { if (!ok) throw new Exception(label); }
            void Capture(string name)
            {
                w.UpdateLayout();
                var img = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                img.Render(w);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(img));
                using var file = File.Create("Tools/" + name + ".png"); png.Save(file);
            }
            try
            {
                await Task.Delay(600);
                w.timer.Stop();
                w.isolatedHost = new WindowInteropHelper(w).Handle;
                var l = w.lib;
                var keys = w.connected.Keys.ToArray();
                var files = l.Files;
                var first = files[0];
                l.Animate = false; l.Style = 3; w.Palette();
                Require(await w.Change("", first, syncAll: true), "initial photo");
                l.Minutes = 5; l.Randomize = true; l.Running = true; l.Reset();
                w.SelectTarget(keys[0]); w.UpdateLayout();
                Require(w.Auto.IsChecked == true && w.Now.Text == "Shuffle" && w.Interval.Text == "5 min" &&
                    w.ModeX.X == 125 && w.CustomizeButton.IsVisible, "shared settings");
                Capture("synced");
                w.Customize();
                Require(!w.FollowsGroup && !w.Active.Running && w.Active.Randomize && w.Active.Minutes == 5 && l.Running, "independent draft");
                w.SelectTarget(""); l.Running = l.Randomize = false;
                log.WriteLine("PASS shared settings and independent draft");
                if (keys.Length >= 2)
                {
                    string left = keys[0], right = keys[1];
                    l.Animate = true; l.Fade = 700;
                    var sw = Stopwatch.StartNew();
                    var x = w.Change(left, files[1], automatic: true);
                    var y = w.Change(right, files[2], automatic: true);
                    await Task.WhenAny(x, y);
                    long one = sw.ElapsedMilliseconds;
                    Require(await x && await y, "parallel change");
                    log.WriteLine($"Parallel photo transitions, first {one} ms, both {sw.ElapsedMilliseconds} ms");
                    l.Animate = false;
                    w.SelectTarget("");
                    Require(!w.TagLine.Text.Contains("APPLIED"), "incorrect all-displays label");
                    var before = w.pins.Values.ToArray();
                    var a = l.Displays[left]; var b = l.Displays[right]; var due = a.Due; var minutes = a.Minutes; var fit = b.Fit;
                    var bad = Path.Combine(Library.Root, "unreadable.jpg"); File.WriteAllText(bad, "invalid image");
                    var scene = w.CaptureScene();
                    scene.Screens[left].Current = files[3]; scene.Screens[left].Minutes = 29;
                    scene.Screens[right].Current = bad; scene.Screens[right].Fit = 2;
                    Require(!await w.UseScene(scene), "bad scene accepted");
                    w.Save();
                    Require(a.Current == files[1] && b.Current == files[2] && a.Minutes == minutes && a.Due == due &&
                        b.Fit == fit && before.All(w.pins.Values.Contains) && Library.Load().Displays[left].Current == files[1], "partial profile commit");
                    Require(await w.Change("", first, syncAll: true), "sync after failure");
                    var good = w.CaptureScene() with { Span = true, Volume = 30 };
                    good.Screens[""].Current = files[2];
                    Require(await w.UseScene(good) && l.Span && l.Volume == 30, "profile");
                    w.UndoChange(); while (w.restoring) await Task.Delay(20);
                    Require(!l.Span && l.Volume == 0 && l.Current == first, "profile undo");
                    log.WriteLine("PASS concurrent displays, applied badge, decode failure rollback, span and volume undo");
                }
                var missing = Path.Combine(Library.Root, "missing.jpg");
                l.Files.Insert(0, missing); l.Playlist = new() { first, files[2] }; l.QueueNext(files[2]); l.Running = true;
                w.Save();
                w.marked.Add(missing); w.marked.Add(files[3]); w.EditPlaylist(w, new());
                var apply = (Button)w.Tabs.Children[w.Tabs.Children.Count - 1];
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (l.Busy || !w.Tabs.IsEnabled) await Task.Delay(20);
                var saved = Library.Load();
                Require(w.Page.IsVisible && w.ImportStatus.Text.Contains("unchanged") && saved.Playlist!.SequenceEqual(l.Playlist) &&
                    l.Playlist[0] == first && l.Queued == files[2] && l.Running, "failed playlist commit");
                w.marked.Clear(); w.Back(w, new()); l.Files.Remove(missing); l.Playlist = null;
                l.Hearts.Add(first); l.Hearts.Add(files[1]); l.OnlyStars = true;
                w.Star(files[1]); Require(!l.Running && l.Queued == files[1], "favorites queue");
                l.OnlyStars = false; l.QueueNext(null);
                log.WriteLine("PASS failed playlist retained and shrinking favorites paused with queue intact");

                l.Style = 1; l.Glass = true; l.Animate = true; l.Fade = 700; w.Palette();
                var video = Path.GetFullPath("Tools/sample.mp4"); files.Add(video);
                await w.WarmNext(l, video); var player = l.ReadyVideo;
                var elapsed = Stopwatch.StartNew();
                Require(await w.Change("", video, automatic: true), "warm video");
                Require(player == null || ((VideoSurface)w.live!.Content).Player == player, "warm player transfer");
                log.WriteLine($"Video switch including fade {elapsed.ElapsedMilliseconds} ms, reused pre-opened decoder {player != null}");
                await w.WarmNext(l, first); elapsed.Restart();
                Require(await w.Change("", first, automatic: true), "warm photo");
                log.WriteLine($"Photo switch including fade {elapsed.ElapsedMilliseconds} ms");
                w.Width = 640; w.Height = 344; await Task.Delay(250);
                w.BodyScroll.ScrollToBottom(); await Task.Delay(150);
                Require(w.BodyScroll.VerticalOffset > 0 && w.Scroll.TranslatePoint(new Point(0, w.Scroll.ActualHeight), w).Y <= w.ActualHeight + 1, "collection inaccessible");
                Capture("compact-bottom");
                w.ShowRail(true); w.UpdateLayout(); Require(w.Sidebar.IsVisible, "compact controls"); Capture("compact-rail");
                w.ShowRail(false); w.Preferences(5); await Task.Delay(300); Capture("compact-settings");
                for (int i = 0; i < 6; i++)
                {
                    w.Preferences(i); w.UpdateLayout();
                    Require(w.Tabs.Children.OfType<Button>().All(b => b.ActualWidth > 0 && b.ActualHeight >= 28), "compact tab targets");
                    foreach (var border in w.Rows.Children.OfType<Border>())
                    {
                        if (border.Child is not DockPanel row || row.Children.Count < 3) continue;
                        var settings = (FrameworkElement)row.Children[0];
                        var copy = (FrameworkElement)row.Children[row.Children.Count - 1];
                        Require(copy.ActualWidth >= 100 && settings.TranslatePoint(new Point(settings.ActualWidth, 0), row).X <= row.ActualWidth + 1, $"compact setting clipped {i}: label={copy.ActualWidth}, controls={settings.ActualWidth}, row={row.ActualWidth}");
                    }
                }
                w.Back(w, new()); w.Width = 1240; w.Height = 854;
                var hearts = l.Hearts;
                for (int n = 1000; n <= 10000; n = n == 1000 ? 5000 : n + 5000)
                {
                    l.Files = Enumerable.Range(1, n).Select(j => "C:/photos/2026/Photo-" + j + ".jpg").ToList();
                    l.Hearts = l.Files.Where((_, i) => i % 2 == 0).ToList();
                    w.filter = 1; l.OnlyStars = true; l.Queued = l.Files[2];
                    var visible = new double[5]; var controls = new double[5];
                    for (int i = 0; i < 5; i++)
                    {
                        elapsed.Restart(); var rows = w.VisibleFiles(); visible[i] = elapsed.Elapsed.TotalMilliseconds;
                        Require(rows.Count == n / 2, "favorites filtering");
                        elapsed.Restart(); w.Controls(); controls[i] = elapsed.Elapsed.TotalMilliseconds;
                        await Task.Delay(20);
                    }
                    Array.Sort(visible); Array.Sort(controls);
                    log.WriteLine($"{n} files, median filter {visible[2]:F2} ms, controls {controls[2]:F2} ms");
                    Require(visible[2] < 100 && controls[2] < 100, "favorites latency");
                }
                w.filter = 0; l.Files = files; l.Hearts = hearts; l.OnlyStars = false; l.Queued = null;
                var config = Path.Combine(Library.Root, "library.json");
                l.Save(); File.Copy(config, config + ".bak", true);
                foreach (var invalid in new[] { "{\"Files\":null}", "{}", "{\"Files\":[],\"Remaining\":null}", "{\"Files\":[],\"Displays\":{\"1\":null}}", "{\"Files\":[],\"Scenes\":null}" })
                {
                    File.WriteAllText(config, invalid);
                    Require(Library.Load().Files.SequenceEqual(files), "invalid collections recovery");
                }
                File.WriteAllText(config, "{"); File.WriteAllText(config + ".bak", "null");
                Require(Library.Load().Files.Count == 4 && File.Exists(config + ".bak.damaged"), "invalid backup fallback");
                var empty = new Library { Volume = 25 }; Validate(empty); empty.Save();
                var restored = Library.Load(); Require(restored.Files.Count == 0 && restored.Volume == 25, "empty restore");
                log.WriteLine("PASS compact layout, favorites performance, settings recovery and empty library round-trip");
            }
            catch (Exception e) { log.WriteLine(e); Environment.ExitCode = 1; }
            finally { w.Quit(); }
        };
        app.Run(w);
    }
}
