using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;
namespace WallSwitch;

public partial class MainWindow
{
    readonly Dictionary<string, Window> pins = new();
    readonly List<string> layers = new();
    bool blocked;
    DateTime lastTick = DateTime.UtcNow;
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out Bounds r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindow(string name, string? title);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref InputInfo info);
    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct InputInfo { public uint Size, Tick; }
    static bool OnDesktop(nint h)
    {
        if (h == 0) return false;
        var type = new System.Text.StringBuilder(32);
        return GetClassNameW(h, type, type.Capacity) > 0 && type.ToString() is "Progman" or "WorkerW";
    }
    static bool Fullscreen(nint h)
    {
        if (h == 0 || OnDesktop(h) || !GetWindowRect(h, out var r)) return false;
        var screen = Forms.Screen.FromHandle(h).Bounds;
        return r.Left <= screen.Left && r.Right >= screen.Right && r.Top <= screen.Top && r.Bottom >= screen.Bottom;
    }
    nint LastPin() => DesktopHost.Lowest(pins.Values.Select(w => (nint)w.Tag).ToHashSet());
    Window? spareHost;
    long trimAfter;
    Window? TakeSpare()
    {
        var spare = spareHost;
        spareHost = null;
        return spare;
    }
    void Retire(Window? host, bool reuse)
    {
        if (host == null) return;
        if (reuse && spareHost == null && DesktopHost.Park(host))
        {
            spareHost = host;
            trimAfter = Environment.TickCount64 + 2500;
        }
        else host.Close();
    }
    void Unpin(string name, bool reuse = false)
    {
        if (pins.Remove(name, out var w)) Retire(w, reuse);
        layers.Remove(name); lib.Pins.Remove(name);
    }
    void ClearPins(bool forget)
    {
        TakeSpare()?.Close();
        foreach (var w in pins.Values) w.Close();
        layers.Clear(); pins.Clear(); if (forget) { lib.Pins.Clear(); foreach (var r in lib.Displays.Values) { r.Independent = false; r.Running = false; } }
    }
    static string LayoutKey() => string.Join("|", Forms.Screen.AllScreens.OrderBy(s => s.DeviceName).Select(s => $"{Identity(s)}:{s.DeviceName}:{s.Bounds}:{s.Primary}"));
    string displayLayout = LayoutKey();
    int displayEvent;
    void ChangedDisplays(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(async () =>
        {
            if (exiting || LayoutKey() == displayLayout) return;
            int generation = ++displayEvent;
            await Task.Delay(900);
            while ((busy || restoring || Sessions().Any(x => x.r.Busy)) && !exiting) await Task.Delay(250);
            if (generation != displayEvent || exiting) return;
            var layout = LayoutKey();
            if (layout == displayLayout) return;
            displayLayout = layout;
            lib.ClearWarm();
            foreach (var display in lib.Displays.Values) display.ClearWarm();
            ClearPins(false);
            Discover(); await RestoreSessions();
            Controls(); if (Page.IsVisible && PageTitle.Text == "Displays") Displays(this, new());
        });
    }
    static bool BatteryPower => Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Offline;
    void Tick()
    {
        if (spareHost != null && trimAfter != 0 && Environment.TickCount64 >= trimAfter)
        {
            DesktopHost.Trim(spareHost);
            trimAfter = 0;
        }
        if (!testing) { EvaluateRules(); CheckExplorer(); }
        var now = DateTime.UtcNow;
        bool hold = waitingForDesktop || sessionLocked || lib.Battery && BatteryPower || lib.PauseFull && Fullscreen(GetForegroundWindow());
        var input = new InputInfo { Size = 8 };
        if (lib.Idle > 0 && GetLastInputInfo(ref input) && unchecked((uint)Environment.TickCount - input.Tick) < lib.Idle * 60000) hold = true;
        foreach (var (id, r) in Sessions().ToArray())
        {
            if (syncing || restoring || !r.Running || r.Busy) continue;
            if (hold || blocked) { r.ClearWarm(); r.Due += now - lastTick; continue; }
            if (id == "" && connected.Count > 0 && connected.Keys.All(k => lib.Displays[k].Independent)) { r.Due += now - lastTick; continue; }
            if (now >= r.Due) { _ = Advance(id); continue; }
            if ((r.Due - now).TotalSeconds <= 4 && r.Upcoming(r.Candidates(lib)) is string file && file != r.Warm) _ = WarmNext(r, file);
        }
        blocked = hold; lastTick = now; UpdateClock(); Playback();
        if (!testing && !widgetsPaused) WidgetTick();
        if (DisplayCount.Text != Forms.Screen.AllScreens.Length.ToString()) DisplayCount.Text = Forms.Screen.AllScreens.Length.ToString();
    }
    delegate bool Visit(nint window, nint state);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit, nint state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint window, System.Text.StringBuilder name, int length);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint window, uint attr, out int value, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int WindowFrame(nint window, uint attr, out Bounds value, int size);
    static List<System.Drawing.Rectangle> OpaqueWindows()
    {
        var windows = new List<System.Drawing.Rectangle>();
        var type = new System.Text.StringBuilder(128);
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window) || (GetWindowLongW(window, -20) & 0x80020) != 0) return true;
            if (GetClassNameW(window, type, type.Capacity) == 0) return true;
            if (type.ToString() is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            if (DwmGetWindowAttribute(window, 14, out var hidden, 4) == 0 && hidden != 0) return true;
            if (WindowFrame(window, 9, out var b, 16) == 0 && b.Right > b.Left && b.Bottom > b.Top) windows.Add(System.Drawing.Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom));
            return true;
        }, 0);
        return windows;
    }
    static bool Obscured(System.Drawing.Rectangle screen, List<System.Drawing.Rectangle> windows)
    {
        if (windows.Any(w => w.Contains(screen))) return true;
        using var region = new System.Drawing.Region(screen);
        foreach (var bounds in windows) if (screen.IntersectsWith(bounds)) region.Exclude(bounds);
        using var matrix = new System.Drawing.Drawing2D.Matrix();
        return region.GetRegionScans(matrix).Length == 0;
    }
    bool sessionLocked, checkingCoverage, widgetsPaused;
    long nextVisibilityCheck;
    HashSet<string> obscured = new();
    void SessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs args)
    {
        if (args.Reason is not (Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.SessionUnlock)) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (exiting) return;
            sessionLocked = args.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock;
            if (sessionLocked) foreach (var (_, r) in Sessions()) r.ClearWarm();
            Playback();
        });
    }
    async void RefreshCoverage()
    {
        // Window enumeration and DWM calls can stall behind other applications.
        // Only copy the display geometry on the UI thread. Never queue a backlog.
        if (checkingCoverage || Environment.TickCount64 < nextVisibilityCheck) return;
        checkingCoverage = true;
        var layout = displayLayout;
        var screens = connected.Values.Select(s => (s.DeviceName, s.WorkingArea)).ToArray();
        try
        {
            var result = await Task.Run(() =>
            {
                var windows = OpaqueWindows();
                return screens.Where(s => Obscured(s.WorkingArea, windows)).Select(s => s.DeviceName).ToHashSet();
            });
            if (exiting || layout != displayLayout) return;
            if (!result.SetEquals(obscured))
            {
                obscured = result;
                Playback();
            }
        }
        catch (Exception error) { Log("Display coverage", error.Message); }
        finally { nextVisibilityCheck = Environment.TickCount64 + 500; checkingCoverage = false; }
    }
    void Playback()
    {
        if (exiting) return;
        var foreground = GetForegroundWindow();
        bool pause = sessionLocked || lib.PauseBattery && BatteryPower || lib.PauseFull && Fullscreen(foreground);
        var windows = pins.Values.Append(live).OfType<Window>().ToArray();
        bool covered = connected.Count > 0 && pins.Count == connected.Count;
        bool desktop = OnDesktop(foreground);
        bool check = !pause && lib.Covered && !testing && !desktop;
        if (check && (lib.Widgets.Count != 0 || windows.Any(w => w.Content is VideoSurface { Still: null })))
            RefreshCoverage();
        bool pausedBefore = widgetsPaused;
        widgetsPaused = pause || check && connected.Count > 0 && connected.Values.All(s => obscured.Contains(s.DeviceName));
        if (pausedBefore && !widgetsPaused && lib.Widgets.Count > 0) RedrawWidgets();
        bool audible = !lib.FocusAudio || desktop;
        foreach (var win in windows)
        {
            if (win.Content is not VideoSurface surface || surface.Still != null) continue;
            var p = surface.Player;
            var name = pins.FirstOrDefault(x => x.Value == win).Key;
            var rotation = name == null ? lib : Effective(KeyFor(name));
            int volume = rotation.Sound < 0 ? lib.Volume : rotation.Sound;
            bool freeze = pause || covered && win == live;
            if (!freeze && check)
                freeze = name != null ? obscured.Contains(name) :
                    connected.Values.All(s => pins.ContainsKey(s.DeviceName) || obscured.Contains(s.DeviceName));
            bool mute = !audible || volume == 0 || freeze;
            if (p.IsMuted != mute) p.IsMuted = mute;
            if (p.Volume != volume / 100d) p.Volume = volume / 100d;
            if (!mute) audible = false;
            if (surface.Paused == freeze) continue;
            surface.Paused = freeze;
            if (freeze) p.Pause(); else p.Play();
        }
        UpdateGlassMotion();
    }
}
