using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using System.Windows.Interop;

namespace WallSwitch;

public partial class MainWindow
{
    static int Brightness(Visual visual)
    {
        var sample = new RenderTargetBitmap(96, 54, 96, 96, PixelFormats.Pbgra32);
        var d = new DrawingVisual();
        using (var dc = d.RenderOpen()) dc.DrawRectangle(new VisualBrush(visual), null, new Rect(0, 0, 96, 54));
        sample.Render(d);
        var bytes = new byte[96 * 54 * 4]; sample.CopyPixels(bytes, 96 * 4, 0);
        int sum = 0; for (int i = 0; i < bytes.Length; i += 4) sum += bytes[i] + bytes[i + 1] + bytes[i + 2];
        return sum / (96 * 54 * 3);
    }
    static void CheckClips(string[] files)
    {
        testing = true;
        Library.Root = Path.Combine(Path.GetTempPath(), "WallSwitch-ClipChecks");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var owner = new Window { ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000, Width = 720, Height = 450, WindowStartupLocation = WindowStartupLocation.Manual };
        owner.Loaded += async (_, _) =>
        {
            using var log = new StreamWriter("Tools/clips.txt") { AutoFlush = true };
            foreach (string file in files)
            {
                Window? host = null;
                try
                {
                    var thumb = await Library.Thumb(file);
                    var playable = await Workshop.Render(file, new(), 0, true, default);
                    host = await DesktopHost.Play(playable, 1, () => log.WriteLine("failure"), new WindowInteropHelper(owner).Handle);
                    var surface = (VideoSurface)host.Content;
                    await Task.Delay(650);
                    var position = surface.Player.Position;
                    int first = Brightness(surface);
                    await Task.Delay(500);
                    int second = Brightness(surface);
                    var player = surface.Player;
                    if (player.NaturalVideoWidth <= 0 || player.NaturalVideoHeight <= 0 || player.Position == position)
                        throw new IOException("Playback did not advance.");
                    log.WriteLine($"{Path.GetFileName(file)} {player.NaturalVideoWidth}x{player.NaturalVideoHeight} thumbnail={thumb?.PixelWidth} time={player.Position} RGB={first},{second}");
                }
                catch (Exception e) { log.WriteLine(e.Message); }
                finally { host?.Close(); }
            }
            app.Shutdown();
        };
        app.Run(owner);
    }
}
