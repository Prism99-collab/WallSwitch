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
    static bool OnDesktop(nint h) => h == FindWindow("Progman", null) || h == FindWindow("WorkerW", null);
    static bool Fullscreen(nint h)
    {
        if (h == 0 || OnDesktop(h) || !GetWindowRect(h, out var r)) return false;
        var screen = Forms.Screen.FromHandle(h).Bounds;
        return r.Left <= screen.Left && r.Right >= screen.Right && r.Top <= screen.Top && r.Bottom >= screen.Bottom;
    }
    nint LastPin() => layers.Count > 0 && pins[layers[^1]].Tag is nint h ? h : 0;
    void Unpin(string name)
    {
        if (pins.Remove(name, out var w)) w.Close();
        layers.Remove(name); lib.Pins.Remove(name);
    }
    void ClearPins(bool forget)
    {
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
            while ((busy || Sessions().Any(x => x.r.Busy)) && !exiting) await Task.Delay(250);
            if (generation != displayEvent || exiting) return;
            var layout = LayoutKey();
            if (layout == displayLayout) return;
            displayLayout = layout;
            ClearPins(false);
            Discover(); await RestoreSessions();
            Controls(); if (Page.IsVisible && PageTitle.Text == "Displays") Displays(this, new());
        });
    }
    static bool BatteryPower => Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Offline;
    void Tick()
    {
        if (!testing) { EvaluateRules(); WidgetTick(); CheckExplorer(); }
        var now = DateTime.UtcNow;
        bool hold = waitingForDesktop || lib.Battery && BatteryPower || lib.PauseFull && Fullscreen(GetForegroundWindow());
        var input = new InputInfo { Size = 8 };
        if (lib.Idle > 0 && GetLastInputInfo(ref input) && unchecked((uint)Environment.TickCount - input.Tick) < lib.Idle * 60000) hold = true;
        foreach (var (id, r) in Sessions().ToArray())
        {
            if (syncing || restoring || !r.Running || r.Busy) continue;
            if (hold || blocked) { r.Due += now - lastTick; continue; }
            if (id == "" && connected.Count > 0 && connected.Keys.All(k => lib.Displays[k].Independent)) { r.Due += now - lastTick; continue; }
            if (now >= r.Due) { _ = Advance(id); continue; }
            if ((r.Due - now).TotalSeconds <= 4 && r.Upcoming(r.Candidates(lib)) is string file && file != r.Warm) _ = WarmNext(r, file);
        }
        blocked = hold; lastTick = now; UpdateClock(); Playback();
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
            GetClassNameW(window, type, type.Capacity);
            if (type.ToString() is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            if (DwmGetWindowAttribute(window, 14, out var hidden, 4) == 0 && hidden != 0) return true;
            if (WindowFrame(window, 9, out var b, 16) == 0 && b.Right > b.Left && b.Bottom > b.Top) windows.Add(System.Drawing.Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom));
            return true;
        }, 0);
        return windows;
    }
    static bool Obscured(System.Drawing.Rectangle screen, List<System.Drawing.Rectangle> windows)
    {
        using var region = new System.Drawing.Region(screen);
        foreach (var bounds in windows) if (screen.IntersectsWith(bounds)) region.Exclude(bounds);
        using var matrix = new System.Drawing.Drawing2D.Matrix();
        return region.GetRegionScans(matrix).Length == 0;
    }
    void Playback()
    {
        var foreground = GetForegroundWindow();
        bool pause = lib.PauseBattery && BatteryPower || lib.PauseFull && Fullscreen(foreground);
        var windows = pins.Values.Append(live).OfType<Window>();
        bool covered = connected.Count > 0 && pins.Count == connected.Count;
        List<System.Drawing.Rectangle>? covers = null;
        bool audible = !lib.FocusAudio || OnDesktop(foreground);
        foreach (var win in windows)
        {
            if (win.Content is not VideoSurface surface || surface.Still != null) continue;
            var p = surface.Player;
            var name = pins.FirstOrDefault(x => x.Value == win).Key;
            var rotation = name == null ? lib : Effective(KeyFor(name));
            int volume = rotation.Sound < 0 ? lib.Volume : rotation.Sound;
            bool freeze = pause || covered && win == live;
            if (!freeze && lib.Covered && !testing && !OnDesktop(foreground))
            {
                covers ??= OpaqueWindows();
                freeze = connected.Values.Where(s => name == null ? !pins.ContainsKey(s.DeviceName) : s.DeviceName == name).All(s => Obscured(s.WorkingArea, covers));
            }
            bool mute = !audible || volume == 0 || freeze;
            if (p.IsMuted != mute) p.IsMuted = mute;
            if (p.Volume != volume / 100d) p.Volume = volume / 100d;
            if (!mute) audible = false;
            if (surface.Paused == freeze) continue;
            surface.Paused = freeze;
            if (freeze) p.Pause(); else p.Play();
        }
    }
}
