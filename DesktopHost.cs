using System;
using System.IO;
using System.Threading;
using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows;

using System.Windows.Interop;
using System.Windows.Media;
using System.Threading.Tasks;

namespace WallSwitch;

internal static class DesktopHost
{
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetWallpaper();
        void GetMonitorDevicePathAt();
        void GetMonitorDevicePathCount();
        void GetMonitorRECT();
        void SetBackgroundColor();
        void GetBackgroundColor();
        void SetPosition(int position);
    }

    static readonly BlockingCollection<Action> work = new();
    static DesktopHost()
    {
        var thread = new Thread(() => { foreach (var job in work.GetConsumingEnumerable()) job(); }) { IsBackground = true, Name = "Desktop shell" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
    static Task Shell(Action job, CancellationToken token)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        work.Add(() => { try { token.ThrowIfCancellationRequested(); job(); done.TrySetResult(); } catch (Exception e) { done.TrySetException(e); } });
        return done.Task;
    }
    public static Task ApplyPhoto(string path, int fit, CancellationToken token) => Shell(() => Still(path, fit), token);
    static void Still(string path, int fit)
    {
        var desktop = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"))!)!;
        try { desktop.SetWallpaper(null, path); desktop.SetPosition(new[] { 4, 3, 2 }[fit]); }
        finally { Marshal.ReleaseComObject(desktop); }
    }

    [DllImport(U, CharSet = CharSet.Unicode, SetLastError = true)] static extern nint CreateWindowEx(int ex, string name, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint arg);
    [DllImport(U)] static extern bool DestroyWindow(nint h);
    [DllImport(U)] static extern bool IsWindowVisible(nint hwnd);
    const string U = "user32.dll";
    [DllImport(U, CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string cls, string? title = null);
    [DllImport(U)] static extern nint SendMessageTimeout(nint hwnd, uint msg, nint w, nint l, uint flags, uint timeout, out nint result);
    [DllImport(U)] static extern nint SetParent(nint child, nint parent);
    [DllImport(U)] static extern nint GetParent(nint child);
    [DllImport(U)] static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport(U)] static extern int SetWindowLongW(nint hwnd, int index, int value);
    [DllImport(U)] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport(U)] static extern bool GetClientRect(nint hwnd, out RectI r);
    [DllImport(U)] static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport(U)] static extern nint GetWindow(nint hwnd, uint cmd);
    [StructLayout(LayoutKind.Sequential)] struct RectI { public int X, Y, W, H; }

    public static async Task<Window> Play(string path, int fit, Action failed, nint testHost = 0, int fade = 0, System.Windows.Forms.Screen? target = null, nint behind = 0, CancellationToken token = default, BitmapImage? prepared = null, Func<VideoSurface, Task<Action<double>?>>? stage = null, bool normalized = false, Rotation? options = null, bool span = false, double speed = 1, WidgetState? widgets = null)
    {
        if (!normalized && Library.Video(path)) path = await CompatibleVideo.Prepare(path, token).WaitAsync(token);
        token.ThrowIfCancellationRequested();
        var surface = new VideoSurface(fit, testHost != 0 || target != null);
        surface.SourcePath = path; surface.Span = span; surface.Widgets = widgets;
        var video = surface.Player;
        var win = new Window
        {
            WindowStyle = WindowStyle.None,

            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Background = Brushes.Black,
            Width = 2,
            Height = 2,
            Left = -30000,
            Top = -30000,
            Content = surface,
            Focusable = false
        };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? fault = null; video.MediaFailed += (_, e) => { fault = e.ErrorException; if (!ready.TrySetException(e.ErrorException)) failed(); };
        video.MediaOpened += (_, _) => ready.TrySetResult();
        video.MediaEnded += (_, _) => { video.Position = TimeSpan.Zero; video.SpeedRatio = speed; if (!surface.Paused) video.Play(); };
        win.Closed += (_, _) => { video.Close(); surface.Still = null; win.Content = null; };
        try
        {
            win.Show();
            if (Library.Video(path))
            {
                video.Open(new Uri(path)); video.Play();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(12), token); video.SpeedRatio = speed;
                // Keep the previous wallpaper until playback actually starts.
                for (int i = 0; i < 50 && video.Position.TotalMilliseconds < 30; i++) await Task.Delay(60, token);
                if (video.Position.TotalMilliseconds < 30) throw new IOException("Video stalled before the first frame. Previous wallpaper kept.");
                if (video.NaturalVideoWidth == 0) throw new Exception("No video track available.");
            }
            else
            {
                surface.Still = prepared ?? await Task.Run(() => Library.Read(path, 0), token); surface.InvalidateVisual();
            }
            nint parent = testHost, after = 0;
            if (parent == 0)
            {
                nint prog = FindWindowEx(0, 0, "Progman");
                if (prog == 0) throw new Exception("Explorer desktop unavailable.");
                if (FindWindowEx(prog, 0, "WorkerW") == 0) await Shell(() =>
                {
                    SendMessageTimeout(prog, 0x052C, 13, 0, 2, 1000, out _);
                    SendMessageTimeout(prog, 0x052C, 13, 1, 2, 1000, out _);
                }, token);
                nint view = FindWindowEx(prog, 0, "SHELLDLL_DefView");
                // Raised desktops put both the icon view and background under Progman.
                if (view != 0 && FindWindowEx(prog, 0, "WorkerW") != 0) { parent = prog; after = view; }
                else for (nint w = GetWindow(prog, 0); w != 0; w = GetWindow(w, 2))
                {
                    if (FindWindowEx(w, 0, "SHELLDLL_DefView") == 0) continue;
                    parent = FindWindowEx(0, w, "WorkerW"); break;
                }
            }
            if (parent == 0 || !GetClientRect(parent, out var rect) || rect.W < 10 || rect.H < 10)
                throw new Exception("Live desktop unavailable. Restart Explorer and retry.");
            int x = 0, y = 0;
            if (target != null && testHost == 0)
            {
                var bounds = target.Bounds; var all = System.Windows.Forms.SystemInformation.VirtualScreen;
                x = bounds.Left - all.Left; y = bounds.Top - all.Top; rect.W = bounds.Width; rect.H = bounds.Height;
            }
            nint layer = 0;
            if (behind != 0 && GetParent(behind) == parent) after = behind;
            // WPF resets the extended style on its own HWND. Keep the layered
            // style on a native container between the icon view and WorkerW.

            {
                const int WS_EX_LAYERED = 0x80000;
                const uint childWithClipping = 0x46000000;
                layer = CreateWindowEx(WS_EX_LAYERED, "Static", "", childWithClipping, x, y, rect.W, rect.H, parent, 0, 0, 0);
                if (layer == 0) throw new System.ComponentModel.Win32Exception();
                win.Closed += (_, _) => DestroyWindow(layer);
                if (!SetLayeredWindowAttributes(layer, 0, 0, 2) || !SetWindowPos(layer, after, x, y, rect.W, rect.H, 0x50)
                   || GetParent(layer) != parent || (GetWindowLongW(layer, -20) & WS_EX_LAYERED) == 0)
                    throw new Exception("Windows could not display the video behind desktop icons.");
                parent = layer; after = 0; x = y = 0; win.Tag = layer;
            }
            nint h = new WindowInteropHelper(win).Handle;
            SetWindowLongW(h, -16, (GetWindowLongW(h, -16) & 0x7fffffff) | 0x40000000);
            SetParent(h, parent);
            if (GetParent(h) != parent || !SetWindowPos(h, after, x, y, rect.W, rect.H, 0x70))
                throw new Exception("Windows declined the live wallpaper.");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (GetParent(h) != parent || (testHost == 0 && !IsWindowVisible(h)))
                throw new Exception("The live wallpaper window is hidden.");
            surface.InvalidateVisual();
            await Rendered(token);
            if (fault != null) throw fault;
            var progress = stage == null ? null : await stage(surface);
            token.ThrowIfCancellationRequested();
            // Once the first pixels are exposed, finish the handoff before another request can retire it.
            int effect = options?.Transition ?? 0;
            if (effect == 6) effect = Random.Shared.Next(5);
            if (effect == 5) fade = 0;
            if (effect == 2 && options != null) surface.FadeBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(options.FadeColor));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                if (fault != null) throw fault;
                double t = fade <= 0 ? 1 : Math.Min(1, clock.Elapsed.TotalMilliseconds / fade);
                double mix = options?.Curve switch { 1 => t, 2 => 1 - Math.Pow(1 - t, 3), _ => t * t * (3 - 2 * t) };
                if (effect is > 0 and < 5) surface.Transition(effect, mix);
                if (!SetLayeredWindowAttributes(layer, 0, (byte)Math.Round(255 * mix), 2))
                    throw new Exception("Desktop changed during transition.");
                progress?.Invoke(mix);
                if (t >= 1) break;
                await Task.Delay(14);
            }
            return win;
        }
        catch { win.Close(); throw; }
    }

    internal static async Task Rendered(CancellationToken token)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TimeSpan? first = null;
        void Frame(object? sender, EventArgs args)
        {
            var now = ((RenderingEventArgs)args).RenderingTime;
            first ??= now;
            if (now > first) ready.TrySetResult();
        }
        CompositionTarget.Rendering += Frame;
        try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(3), token); }
        finally { CompositionTarget.Rendering -= Frame; }
    }
}
