using System;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using static WallSwitch.Library;
namespace WallSwitch;

public partial class MainWindow
{
    static void Stress()
    {
        testing = true;
        Root = Path.Combine(Path.GetTempPath(), "WallSwitchTest-" + Guid.NewGuid());
        var app = new Application();
        var w = new MainWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        w.Loaded += async (_, _) =>
        {
            using var log = new StreamWriter("Tools/stress.txt") { AutoFlush = true };
            try
            {
                static void Require(bool ok, string why) { if (!ok) throw new Exception(why); }
                await Task.Delay(650);
                var keys = w.connected.Keys.ToArray();
                Require(keys.Length >= 2, "Connect two screens for integration test");
                var lib = w.lib;
                var video = Path.GetFullPath("Tools/sample.mp4");
                var clip = Path.Combine(AppContext.BaseDirectory, "Northern Drift.mp4");
                lib.Files.AddRange(new[] { video, clip });
                lib.Fade = 65; lib.Glass = true; w.Palette();
                w.isolatedHost = new WindowInteropHelper(w).Handle;
                var a = lib.Displays[keys[0]]; var b = lib.Displays[keys[1]];
                var still = lib.Files[0];
                a.Playlist = new() { video, still }; a.Minutes = 2; a.VideoFit = 0;
                b.Playlist = new() { clip, video }; b.Minutes = 3; b.Randomize = true; b.Countdown = false;
                Require(await w.Change(keys[0], video), "first display");
                Require(await w.Change(keys[1], clip), "second display");
                a.Running = b.Running = true;
                var before = b.Due; w.SelectTarget(keys[0]); await w.Advance();
                Require(a.Current == still && b.Current == clip && b.Due == before, "isolation");
                w.Toggle(w, new()); Require(!a.Running && b.Running, "pause");
                w.SelectTarget(keys[1]); Require(!w.ClockBox.IsVisible, "countdown isolation");
                await w.Advance(); Require(b.Current == video && a.Current == still, "independent shuffle");
                var queueItem = lib.Files[2];
                w.SetNext(b, queueItem);
                Require(w.DismissNext.IsVisible && b.Queued == queueItem && a.Queued == null && Load().Displays[keys[1]].Queued == queueItem, "display queue persistence");
                await w.Advance();
                Require(b.Current == queueItem && b.Queued == null && a.Current == still, "one-shot item isolation");
                await w.Advance();
                Require(b.Current == clip, "shuffle continuity after one-off");
                await w.Advance();
                Require(b.Current == video, "back to playlist");
                w.Save(); var copy = Load();
                Require(copy.Displays[keys[0]].Minutes == 2 && copy.Displays[keys[1]].Current == video && copy.Displays[keys[1]].Playlist!.Count == 2, "persistence");
                var screen = w.connected[keys[1]];
                w.connected.Remove(keys[1]); w.SelectTarget(""); w.Unpin(screen.DeviceName);
                w.Discover(); Require(w.Effective(keys[1]) == b, "rediscovery");
                await w.RestoreSessions(); Require(w.pins.Count == 2, "restore display layers");
                var stale = w.Change(keys[0], clip);
                var fresh = w.Change(keys[0], video);
                Require(await fresh && !await stale && a.Current == video, "superseding transition");
                if (w.spareHost != null)
                {
                    w.trimAfter = Environment.TickCount64;
                    w.Tick();
                    Require(w.trimAfter == 0 && w.spareHost.Content == null, "inactive host trim");
                }
                Require(w.Backdrop.Source != null, "Glass render");
                log.WriteLine("PASS queued playback, isolation, independent advance, pause, persisted playlist, simulated reconnect, cancellation, Glass.");
                var saved = w.CaptureScene();
                w.SelectTarget(keys[0]);
                a.Randomize = false;
                w.EditPlaylist(w, new());
                var save = (System.Windows.Controls.Button)w.Tabs.Children[w.Tabs.Children.Count - 1];
                save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                while (a.Busy) await Task.Delay(30);
                Require(!a.Randomize && a.Running && a.Current == a.Playlist![0] && b.Current == video, "ordered playlist save");
                log.WriteLine("PASS ordered playlist editor and independent save.");
                Require(await w.Change("", video, syncAll: true), "shared");
                w.SelectTarget(keys[0]);
                w.SetNext(lib, still);
                await w.Advance();
                Require(lib.Current == still && lib.Queued == null && !a.Independent && !b.Independent, "synced next stays synced");
                Require(await w.UseScene(saved) && w.pins.Count == 2, "restore saved profile");
                w.EndLive();
                w.SelectTarget(keys[0]); lib.Compact = true;
                // Repeat paths only in this throwaway view to stress row recycling.
                w.shownFiles = Environment.GetCommandLineArgs().Contains("--unique-paths")
                    ? Enumerable.Range(0, 1000).Select(i => Path.GetFullPath($"photos/p{i}.jpg")).ToList()
                    : Enumerable.Range(0, 1000).Select(i => lib.Files[i % lib.Files.Count]).ToList();
                w.ResizeCards(null, null);
                double maxGap = 0; int stalls = 0, step = 0;
                var gaps = new System.Collections.Generic.List<long>();
                var handles = new System.Collections.Generic.HashSet<nint>();
                var clock = Stopwatch.StartNew(); long previous = clock.ElapsedMilliseconds;
                var pulse = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
                pulse.Tick += (_, _) =>
                {
                    long t = clock.ElapsedMilliseconds; long gap = t - previous; previous = t;
                    gaps.Add(gap);
                    maxGap = Math.Max(maxGap, gap); if (gap > 100) stalls++;
                    w.Scroll.ScrollToVerticalOffset((step++ * 37) % Math.Max(1, w.Scroll.ScrollableHeight));
                };
                var process = Process.GetCurrentProcess();
                // A DispatcherTimer gap includes scheduling jitter and rendering.
                // Measure queued input latency separately from a background task.
                using var stop = new System.Threading.CancellationTokenSource();
                var latency = new System.Collections.Generic.List<double>();
                var sampler = Task.Run(async () =>
                {
                    while (!stop.IsCancellationRequested && !w.Dispatcher.HasShutdownStarted)
                    {
                        await Task.Delay(32);
                        var posted = Stopwatch.GetTimestamp();
                        await w.Dispatcher.InvokeAsync(() => latency.Add(Stopwatch.GetElapsedTime(posted).TotalMilliseconds),
                            DispatcherPriority.Input);
                    }
                });
                pulse.Start();
                for (int i = 1; i <= 100; i++)
                {
                    string f = (i % 4) switch { 0 => video, 1 => still, 2 => video, _ => clip };
                    Require(await w.Change(keys[0], f), "transition " + i + " " + w.Status.Text);
                    Require(w.pins.Count == 2, "host count");
                    var currentHost = w.pins[w.connected[keys[0]].DeviceName];
                    handles.Add((nint)currentHost.Tag);
                    Require(currentHost.ActualWidth > 500 && currentHost.Content is VideoSurface current &&
                        (current.Still != null || current.Player.NaturalVideoWidth > 0), "reused window size or media");
                    Require(w.spareHost?.Content == null, "spare retained media");
                    if (i % 10 == 0)
                    {
                        process.Refresh(); log.WriteLine($"{i} switches: {process.WorkingSet64 / 1048576} MiB, {process.HandleCount} handles, {w.Cards.Children.Count} materialized cards, {stalls} gaps >100ms, max {maxGap}ms");
                    }
                }
                pulse.Stop();
                stop.Cancel(); await sampler;
                latency.Sort();
                Require(latency.Count > 100, "input sampler did not run");
                log.WriteLine($"Input dispatch: {latency.Count} samples, p95 {latency[latency.Count*95/100]:F1}ms, p99 {latency[latency.Count*99/100]:F1}ms, max {latency[^1]:F1}ms, {latency.Count(t => t > 100)} over 100ms.");
                gaps.Sort();
                Require(gaps.Count > 100 && handles.Count == 2, "insufficient scroll samples or window recycling failed");
                log.WriteLine($"Scroll timer: median {gaps[step/2]}ms, p95 {gaps[step*95/100]}ms, p99 {gaps[step*99/100]}ms, max {maxGap}ms. Reused {handles.Count} display hosts.");
                w.ClearPins(true);
                await Task.Delay(1200); process.Refresh();
                Require(w.pins.Count == 0 && w.layers.Count == 0 && w.Cards.Children.Count < 60, "cleanup");
                log.WriteLine($"PASS 100 transitions, {step} scroll samples. After cleanup: {process.WorkingSet64 / 1048576} MiB, {process.HandleCount} handles.");
            }
            catch (Exception ex) { log.WriteLine(ex); }
            finally { w.Quit(); }
        };
        app.Run(w);
    }
}
