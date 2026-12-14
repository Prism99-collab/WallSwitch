using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using static WallSwitch.Library;
namespace WallSwitch;

public partial class Library
{
    public Dictionary<string, Grade> Edits { get; set; } = new();
    public bool Span { get; set; }
    public bool Hardware { get; set; } = true;
    public bool Covered { get; set; } = true;
    public bool HoverVideos { get; set; }
    public int TileSize { get; set; }
    public Dictionary<string, List<string>> Albums { get; set; } = new();
    public List<string> Recent { get; set; } = new();
    public Dictionary<string, int> Plays { get; set; } = new();
    public List<Removed> Bin { get; set; } = new();
    public string? Watch { get; set; }
}
public record Removed(string File, int Index, bool Favorite);
internal sealed partial class VideoSurface
{
    public bool Span;
    internal WidgetState? Widgets;
    internal Brush? FadeBrush;
    double FadeAmount;
    internal void Transition(int style, double mix)
    {
        double left = 1 - mix;
        RenderTransformOrigin = new Point(.5, .5);
        switch (style)
        {
            case 1: Effect = left == 0 ? null : new BlurEffect { Radius = left * 14, RenderingBias = RenderingBias.Performance }; break;
            case 2: FadeAmount = 1 - Math.Abs(2 * mix - 1); InvalidateVisual(); break;
            case 3: RenderTransform = new ScaleTransform(1 + .08 * left, 1 + .08 * left); break;
            case 4: RenderTransform = new TranslateTransform(ActualWidth * .12 * left, 0); break;
        }
    }
}
public partial class MainWindow
{
    bool NeedsLayer => lib.Span || lib.Widgets.Count > 0;
    void StudioClick(object sender, RoutedEventArgs e) { if (selected != null) Studio(selected); else Say("Select a wallpaper first."); }
    void Workspace(object sender, RoutedEventArgs e)
    {
        OpenPage("Workspace");
        Tabs.Children.Add(Line(PrimaryAction("Wallpaper Studio", () => StudioClick(this, new())), Btn("Quick controls", Quick), Btn("Displays", () => Displays(this, new())), Btn("Appearance", () => Preferences(5))));
        Section("Library");
        Row("\uE8B7", "Collections", "Build a playlist from selected cards or browse a saved collection.", Btn("Collections", () => Collections()));
        Row("\uE721", "Explore", "Filter by color, resolution, duration, orientation and file size.", Btn("Explore", Explore));
        Row("\uE74D", "Recycle bin", lib.Bin.Count + " removed links. Source files stay on disk.", Btn("Review", Trash));
        Section("Desktop");
        Row("\uE823", "Profiles & schedules", "Save monitor arrangements and switch them by time, weather or application.", Btn("Profiles", Profiles));
        Row("\uE80A", "Widgets", "Clocks, media, system readings and personal text.", Btn("Widgets", WidgetsPage));
        Row("\uE91B", "Playback", "Set per-display framing, audio, transitions and performance.", Line(Btn("Transitions", () => Preferences(2)), Btn("Performance", () => Preferences(1))));
        Row("\uE713", "Data & privacy", "Backup, diagnostics, language and local data.", Btn("System", () => Preferences(4)));
    }
    readonly string[] transitions = { "Dissolve", "Soft focus", "Through color", "Slow zoom", "Slide", "Instant", "Random" };
    void TransitionOptions()
    {
        var r = Active;
        Choice("\uE8AB", "Transition", "Used on the selected display.", transitions, r.Transition, i => r.Transition = i);
        int[] durations = { -1, 0, 350, 700, 1000, 1400, 2000 };
        Choice("\uE916", "Duration", "Use the shared crossfade setting or override it here.", new[] { "Shared", "Off", "350 ms", "700 ms", "1 s", "1.4 s", "2 s" }, Array.IndexOf(durations, r.Duration), i => r.Duration = durations[i]);
        Choice("\uE9D9", "Easing", "Timing of the blend.", new[] { "Smooth", "Linear", "Ease out" }, r.Curve, i => r.Curve = i);
        var swatch = Btn("Color", () => { using var d = new System.Windows.Forms.ColorDialog(); if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) { r.FadeColor = $"#{d.Color.R:X2}{d.Color.G:X2}{d.Color.B:X2}"; Save(); Preferences(2); } });
        var sample = new Border { Width = 96, Height = 52, Background = Ink(r.FadeColor), ClipToBounds = true, CornerRadius = new CornerRadius(8) };
        var pic = new Image { Stretch = Stretch.UniformToFill }; sample.Child = pic;
        SmallImage(pic, selected ?? lib.Files.FirstOrDefault());
        int serial = 0;
        var demo = Btn("Preview", async () =>
        {
            int request = ++serial;
            int ms = r.Duration < 0 ? lib.Fade : r.Duration;
            var style = r.Transition == 6 ? Random.Shared.Next(5) : r.Transition;
            if (style == 5 || !lib.Animate || !SystemParameters.ClientAreaAnimation) ms = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (serial == request && sample.IsVisible)
            {
                double t = ms <= 0 ? 1 : Math.Min(1, sw.Elapsed.TotalMilliseconds / ms);
                var mix = r.Curve switch { 1 => t, 2 => 1 - Math.Pow(1 - t, 3), _ => t * t * (3 - 2 * t) };
                pic.Opacity = style == 2 ? Math.Abs(1 - 2 * mix) : mix;
                pic.Effect = style == 1 ? new BlurEffect { Radius = (1 - mix) * 10 } : null;
                pic.RenderTransformOrigin = new Point(.5, .5);
                pic.RenderTransform = style switch { 3 => new ScaleTransform(1.2 - .2 * mix, 1.2 - .2 * mix), 4 => new TranslateTransform(18 * (1 - mix), 0), _ => Transform.Identity };
                if (t >= 1) break; await Task.Delay(16);
            }
        });
        Row("\uE790", "Transition preview", "Choose a color for the through-color effect.", Line(sample, swatch, demo));
    }
    void PerformanceOptions()
    {
        Switch("\uE7F4", "Pause covered displays", "Pause when opaque windows cover a wallpaper’s entire work area.", lib.Covered, b => lib.Covered = b);
        Switch("\uE950", "Hardware decoding", "Try accelerated conversion with software fallback. Windows manages direct playback.", lib.Hardware, b => lib.Hardware = b);
        var r = Active; int[] fps = { 0, 15, 24, 30, 60 };
        Choice("\uE714", "Frame rate   ·   " + NameOf(targetId), "A custom rate prepares a local video on the next apply.", new[] { "Original", "15 fps", "24 fps", "30 fps", "60 fps" }, Array.IndexOf(fps, r.Fps), i => r.Fps = fps[i]);
        int[] volumes = { -1, 0, 10, 25, 50, 75, 100 };
        Choice("\uE767", "Display volume", "One active audio source at a time.", new[] { "Shared", "Mute", "10%", "25%", "50%", "75%", "100%" }, Array.IndexOf(volumes, r.Sound), i => r.Sound = volumes[i]);
        Switch("\uE768", "Preview on hover", "Play a muted preview while the pointer rests over a video.", lib.HoverVideos, b => lib.HoverVideos = b);
    }
    void DisplayOptions()
    {
        Choice("\uE7F4", "Shared wallpaper layout", "Independent screens keep their own wallpaper. Use Sync to join the shared group.", new[] { "Duplicate", "Span desktop" }, lib.Span ? 1 : 0, async i =>
        {
            lib.Span = i == 1;
            if (lib.Current != null && !await Change("", lib.Current, false)) lib.Span = !lib.Span;
            Save();
        });
    }
    void TrackUsage(string file)
    {
        lib.Recent.Remove(file); lib.Recent.Insert(0, file); if (lib.Recent.Count > 100) lib.Recent.RemoveAt(100);
        lib.Plays[file] = lib.Plays.GetValueOrDefault(file) + 1;
    }
    void Recycle(string file)
    {
        lib.Bin.RemoveAll(b => b.File == file); lib.Bin.Insert(0, new(file, lib.Files.IndexOf(file), lib.Hearts.Contains(file)));
        if (lib.Bin.Count > 200) lib.Bin.RemoveAt(200);
    }
    void Trash()
    {
        OpenPage("Recycle bin");
        Section("Removed library links   ·   Originals stay on disk");
        foreach (var b in lib.Bin.ToArray())
        {
            Row("\uE74D", Path.GetFileName(b.File), Resolve(b.File), Line(Btn("Restore", async () =>
            {
                if (!lib.Files.Contains(b.File) && (await ImportFiles(new[] { b.File })).Count == 0) return;
                lib.Files.Remove(b.File); lib.Files.Insert(Math.Clamp(b.Index, 0, lib.Files.Count), b.File);
                if (b.Favorite && !lib.Hearts.Contains(b.File)) lib.Hearts.Add(b.File);
                lib.Bin.Remove(b); Refresh(); Save(); Trash();
            }), Btn("Forget", () => { lib.Bin.Remove(b); Save(); Trash(); })));
        }
    }
    List<string>? subset;
    string? subsetTitle;
    IEnumerable<string> BrowseSource() => subset?.Where(lib.Files.ToHashSet().Contains) ?? (filter == 4 ? gallery : lib.Files);
    void BrowseSet(string name, IEnumerable<string> set)
    {
        subset = set.Distinct().ToList(); subsetTitle = name; filter = 0; Query.Clear(); Refresh(); Back(this, new());
    }
    void Collections(string? file = null)
    {
        OpenPage("Collections");
        var title = Entry("", 225);
        var chosen = file != null ? new List<string> { file } : marked.Count > 0 ? lib.Files.Where(marked.Contains).ToList() : selected != null ? new() { selected } : new();
        Tabs.Children.Add(Line(title, PrimaryAction("New collection", () =>
        {
            var key = title.Text.Trim();
            if (key.Length == 0 || lib.Albums.ContainsKey(key)) { title.Focus(); return; }
            lib.Albums[key] = chosen.ToList(); Save(); Collections(file);
        }), Text(chosen.Count + " selected", 13, Muted), Btn("Recent", () => BrowseSet("Recently applied", lib.Recent)), Btn("Most used", () => BrowseSet("Most used", lib.Plays.OrderByDescending(p => p.Value).Select(p => p.Key)))));
        Section("Select cards with Ctrl to add several at once");
        foreach (var (name, list) in lib.Albums.ToArray())
        {
            var cover = new Image { Width = 68, Height = 40, Stretch = Stretch.UniformToFill }; SmallImage(cover, list.FirstOrDefault(lib.Files.Contains));
            Row("\uE8B7", name, list.Count(lib.Files.Contains) + " wallpapers", Line(cover,
            Btn("Open", () => BrowseSet(name, list)), Btn("Add", () => { list.AddRange(chosen.Except(list).ToList()); Save(); Collections(file); }),
            Btn("Remove", () => { list.RemoveAll(chosen.Contains); Save(); Collections(file); }),
            Btn("Cover", () => { if (chosen.FirstOrDefault() is string f) { list.Remove(f); list.Insert(0, f); Save(); Collections(file); } }),
            Btn("Playlist", () => { marked.Clear(); foreach (var f in list.Where(lib.Files.Contains)) marked.Add(f); if (marked.Count > 0) EditPlaylist(this, new()); }),
            Btn("Delete", () => { if (MessageBox.Show(this, "Delete this collection? Library files stay in place.", name, MessageBoxButton.YesNo) == MessageBoxResult.Yes) { lib.Albums.Remove(name); Save(); Collections(); } })));
        }
        Section("Automatic import");
        Row("\uED25", "Watch a folder", lib.Watch ?? "Import new files while WallSwitch runs.", Line(Btn("Choose", () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog(); if (dialog.ShowDialog(this) == true) { lib.Watch = dialog.FolderName; WatchFolder(); Save(); Collections(); }
        }), Btn("Stop", () => { lib.Watch = null; WatchFolder(); Save(); Collections(); })));
    }
    FileSystemWatcher? watcher;
    readonly HashSet<string> pending = new(StringComparer.OrdinalIgnoreCase);
    void WatchFolder()
    {
        watcher?.Dispose(); watcher = null; pending.Clear();
        if (!Directory.Exists(lib.Watch)) return;
        try
        {
            watcher = new FileSystemWatcher(lib.Watch) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size };
            void Found(object sender, FileSystemEventArgs e)
            {
                if (!Supported(e.FullPath) || exiting) return;
                Dispatcher.InvokeAsync(async () =>
                {
                    if (sender != watcher || !pending.Add(e.FullPath)) return;
                    try
                    {
                        for (int i = 0; i < 60 && sender == watcher; i++)
                        {
                            await Task.Delay(1000);
                            if (importing || exiting || sender != watcher) continue;
                            try { using var f = File.Open(e.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read); if (f.Length == 0) continue; } catch (IOException) { continue; } catch (UnauthorizedAccessException) { break; }
                            if (!lib.Files.Any(path => StringComparer.OrdinalIgnoreCase.Equals(Resolve(path), e.FullPath))) await ImportFiles(new[] { e.FullPath }, rule: Decision.Skip);
                            break;
                        }
                    }
                    finally { pending.Remove(e.FullPath); }
                });
            }
            watcher.Created += Found; watcher.Renamed += Found; watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) { Log("Folder error", e.Message); }
    }
    StackPanel? dragPanel;
    void CardActions(StackPanel panel, Grid image)
    {
        Point start = default;
        panel.PreviewMouseLeftButtonDown += (_, e) => { dragPanel = panel; start = e.GetPosition(panel); }; panel.PreviewMouseLeftButtonUp += (_, _) => dragPanel = null;
        panel.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed && panel == dragPanel && panel.Tag is string file && (e.GetPosition(panel) - start).Length > 8 && lib.Files.Contains(file)) DragDrop.DoDragDrop(panel, new DataObject("WallSwitch.Card", file), DragDropEffects.Move);
        };
        panel.AllowDrop = true;
        panel.Drop += (_, e) => { if (e.Data.GetData("WallSwitch.Card") is string from && panel.Tag is string file && lib.Files.Contains(file) && from != file) { e.Handled = true; Move(from, lib.Files.IndexOf(file) - lib.Files.IndexOf(from)); } };
        MediaElement? player = null;
        System.Threading.CancellationTokenSource? hover = null;
        void Close()
        {
            hover?.Cancel(); hover = null;
            if (player != null) { player.Close(); image.Children.Remove(player); player = null; }
        }
        image.Tag = (Action)Close;
        panel.MouseLeave += (_, _) => Close();
        panel.IsVisibleChanged += (_, _) => { if (!panel.IsVisible) Close(); };
        panel.MouseEnter += async (_, _) =>
        {
            if (!lib.HoverVideos || InBackground || BatteryPower || panel.Tag is not string file || !Video(file)) return;
            Close();
            using var request = new System.Threading.CancellationTokenSource();
            hover = request;
            try
            {
                await Task.Delay(550, request.Token);
                if (!panel.IsMouseOver || InBackground) return;
                var path = await Workshop.Render(Resolve(file), new(), 0, lib.Hardware, request.Token);
                if (request.IsCancellationRequested || !panel.IsMouseOver || InBackground) return;
                player = new MediaElement { IsMuted = true, LoadedBehavior = MediaState.Manual, Stretch = Stretch.UniformToFill, Source = new Uri(path), IsHitTestVisible = false };
                player.MediaFailed += (sender, _) => { if (sender == player) Close(); };
                image.Children.Insert(1, player); player.Play();
            }
            catch { if (hover == request) Close(); }
            finally { if (hover == request) hover = null; }
        };
    }
}
