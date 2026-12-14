using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Input;
using System.Runtime.InteropServices;
using static WallSwitch.Library;
namespace WallSwitch;

public record Look(int Style, string? Buttons, string? Highlights, string Tint, int Blur, int TintAmount, int Transparency, string Font, int Radius, int Motion, bool Compact);
public partial class Library
{
    public int Style { get; set; } = -1;
    public int Radius { get; set; } = 8;
    public int Motion { get; set; } = 100;
    public string Font { get; set; } = "Manrope";
    public Dictionary<string, Look> Looks { get; set; } = new();
    public int Shortcut { get; set; }
    public int Language { get; set; }
    public bool FirstRun { get; set; } = true;
    public bool Logs { get; set; } = true;
}
public partial class MainWindow
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] static extern bool IsWindow(nint hwnd);
    readonly string[] shortcuts = { "Off", "Ctrl + Alt + W", "Ctrl + Alt + Space", "Ctrl + Shift + W" };
    Window? flyout;
    nint hotHandle;
    void BindQuick()
    {
        if (hotHandle == 0) return;
        UnregisterHotKey(hotHandle, 420);
        if (lib.Shortcut != 0 && !RegisterHotKey(hotHandle, 420, lib.Shortcut == 3 ? 0x4006u : 0x4003u, lib.Shortcut == 2 ? 32u : 87u)) { lib.Shortcut = 0; ImportStatus.Text = "Shortcut is already in use."; }
    }
    void Quick()
    {
        if (flyout != null) { flyout.Close(); return; }
        var root = new StackPanel { Margin = new Thickness(16) };
        var area = SystemParameters.WorkArea;
        var box = flyout = new Window
        {
            Title = "WallSwitch",
            Width = 384,
            SizeToContent = SizeToContent.Height,
            MaxHeight = area.Height,
            ShowInTaskbar = false,
            Topmost = !testing,
            ShowActivated = !testing,
            Left = -20000,
            Top = -20000,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            FontFamily = FontFamily,
            FontSize = 14,
            Background = PopupFill,
            Foreground = this.Foreground,
            Resources = new ResourceDictionary { MergedDictionaries = { Resources } },
            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        var image = new Image { Height = 150, Stretch = Stretch.UniformToFill };
        var title = Text("", 16, this.Foreground, true); title.Margin = new Thickness(0, 12, 0, 4);
        var details = Text("", 13, Muted);
        var targets = new[] { "" }.Concat(connected.Keys).ToArray();
        var pick = Btn(NameOf(targetId), () => { });
        pick.Click += (_, _) => Options(pick, targets.Select(NameOf).ToArray(), i => SelectTarget(targets[i]));
        var play = Btn("Pause", () => Toggle(this, new()));
        var heart = Btn("Favorite", () => { if (Effective(targetId).Current is string f) Star(f); });
        var sound = new Slider { Width = 200, Maximum = 100, Value = lib.Volume };
        sound.ValueChanged += (_, _) => { lib.Volume = (int)sound.Value; Playback(); };
        var profile = Btn("Profiles", () => { });
        profile.Click += (_, _) => { var names = lib.Scenes.Keys.ToArray(); if (names.Length == 0) { box.Close(); OpenWindow(); Profiles(); } else Options(profile, names, async i => await UseScene(lib.Scenes[names[i]])); };
        var top = Line(pick, profile, Btn("Open", () => { box.Close(); OpenWindow(); })); top.Margin = new Thickness(0, 0, 0, 12);
        root.Children.Add(top); root.Children.Add(image); root.Children.Add(title); root.Children.Add(details);
        var actions = Line(Btn("Previous", () => Previous(this, new())), play, Btn("Next", async () => await Advance()), heart);
        actions.Margin = new Thickness(0, 12, 0, 8); root.Children.Add(actions);
        root.Children.Add(Line(Text("Volume"), sound));
        var saver = new CheckBox { IsChecked = lib.PauseBattery }; saver.Click += (_, _) => { lib.PauseBattery = saver.IsChecked == true; Playback(); };
        root.Children.Add(Line(saver, Text("Pause on battery", 13, Muted)));
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        void RefreshQuick()
        {
            var r = Effective(targetId); pick.Content = NameOf(targetId); SmallImage(image, r.Current);
            title.Text = Path.GetFileNameWithoutExtension(r.Current) ?? "Windows desktop";
            play.Content = r.Running ? "Pause" : "Play"; heart.Content = lib.Hearts.Contains(r.Current ?? "") ? "Unstar" : "Favorite";
            details.Text = r.Running ? "Next in " + TimeSpan.FromSeconds(Math.Max(0, (int)(r.Due - DateTime.UtcNow).TotalSeconds)).ToString("c") : "Fixed wallpaper";
        }
        tick.Tick += (_, _) => RefreshQuick(); RefreshQuick(); tick.Start();
        box.Loaded += (_, _) => { if (testing) return; box.Left = area.Right - box.Width - 12; box.Top = area.Bottom - box.ActualHeight - 12; box.Activate(); };
        box.KeyDown += (_, e) => { if (e.Key == Key.Escape) box.Close(); };
        box.Deactivated += (_, _) => { if (box.IsVisible && !box.IsMouseOver) box.Close(); };
        box.Closed += (_, _) => { tick.Stop(); flyout = null; Save(); }; box.Show();
    }
    void InitRelease()
    {
        widgets.Items = lib.Widgets;
        peakTimer.Tick += (_, _) => { if (widgetsPaused) return; widgets.Peaks.Enqueue(sensors.Peak()); while (widgets.Peaks.Count > 32) widgets.Peaks.Dequeue(); RedrawWidgets(); };
        tray.ContextMenuStrip!.Items.Insert(0, new System.Windows.Forms.ToolStripMenuItem("Quick controls", null, (_, _) => Quick()));
        tray.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Middle) Quick(); };
        if (testing) return;
        SourceInitialized += (_, _) =>
        {
            hotHandle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hotHandle)?.AddHook((nint h, int m, nint wp, nint lp, ref bool handled) =>
            {
                if (m == 0x0312 && wp == 420) { handled = true; Quick(); }
                return 0;
            }); BindQuick();
        };
        if (lib.FirstRun && File.Exists(Path.Combine(Root, "library.json"))) lib.FirstRun = false;
    }
    void StartRelease()
    {
        if (testing) return;
        Microsoft.Win32.SystemEvents.SessionSwitch += SessionSwitch;
        StartUpdates();
        WatchFolder();
        if (lib.Widgets.Count > 0) ApplyWidgets();
        if (lib.Style == 4 && Effective(KeyFor(System.Windows.Forms.Screen.PrimaryScreen?.DeviceName ?? "")).Current is string file) WallpaperColor(file);
        if (lib.FirstRun && IsVisible)
        {
            lib.FirstRun = false; Save(); Tips(this, new()); PageTitle.Text = "Welcome to WallSwitch";
            Tabs.Children.Clear(); Tabs.Children.Add(Line(PrimaryAction("Explore wallpapers", () => Back(this, new())), Btn("Choose appearance", () => Preferences(5)), Btn("Set up displays", () => Displays(this, new()))));
        }
    }
    void StopRelease()
    {
        if (!testing) Microsoft.Win32.SystemEvents.SessionSwitch -= SessionSwitch;
        StopUpdates();
        if (hotHandle != 0) UnregisterHotKey(hotHandle, 420);
        watcher?.Dispose(); watcher = null; peakTimer.Stop(); if (!statsBusy) sensors.Dispose(); flyout?.Close(); proofRequest?.Cancel();
    }
    DateTime retryShell;
    async void CheckExplorer()
    {
        if (DateTime.UtcNow < retryShell || syncing || restoring || exiting || Sessions().Any(x => x.r.Busy)) return;
        if (waitingForDesktop)
        {
            if (DesktopReady) await RestoreSessions();
            return;
        }
        if (!pins.Values.Append(live).Append(stillCover).Any(w => w?.Tag is nint tag && !IsWindow(tag))) return;
        retryShell = DateTime.UtcNow.AddSeconds(10);
        if (FindWindow("Progman", null) != 0) await RestoreSessions();
    }
    void SystemOptions()
    {
        Choice("\uE765", "Quick controls", "Also available from the tray menu or middle click.", shortcuts, lib.Shortcut, i => { lib.Shortcut = i; BindQuick(); });
        Choice("\uE774", "Language", "Library navigation and primary actions.", new[] { "English", "Français", "العربية" }, lib.Language, i => { lib.Language = i; Translate(); });
        Switch("\uE72E", "Local diagnostic logging", "Playback times and errors stay on this PC. Disabling logging keeps previous logs.", lib.Logs, b => lib.Logs = b);
        Row("\uE8B7", "Library backup", "Includes file links, profiles, edits and preferences. Keep the original media separately.", Line(Btn("Export", Backup), Btn("Restore", RestoreBackup)));
        Row("\uE9D9", "Export diagnostics", "Version, display sizes, counts and memory. No filenames or location.", Btn("Export", Report));
        Row("\uE8B7", "Storage", File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag")) ? "Portable data folder" : "Local application data. For a portable copy, place portable.flag beside the executable before starting.", Btn("Open", () => Launch(Root)));
    }
    void Backup()
    {
        var d = new Microsoft.Win32.SaveFileDialog { Filter = "WallSwitch backup|*.json", FileName = "WallSwitch-" + DateTime.Now.ToString("yyyyMMdd") + ".json" };
        if (d.ShowDialog(this) != true) return;
        try { File.WriteAllText(d.FileName, JsonSerializer.Serialize(lib)); ImportStatus.Text = "Backup saved."; } catch (Exception ex) { ImportStatus.Text = ex.Message; }
    }
    bool replacing;
    void RestoreBackup()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "WallSwitch backup|*.json" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            if (Sessions().Any(x => x.r.Busy) || importing) throw new IOException("Wait until the current change finishes.");
            var raw = File.ReadAllText(d.FileName);
            var copy = Library.Deserialize(raw);
            Validate(copy);
            if (MessageBox.Show(this, $"Restore {copy.Files.Count} library entries and restart? A local backup will be saved. Weather and watched folders will be disabled.", "Restore backup", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            copy.Watch = null; copy.Forecast = false; copy.Automation = false; copy.FirstRun = false;
            lib.Save(); File.Copy(Path.Combine(Root, "library.json"), Path.Combine(Root, "before-restore-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".json"));
            copy.Save(); replacing = true;
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--restart " + Environment.ProcessId) { UseShellExecute = false }); Quit();
        }
        catch (Exception e) { replacing = false; ImportStatus.Text = e.Message; }
    }
    internal static void Validate(Library data)
    {
        static bool InvalidFile(string f) => string.IsNullOrWhiteSpace(f) || !Supported(f);
        static bool BadFiles(List<string>? files) => files == null || files.Any(InvalidFile);
        static void CheckColor(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 32 || value[0] != '#')
                throw new InvalidDataException("Invalid saved color.");
            Parse(value);
        }
        if (BadFiles(data.Files) || BadFiles(data.Hearts) || BadFiles(data.Recent) ||
            data.Displays == null || data.Pins == null || data.Scenes == null || data.Rules == null ||
            data.Widgets == null || data.Looks == null || data.Edits == null || data.Albums == null ||
            data.Bin == null || data.Plays == null || string.IsNullOrWhiteSpace(data.Font) ||
            data.Style is < -1 or > 4 || data.Language is < 0 or > 2 || data.Shortcut is < 0 or > 3 ||
            data.Volume is < 0 or > 100 || data.Albums.Values.Any(BadFiles) || data.Pins.Values.Any(InvalidFile) ||
            data.Bin.Any(b => b == null || InvalidFile(b.File)) || data.Edits.Values.Any(v => v == null) ||
            data.Widgets.Any(g => g == null || g.Kind is < 0 or > 8) ||
            data.Rules.Any(r => r == null || r.Profile == null || r.Condition == null || r.Trigger is < 0 or > 5 || r.Days is < 0 or > 2) ||
            data.Scenes.Values.Any(s => s?.Screens == null || !s.Screens.ContainsKey("") || s.Volume is < 0 or > 100))
            throw new InvalidDataException("Invalid library or settings.");
        var files = data.Files.ToHashSet();
        foreach (var r in data.Displays.Values.Append(data).Concat(data.Scenes.Values.SelectMany(x => x.Screens.Values)))
        {
            if (r == null || BadFiles(r.Remaining) || r.Playlist != null && BadFiles(r.Playlist) ||
                r.Queued != null && !files.Contains(r.Queued) || r.Transition is < 0 or > 6 ||
                r.Fit is < 0 or > 2 || r.VideoFit is < 0 or > 2 || r.Minutes is < 1 or > 1440 ||
                r.Current != null && InvalidFile(r.Current)) throw new InvalidDataException("Invalid display settings.");
            CheckColor(r.FadeColor);
        }
        void Colors(string tint, string? buttons, string? highlights)
        {
            CheckColor(tint);
            if (buttons != null) CheckColor(buttons);
            if (highlights != null) CheckColor(highlights);
        }
        Colors(data.Tint, data.Buttons, data.Highlights);
        foreach (var look in data.Looks.Values)
        {
            if (look == null || look.Style is < 0 or > 4 || string.IsNullOrWhiteSpace(look.Font)) throw new InvalidDataException("Invalid appearance preset.");
            Colors(look.Tint, look.Buttons, look.Highlights);
        }
        foreach (var widget in data.Widgets) CheckColor(widget.Color);
    }
    void Report()
    {
        var d = new Microsoft.Win32.SaveFileDialog { Filter = "JSON|*.json", FileName = "WallSwitch-diagnostics.json" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            using var p = Process.GetCurrentProcess();
            File.WriteAllText(d.FileName, JsonSerializer.Serialize(new { Version = p.MainModule?.FileVersionInfo.ProductVersion, MemoryMiB = p.WorkingSet64 / 1048576, Handles = p.HandleCount, Displays = connected.Values.Select(s => new { s.Bounds.Width, s.Bounds.Height, s.Primary }), Photos = lib.Files.Count(f => !Video(f)), Videos = lib.Files.Count(Video), FFmpeg = CompatibleVideo.Tool() != null, lib.Glass, lib.PauseFull }, new JsonSerializerOptions { WriteIndented = true }));
            ImportStatus.Text = "Report saved.";
        }
        catch (Exception e) { ImportStatus.Text = e.Message; }
    }
}
