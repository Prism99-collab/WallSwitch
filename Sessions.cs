using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using static WallSwitch.Library;

namespace WallSwitch;

public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Label;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string name, int index, ref Device device, int flags);
    static string Identity(Forms.Screen screen)
    {
        var d = new Device { Size = Marshal.SizeOf<Device>() };
        return EnumDisplayDevices(screen.DeviceName, 0, ref d, 1) && !string.IsNullOrEmpty(d.Id) ? d.Id : screen.DeviceName;
    }
    Dictionary<string, Forms.Screen> connected = new();
    string targetId = "";
    // Playback follows the group until this screen is explicitly customized.
    string? draftDisplay;
    bool FollowsGroup => targetId != "" && !Active.Independent && targetId != draftDisplay;
    Rotation PanelSession => FollowsGroup ? lib : Active;
    void Customize()
    {
        if (!FollowsGroup || Active.Busy) return;
        Active.Restore(lib.Copy(), false);
        draftDisplay = targetId;
        Controls();
        Say("Choose a wallpaper or start rotation to make " + NameOf(targetId) + " independent.");
    }
    void CustomizeClick(object sender, RoutedEventArgs e) => Customize();
    Rotation Active => targetId == "" ? lib : lib.Displays[targetId];
    Rotation Effective(string id) => lib.Displays.TryGetValue(id, out var r) && r.Independent ? r : lib;
    string NameOf(string id) => id == "" ? "All displays" : connected.TryGetValue(id, out var s) ? "Display " + MonitorNumber(s) : "Disconnected";
    string KeyFor(string device) => connected.FirstOrDefault(x => x.Value.DeviceName == device).Key ?? "";
    IEnumerable<(string id, Rotation r)> Sessions()
    {
        yield return ("", lib);
        foreach (var id in connected.Keys) if (lib.Displays[id].Independent) yield return (id, lib.Displays[id]);
    }
    void Discover()
    {
        connected.Clear();
        foreach (var screen in Forms.Screen.AllScreens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top))
        {
            string id = Identity(screen); if (connected.ContainsKey(id)) id = screen.DeviceName;
            connected[id] = screen;
            if (!lib.Displays.ContainsKey(id)) lib.Displays[id] = lib.Copy();
            var r = lib.Displays[id];
            if (lib.Pins.Remove(screen.DeviceName, out var old)) { r.Current = old; r.Independent = true; r.Running = false; }
            r.Minutes = Math.Clamp(r.Minutes, 1, 1440); r.Fit = Math.Clamp(r.Fit, 0, 2); r.VideoFit = Math.Clamp(r.VideoFit, 0, 2);
        }
        if (!connected.ContainsKey(targetId)) targetId = "";
        TargetStrip.Children.Clear();
        foreach (var id in connected.Keys.Prepend(""))
        {
            var b = Btn(NameOf(id), () => SelectTarget(id)); b.Tag = id; b.Height = 36; b.FontSize = 13; b.Padding = new Thickness(12, 4, 12, 4); b.Margin = new Thickness(0, 0, 4, 0);
            b.AllowDrop = true;
            b.Drop += async (_, e) =>
            {
                if (e.Data.GetData("WallSwitch.Card") is not string item) return;
                e.Handled = true;
                if (id == "") await Change("", item, syncAll: true); else if (connected.TryGetValue(id, out var display)) await Assign(display.DeviceName, item);
            };
            TargetStrip.Children.Add(b);
        }
        foreach (var (_, r) in Sessions()) if (r.Due == default) r.Reset();
    }
    void SelectTarget(string id)
    {
        if (id != "" && !connected.ContainsKey(id)) return;
        if (id != targetId) draftDisplay = null;
        targetId = id;
        if (FollowsGroup && !Active.Busy) Active.Restore(lib.Copy(), false);
        Movie.Stretch = Stretches[Active.VideoFit]; Poster.Stretch = Stretches[Video(selected) ? Active.VideoFit : Active.Fit];
        Controls(); Reveal(PlayerPanel);
    }
    async void Identify(object s, RoutedEventArgs e)
    {
        var tags = new List<Window>();
        foreach (var screen in connected.Values)
        {
            var t = Text(MonitorNumber(screen), 68, Accent, true); t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Foreground = Accent;
            var win = new Window { Width = 146, Height = 126, Topmost = true, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Content = t, Background = PopupFill, Left = -20000, Top = -20000 };
            win.Show(); tags.Add(win); var p = screen.Bounds;
            Place(new WindowInteropHelper(win).Handle, 0, p.Left + 52, p.Top + 52, 0, 0, 0x15);
        }
        await Task.Delay(1800); foreach (var win in tags) win.Close();
    }
    [DllImport("user32", EntryPoint = "SetWindowPos")] static extern bool Place(nint h, nint a, int x, int y, int w, int height, int flags);
    bool waitingForDesktop;
    bool DesktopReady => isolatedHost != 0 ? IsWindow(isolatedHost) :
        connected.Count != 0 && FindWindow("Progman", null) != 0;

    async Task RestoreSessions()
    {
        bool shared = (lib.ResumeLive || stillCover != null || NeedsLayer) && lib.Current != null && lib.Files.Contains(lib.Current);
        // A normal synchronized photo is already managed by Windows. Only
        // app-owned layers need an Explorer host and connected displays.
        if ((shared || Sessions().Any(s => s.id != "" && s.r.Current != null)) && !DesktopReady)
        {
            if (!waitingForDesktop) Log("Startup", "Waiting for the Explorer desktop");
            waitingForDesktop = true;
            return;
        }
        waitingForDesktop = false;
        if (shared && lib.Current is string file) await Change("", file, false);
        foreach (var (id, r) in Sessions().ToList()) if (id != "" && r.Current != null) await Change(id, r.Current, false);
    }
    void SyncDisplay(string id)
    {
        if (restoring || !connected.TryGetValue(id, out var screen)) return;
        var r = lib.Displays[id]; r.Change?.Cancel(); r.ClearWarm(); r.Independent = false; r.Running = false; Unpin(screen.DeviceName);
        if (draftDisplay == id) draftDisplay = null;
        lib.Displays[id] = lib.Copy(); lib.Displays[id].Reset(); Controls(); SyncPreview(); UpdateGlass(); Save();
    }
    async Task Pin(string name, string file)
    {
        var key = KeyFor(name); if (key == "") return;
        if (await Change(key, file)) { var r = lib.Displays[key]; r.Running = false; r.Left = default; Controls(); Save(); }
    }
    nint isolatedHost;
    Window? stillCover;
    bool syncing, restoring;
    int syncSerial;

    async Task<DesktopHost.Pending> PrepareLayer(string id, string file, Rotation options, bool span, nint behind, CancellationToken ct)
    {
        var screen = id == "" ? null : connected[id];
        var path = Resolve(file);
        if (!await Task.Run(() => File.Exists(path), ct)) throw new FileNotFoundException("Source file missing.");
        int fade = lib.Animate && SystemParameters.ClientAreaAnimation ? Math.Clamp(options.Duration < 0 ? lib.Fade : options.Duration, 0, 3000) : 0;
        bool video = Video(file);
        var edit = lib.Edits.GetValueOrDefault(file) ?? new Grade();
        if (edit != new Grade() || options.Fps > 0 || video && Path.GetExtension(path).ToLowerInvariant() is ".webm" or ".gif" or ".mkv")
            Say("Preparing " + Path.GetFileName(file) + "…");
        path = await Workshop.Render(path, edit, options.Fps, lib.Hardware, ct);
        if (!video && screen == null && Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".bmp" or ".png"))
            path = await Task.Run(() => Export(path), ct);
        Window? player = null;
        void Failed()
        {
            if (player == null || exiting) return;
            if (screen == null && live == player) EndLive();
            else if (screen != null && pins.GetValueOrDefault(screen.DeviceName) == player) Unpin(screen.DeviceName);
            else return;
            var session = id == "" ? lib : lib.Displays[id];
            session.Current = null;
            Log("Playback error", "Decoder stopped on " + NameOf(id)); Controls(); Save(); Say("Video playback failed on " + NameOf(id));
        }
        var prepared = edit == new Grade() && options.Warm == file ? options.Ready : null;
        if (!video) prepared ??= await Task.Run(() => Read(path, 0), ct);
        async Task<DesktopHost.Pending> Open()
        {
            ct.ThrowIfCancellationRequested();
            MediaPlayer? warm = null;
            if (video && options.Warm == file && options.ReadyVideo?.Source == new Uri(path))
            {
                warm = options.ReadyVideo;
                options.ReadyVideo = null;
            }
            Task<DesktopHost.Pending> Prepare(MediaPlayer? decoder) =>
                DesktopHost.Prepare(path, video ? options.VideoFit : options.Fit, Failed, isolatedHost,
                    fade, screen, behind, ct, prepared, normalized: true, options: options, span: screen == null && span,
                    speed: Math.Clamp(edit.Speed, .25, 2), widgets: widgets, takeSpare: TakeSpare, warm: decoder);
            DesktopHost.Pending host;
            try { host = await Prepare(warm); }
            catch (Exception ex) when (warm != null && !ct.IsCancellationRequested)
            {
                Log("Preload", ex.Message);
                host = await Prepare(null);
            }
            player = host.Host;
            return host;
        }
        try { return await Open(); }
        catch (Exception ex) when (video && !ct.IsCancellationRequested && path == Resolve(file))
        {
            Log("Video fallback", ex.Message);
            path = await Workshop.Render(path, edit, options.Fps, false, ct, force: true);
            return await Open();
        }
    }
    void InstallLayer(string id, DesktopHost.Pending pending, int fit)
    {
        var path = pending.Path;
        if (id != "")
        {
            var device = connected[id].DeviceName;
            Unpin(device, reuse: true);
            pins[device] = pending.Take(); layers.Insert(0, device);
            lib.Displays[id].Independent = true;
            return;
        }
        EndLive(reuse: true);
        if (Video(path)) { live = pending.Take(); lib.ResumeLive = true; }
        else
        {
            stillCover = pending.Take();
            if (isolatedHost == 0 && !testing) _ = PersistPhoto(path, fit);
        }
    }
    async Task<bool> Change(string id, string file, bool record = true, bool syncAll = false, bool automatic = false, Action? commit = null)
    {
        if (exiting || restoring || id != "" && !connected.ContainsKey(id)) return false;
        var r = id == "" ? lib : lib.Displays[id];
        if (automatic && (syncing || restoring)) return false;
        if (id != "" && syncing && !automatic) lib.Change?.Cancel();
        var serial = syncSerial;
        if (syncAll)
        {
            syncing = true; serial = ++syncSerial;
            foreach (var other in lib.Displays.Values) { other.Change?.Cancel(); other.ClearWarm(); }
        }
        if (r.Warm != file || r.Warming != null) r.ClearWarm();
        r.Change?.Cancel();
        using var cts = new CancellationTokenSource(); r.Change = cts; var ct = cts.Token;
        await r.Gate.WaitAsync();
        var held = new List<SemaphoreSlim>();
        bool primary = false;
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            ct.ThrowIfCancellationRequested();

            // Different screens can fade together. A shared layer must coordinate
            // with every pin to keep its native z-order and Glass source correct.
            var locks = id == "" ? connected.Keys.Order().Select(k => lib.Displays[k].Presentation).ToArray() : new[] { r.Presentation };
            foreach (var gate in locks) { await gate.WaitAsync(ct); held.Add(gate); }
            ct.ThrowIfCancellationRequested();
            if (exiting || id != "" && lib.Displays[id] != r) return false;
            var screen = id == "" ? null : connected[id];
            using var incoming = await PrepareLayer(id, file, r, lib.Span, screen == null && !syncAll ? LastPin() : 0, ct);
            ct.ThrowIfCancellationRequested();
            if (exiting || id != "" && lib.Displays[id] != r) return false;
            primary = screen?.Primary ?? (syncAll || !pins.ContainsKey(Forms.Screen.PrimaryScreen?.DeviceName ?? ""));
            await incoming.Reveal(primary ? surface => StageGlass(surface, incoming.Path) : null);
            if (exiting || id != "" && lib.Displays[id] != r) return false;
            if (record) undo = CaptureScene();
            if (primary) FinishGlass(true);
            if (syncAll) ClearPins(false);
            InstallLayer(id, incoming, r.Fit);
            commit?.Invoke();
            if (record && r.Current != null && r.Current != file) { if (r.History.Count >= 64) r.History.Clear(); r.History.Push(r.Current); }
            r.CommitWallpaper(file, lib);
            if (syncAll || id == draftDisplay) draftDisplay = null;
            if (syncAll)
                foreach (var key in connected.Keys)
                {
                    var other = lib.Displays[key];
                    other.Independent = false; other.Running = false; other.Current = file; other.QueueNext(null); other.OrderAnchor = null; other.Reset();
                }
            if (record && !testing) TrackUsage(file);
            if (primary) WallpaperColor(file);
            Log(NameOf(id), $"{(Video(file) ? "Video" : "Photo")} ready in {elapsed.ElapsedMilliseconds} ms");
            Playback(); if (!restoring) Save(); Say(NameOf(id) + "   ·   " + Path.GetFileNameWithoutExtension(file));
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { Log("Playback error", ex.Message); Say(NameOf(id) + "   ·   " + ex.Message); return false; }
        finally
        {
            if (primary) FinishGlass(false);
            if (syncAll && serial == syncSerial) syncing = false;
            foreach (var gate in held) gate.Release();
            r.Gate.Release();
            if (r.Change == cts) { r.Change = null; if (!exiting && !restoring) { Controls(); SyncPreview(); UpdateGlass(); if (Page.IsVisible && PageTitle.Text == "Displays") Displays(this, new()); } }
        }
    }
    async Task Advance(string? id = null)
    {
        // A synced monitor shows the shared upcoming item.
        id ??= Effective(targetId) == lib ? "" : targetId;
        if (id != "" && !connected.ContainsKey(id)) return;
        var r = id == "" ? lib : lib.Displays[id];
        if (r == lib && !HasSharedDisplay) return;
        if (r.Busy || syncing || restoring) return;
        var pool = r.Candidates(lib);
        var queued = r.Queued;
        if (pool.Count < 2 && r.Running) { CheckEligibility(r); Controls(); Save(); }
        if (queued == null && pool.Count == 1 && pool[0] == r.Current) return;
        while ((queued ?? r.Peek(pool)) is string next)
        {
            if (await Change(id, next, automatic: true) || syncing || restoring || r.Busy || exiting || id != "" && (!connected.ContainsKey(id) || lib.Displays[id] != r)) return;
            if (queued != null)
            {
                if (r.Queued != queued) return;
                r.QueueNext(null); queued = null;
                if (!r.Running) { Controls(); Save(); return; }
            }
            pool.Remove(next);
            // Leave the current wallpaper intact when every alternative failed.
            pool.Remove(r.Current ?? "");
        }
        r.Running = false; Controls(); Save(); Say("No playable wallpapers on " + NameOf(id));
    }
    async void Previous(object s, RoutedEventArgs e)
    {
        var r = Effective(targetId);
        var id = r == lib ? "" : targetId;
        if (r.Busy || restoring || syncing || r == lib && !HasSharedDisplay) return;
        if (r.History.TryPeek(out var prior))
        {
            if (await Change(id, prior, false) && r.History.TryPeek(out var top) && top == prior) r.History.Pop();
        }
        else { var pool = r.Candidates(lib); if (pool.Count > 0) await Change(id, pool[(Math.Max(0, pool.IndexOf(r.Current ?? "")) + pool.Count - 1) % pool.Count], false); }
    }
    void Reshuffle(object s, RoutedEventArgs e)
    {
        var r = Effective(targetId); r.QueueNext(null); var previous = r.Peek(r.Candidates(lib)); r.Randomize = true; r.Remaining.Clear();
        if (r.Peek(r.Candidates(lib)) == previous && r.Remaining.Count > 1) r.Remaining.Reverse();
        r.ClearWarm(); Controls(); Save(); Reveal(Upcoming);
    }
    async void Toggle(object s, RoutedEventArgs e)
    {
        // The panel edits an individual setup. Transport controls follow what is playing.
        var r = s == Auto ? PanelSession : Effective(targetId);
        var id = r == lib ? "" : targetId;
        if (r == lib && !HasSharedDisplay) { Say("Choose a display or sync your displays first."); Controls(); return; }
        if (r.Busy || syncing || restoring) { Controls(); return; }
        if (r.Running) { r.Running = false; r.ClearWarm(); r.Left = r.Due - DateTime.UtcNow; }
        else
        {
            var pool = r.Candidates(lib);
            if (pool.Count < 2) { Say("Choose at least two wallpapers for rotation."); Controls(); return; }
            if (id != "" && !r.Independent || r.Current == null || !pool.Contains(r.Current))
            {
                var initial = selected != null && pool.Contains(selected) ? selected : r.Current != null && pool.Contains(r.Current) ? r.Current : pool[0];
                if (!await Change(id, initial)) return;
            }
            r.Running = true; r.Due = DateTime.UtcNow + (r.Left > TimeSpan.Zero ? r.Left : TimeSpan.FromMinutes(r.Minutes)); r.Left = default;
        }
        Controls(); Save();
    }
    async void Desktop(object s, RoutedEventArgs e)
    {
        if (selected is not string file) return;
        var id = targetId;
        if (await Change(id, file, syncAll: id == ""))
        {
            if (!lib.Files.Contains(file)) { lib.Files.Add(file); Refresh(); }
            Controls(); Save();
        }
    }
    async Task PersistPhoto(string path, int fit)
    {
        try { await DesktopHost.ApplyPhoto(path, fit, CancellationToken.None); }
        catch (Exception e) { Log("Shell error", e.Message); Say("Photo visible in WallSwitch. Windows could not save it. " + e.Message); }
    }
    bool warmingDecoder;
    async Task WarmNext(Rotation r, string file)
    {
        r.ClearWarm();
        using var request = new CancellationTokenSource();
        r.Warming = request; r.Warm = file;
        try
        {
            if (Video(file) || lib.Edits.ContainsKey(file))
            {
                var path = await Workshop.Render(Resolve(file), lib.Edits.GetValueOrDefault(file) ?? new(), r.Fps, lib.Hardware, request.Token);
                if (!Video(file) || r.Warming != request || sessionLocked || BatteryPower || warmingDecoder ||
                    Sessions().Any(x => x.r.ReadyVideo != null)) return;
                // At most one muted, paused decoder ahead of the rotation deadline.
                warmingDecoder = true;
                var video = new MediaPlayer { IsMuted = true };
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Opened(object? sender, EventArgs e) => ready.TrySetResult();
                void Failed(object? sender, ExceptionEventArgs e) => ready.TrySetException(e.ErrorException);
                video.MediaOpened += Opened; video.MediaFailed += Failed;
                try
                {
                    video.Open(new Uri(path)); video.Play();
                    await ready.Task.WaitAsync(TimeSpan.FromSeconds(3), request.Token);
                    for (int i = 0; i < 30 && video.Position.TotalMilliseconds < 30; i++) await Task.Delay(25, request.Token);
                    if (r.Warming != request || video.NaturalVideoWidth == 0 || video.Position.TotalMilliseconds < 30 || r.Busy || exiting) return;
                    video.Pause(); r.ReadyVideo = video;
                }
                finally
                {
                    video.MediaOpened -= Opened; video.MediaFailed -= Failed;
                    if (r.ReadyVideo != video) video.Close();
                    warmingDecoder = false;
                }
            }
            else
            {
                var image = await Task.Run(() => Read(file, 0), request.Token);
                if (r.Warming == request) r.Ready = image;
            }
        }
        catch (IOException) { }
        catch (Exception) {/* normal apply reports the failure */}
        finally { if (r.Warming == request) r.Warming = null; }
    }
}
