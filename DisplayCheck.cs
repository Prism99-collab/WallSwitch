using System;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Threading.Tasks;
using System.IO;
using System.Runtime.InteropServices;

namespace WallSwitch;

public partial class MainWindow
{
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(nint layer, out uint color, out byte alpha, out uint flags);
    static void CheckDisplays()
    {
        testing = true;
        Library.Root = Path.Combine(Path.GetTempPath(), "WallSwitchTest-" + Guid.NewGuid());
        var app = new Application();
        var w = new MainWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        w.Loaded += async (_, _) =>
        {
            using var log = new StreamWriter("Tools/display-test.txt") { AutoFlush = true };
            try
            {
                await Task.Delay(300);
                var ids = w.connected.Keys.ToArray();
                if (ids.Length < 2) throw new Exception("Requires two displays.");
                string v = Path.Combine(AppContext.BaseDirectory, "Northern Drift.mp4");
                var a = w.lib.Displays[ids[0]]; var b = w.lib.Displays[ids[1]];
                a.Playlist = new() { w.lib.Files[0], v }; b.Playlist = new() { w.lib.Files[1], w.lib.Files[2] };
                w.lib.Fade = 350; w.lib.Glass = true; w.Palette();
                if (!await w.Change(ids[0], a.Playlist[0]) || !await w.Change(ids[1], b.Playlist[0])) throw new Exception(w.Status.Text);
                foreach (var id in ids.Take(2))
                {
                    var screen = w.connected[id]; var bounds = screen.Bounds;
                    var host = w.pins[screen.DeviceName];
                    if (!GetWindowRect(new WindowInteropHelper(host).Handle, out var r) || r.Left != bounds.Left || r.Top != bounds.Top || r.Right != bounds.Right || r.Bottom != bounds.Bottom) throw new Exception("Bounds mismatch");
                    log.WriteLine($"{screen.DeviceName}: {bounds} OK");
                }
                a.Running = true; a.Randomize = true; b.Running = false; a.Due = DateTime.UtcNow;
                w.Tick();
                for (int i = 0; i < 120 && a.Busy; i++) await Task.Delay(100);
                if (a.Current != v || b.Current != b.Playlist[0]) throw new Exception("First timer failed " + w.Status.Text);
                var player = ((VideoSurface)w.pins[w.connected[ids[0]].DeviceName].Content).Player;
                var before = player.Position;
                b.Running = true; b.Due = DateTime.UtcNow; w.Tick();
                for (int i = 0; i < 120 && b.Busy; i++) await Task.Delay(100);
                if (b.Current != b.Playlist[1] || a.Current != v || player.Position <= before) throw new Exception("Second timer interrupted the first");
                log.WriteLine("PASS both independent timers, continuing playback, native placement.");
                a.Running = b.Running = false;
                var photo = w.lib.Files[3];
                var old = w.pins.Values.ToArray();
                var previous = w.Backdrop.Source;
                int frames = 0;
                bool invalid = false;
                double last = 0;
                void Observe(object? sender, EventArgs args)
                {
                    if (!w.stagingGlass || w.IncomingGlass.Source == null) return;
                    if (frames == 0) previous = w.Backdrop.Source;
                    frames++;
                    if (w.Backdrop.Source != previous || w.Backdrop.Source == null || w.IncomingGlass.Opacity < last) { invalid = true; log.WriteLine("Glass discontinuity " + frames); }
                    if (old.Any(win => win.Content == null || !GetLayeredWindowAttributes((nint)win.Tag, out _, out byte alpha, out _) || alpha != 255)) { invalid = true; log.WriteLine("Cover lost " + frames); }
                    last = w.IncomingGlass.Opacity;
                }
                System.Windows.Media.CompositionTarget.Rendering += Observe;
                bool synced = await w.Change("", photo, syncAll: true);
                System.Windows.Media.CompositionTarget.Rendering -= Observe;
                if (!synced || invalid || frames < 2 || w.pins.Count != 0 || w.stillCover == null || w.Backdrop.Source == previous || old.Any(win => win.Content != null)) throw new Exception($"Handoff failed {frames} frames {invalid} {w.Status.Text}");
                log.WriteLine($"PASS {frames} render samples, outgoing covers opaque and Glass monotonic through sync.");
                var cover = w.stillCover;
                if (await w.Change("", Path.Combine(Library.Root, "missing.png"), syncAll: true) || w.stillCover != cover) throw new Exception("Discarded previous wallpaper");
                w.UndoChange(); while (w.restoring) await Task.Delay(25);
                if (w.pins.Count != 2 || a.Current != v || b.Current != b.Playlist[1]) throw new Exception("Undo");
                if (!await w.Change("", v, syncAll: true) || w.live == null || w.pins.Count != 0 || w.stillCover != null) throw new Exception("Shared video");
                log.WriteLine("PASS failure retention, undo independent state, synchronized video.");
            }
            catch (Exception ex) { log.WriteLine(ex); }
            finally { w.Quit(); }
        };
        app.Run(w);
    }
}
