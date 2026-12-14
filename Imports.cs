using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using static WallSwitch.Library;

namespace WallSwitch;

public partial class MainWindow
{
    enum Decision { Skip, Replace, Cancel }
    readonly Dictionary<string, (long size, long stamp, string hash)> fingerprints = new(StringComparer.OrdinalIgnoreCase);
    string Digest(FileInfo file)
    {
        var key = file.FullName;
        long size = file.Length, stamp = file.LastWriteTimeUtc.Ticks;
        if (fingerprints.TryGetValue(key, out var hit) && (hit.size, hit.stamp) == (size, stamp)) return hit.hash;
        using var stream = file.OpenRead();
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        if (fingerprints.Count >= 4096) fingerprints.Clear();
        fingerprints[key] = (size, stamp, hash);
        return hash;
    }
    (string? existing, string reason) Match(string file, List<string> known)
    {
        var source = new FileInfo(Resolve(file));
        if (!source.Exists) throw new FileNotFoundException(source.Name);
        var same = known.FirstOrDefault(f => string.Equals(Path.GetFullPath(Resolve(f)), source.FullName, StringComparison.OrdinalIgnoreCase));
        if (same != null) return (same, "Same location");
        var name = known.FirstOrDefault(f => string.Equals(Path.GetFileName(f), source.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var f in known)
        {
            var other = new FileInfo(Resolve(f));
            if (!other.Exists || source.Length != other.Length) continue;
            if (Digest(source) == Digest(other)) return (f, "Identical contents");
        }
        return (name, "Matching filename");
    }
    async Task<(BitmapSource? image, string detail)> Describe(string file)
    {
        try
        {
            var path = Resolve(file);
            var info = new FileInfo(path);
            if (!info.Exists) return (null, "File missing");
            var sf = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);

            string dims;
            if (Video(file)) { var props = await sf.Properties.GetVideoPropertiesAsync(); dims = $"{props.Width} × {props.Height}"; }
            else { var props = await sf.Properties.GetImagePropertiesAsync(); dims = $"{props.Width} × {props.Height}"; }
            return (await Thumb(file), dims + "   ·   " + (info.Length >= 1048576 ? $"{info.Length / 1048576d:N2} MB" : $"{info.Length / 1024d:N1} KB"));
        }
        catch (Exception) { return (null, "Preview unavailable"); }
    }
    async Task<(Decision, bool)> Compare(string existing, string incoming, string reason, int left)
    {
        var details = await Task.WhenAll(Describe(existing), Describe(incoming));
        if (exiting) return (Decision.Cancel, false);
        var panel = new StackPanel { Margin = new Thickness(24) };
        var dialog = new Window
        {
            Owner = this,
            Title = "Duplicate wallpaper",
            Width = Math.Min(SystemParameters.WorkArea.Width, 720),
            SizeToContent = SizeToContent.Height,
            MaxHeight = SystemParameters.WorkArea.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = Ink("#171820"),
            Foreground = Brushes.White,
            FontFamily = FontFamily,
            FontSize = 14,
            Resources = new ResourceDictionary { MergedDictionaries = { Resources } },
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        panel.Children.Add(Text(reason, 22, Brushes.White, true));
        var pair = new Grid { Margin = new Thickness(0, 16, 0, 16) };
        panel.Children.Add(pair);
        for (int i = 0; i < 2; i++)
        {
            var file = i == 0 ? existing : incoming;
            pair.ColumnDefinitions.Add(new ColumnDefinition());
            var col = new StackPanel { Margin = new Thickness(i * 8, 0, (1 - i) * 8, 0) };
            Grid.SetColumn(col, i); pair.Children.Add(col);
            col.Children.Add(Text(i == 0 ? "In library" : "Incoming", 13, Accent, true));
            col.Children.Add(new Image { Source = details[i].image, Stretch = Stretch.Uniform, Height = 144, Margin = new Thickness(0, 8, 0, 8) });
            var title = Text(Path.GetFileName(file), 14, Brushes.White, true); title.TextWrapping = TextWrapping.Wrap; col.Children.Add(title);
            col.Children.Add(Text(details[i].detail, 13, Muted));
            var location = Text(Resolve(file), 12, Muted); location.TextWrapping = TextWrapping.Wrap; location.Margin = new Thickness(0, 8, 0, 0); col.Children.Add(location);
        }
        panel.Children.Add(Text("Replace keeps your favorites, playlists and displays. Both files stay on disk.", 13));
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) };
        var all = new CheckBox { VerticalAlignment = VerticalAlignment.Center, IsEnabled = left > 0 };
        bar.Children.Add(all);
        var label = Text("Apply to remaining matches", 13, Muted); label.Margin = new Thickness(8, 0, 24, 0); label.MouseDown += (_, _) => all.IsChecked = all.IsEnabled && all.IsChecked != true; bar.Children.Add(label);
        Decision answer = Decision.Cancel;
        foreach (var option in new[] { Decision.Cancel, Decision.Skip, Decision.Replace })
        {
            var b = Btn(option == Decision.Cancel ? "Cancel batch" : option.ToString(), () => { answer = option; dialog.Close(); });
            b.Margin = new Thickness(8, 0, 0, 0); b.IsDefault = option == Decision.Skip; b.IsCancel = option == Decision.Cancel;
            if (option == Decision.Replace) b.Style = (Style)Resources["Primary"];
            bar.Children.Add(b);
        }
        panel.Children.Add(bar);
        dialog.ShowDialog();
        return (answer, all.IsChecked == true);
    }
    IEnumerable<Rotation> SavedRotations() => lib.Displays.Values.Append(lib)
        .Concat(lib.Scenes.Values.SelectMany(scene => scene.Screens.Values))
        .Concat(resumeScene?.Screens.Values.AsEnumerable() ?? Enumerable.Empty<Rotation>())
        .Concat(undo?.Values.AsEnumerable() ?? Enumerable.Empty<Rotation>());
    void Relink(string old, string file, List<string>? draft = null)
    {
        string Map(string path) => path == old ? file : path;
        void Update(List<string>? items)
        {
            if (items == null || !items.Contains(old)) return;
            if (file != old) items.RemoveAll(x => x == file);
            for (int i = 0; i < items.Count; i++) items[i] = Map(items[i]);
        }
        Update(subset); Update(lib.Recent); foreach (var album in lib.Albums.Values) Update(album);
        if (lib.Edits.Remove(old, out var edit)) lib.Edits[file] = edit;
        if (lib.Plays.Remove(old, out var count)) lib.Plays[file] = count;
        Update(draft); Update(lib.Files); Update(lib.Hearts);
        if (selected == old) lib.Selected = file;
        if (marked.Remove(old)) marked.Add(file);
        foreach (var key in lib.Pins.Keys.ToList()) lib.Pins[key] = Map(lib.Pins[key]);
        foreach (var r in SavedRotations())
        {
            if (r.Current == old) r.Current = file;
            if (r.Queued == old) r.QueueNext(file);
            if (r.OrderAnchor == old) r.OrderAnchor = file;
            Update(r.Playlist); Update(r.Remaining);
            var history = r.History.Reverse().Select(Map).ToArray(); r.History.Clear();
            foreach (var item in history) r.History.Push(item);
            if (r.Warm == old) { r.Warm = null; r.Ready = null; }
        }
        thumbs.Remove(old); thumbs.Remove(file);
        Playing.Tag = NextImage.Tag = null;
        if (selected == file) lastPreview = null;
        if (old == file) { previewFile = null; glassFile = null; }
    }
    bool importing;
    async void Import(string[] paths) => await ImportFiles(paths, true);
    async Task<List<string>> ImportFiles(string[] paths, bool show = false, List<string>? draft = null, string? locate = null, Decision? rule = null)
    {
        var result = new List<string>();
        if (importing) { Say("Finish the current import first."); return result; }
        importing = true;
        int added = 0, skipped = 0, replaced = 0, failed = 0;
        string Counts() => $"{added} added   ·   {skipped} skipped   ·   {replaced} replaced   ·   {failed} failed";
        bool cancelled = false;
        var reload = new HashSet<string>();
        void Track(string prior)
        {
            foreach (var (id, r) in Sessions()) if (r.Current == prior) reload.Add(id);
        }
        try
        {
            var batch = await Task.Run(() => paths.SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p) : new[] { p }).Where(Supported).ToArray());
            for (int i = 0; i < batch.Length && !exiting; i++)
            {
                var file = batch[i];
                Say($"Checking {i + 1} of {batch.Length}    ·    " + Counts());
                try
                {
                    var known = lib.Files.Where(x => x != locate).ToList();
                    var (match, reason) = await Task.Run(() => Match(file, known));
                    if (match != null)
                    {
                        var decision = rule ?? Decision.Skip;
                        if (rule == null)
                        {
                            var answer = await Compare(match, file, reason, batch.Length - i - 1);
                            decision = answer.Item1; if (answer.Item2) rule = decision;
                        }
                        if (decision == Decision.Cancel) { cancelled = true; break; }
                        if (decision == Decision.Skip) { skipped++; continue; }
                        Track(match); Relink(match, file, draft); RelinkResult(match, file); replaced++;
                    }
                    else if (locate == null) { lib.Files.Add(file); added++; }
                    if (locate != null) { Track(locate); Relink(locate, file, draft); if (match == null) replaced++; }
                    result.Add(file);
                }
                catch (Exception e) { failed++; Log("Import error", e.Message); }
            }
            if (added + replaced > 0)
            {
                if (show) { subset = null; subsetTitle = null; Back(this, new()); filter = 0; Query.Clear(); lib.Selected = result.FirstOrDefault(); }
                Refresh(); Save();
                foreach (var id in reload)
                {
                    if (testing || exiting || id != "" && !connected.ContainsKey(id)) continue;
                    var rotation = Effective(id);
                    if (rotation.Current is not string path || !result.Contains(path) || rotation.Busy) continue;
                    var timing = (rotation.Due, rotation.Left);
                    if (await Change(id, path, false)) (rotation.Due, rotation.Left) = timing;
                    else failed++;
                }
            }
            Say((cancelled ? "Import cancelled   ·   " : "") + Counts());
        }
        catch (Exception ex) { Say(ex.Message); }
        finally { importing = false; }
        return result.Distinct().ToList();
        void RelinkResult(string old, string next) { for (int i = 0; i < result.Count; i++) if (result[i] == old) result[i] = next; }
    }

    async Task<string?> MediaIssue(string file)
    {
        if (!Video(file)) { await Task.Run(() => Read(file, 96)); return null; }
        var player = new MediaPlayer { IsMuted = true };
        var opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        player.MediaOpened += (_, _) => opened.TrySetResult(true);
        player.MediaFailed += (_, _) => opened.TrySetResult(false);
        try
        {
            var path = await Workshop.Render(Resolve(file), new(), 0, lib.Hardware, default);
            player.Open(new Uri(path)); player.Play();
            if (!await opened.Task.WaitAsync(TimeSpan.FromSeconds(8)) || player.NaturalVideoWidth == 0) return "Video track unreadable";
            for (int i = 0; i < 40 && player.Position.TotalMilliseconds < 32; i++) await Task.Delay(50);
            return player.Position.TotalMilliseconds < 32 ? "Video stalled during startup" : null;
        }
        finally { player.Close(); }
    }
    async void Health()
    {
        if (importing) return;
        importing = true;
        OpenPage("Library health");
        var status = Text("Checking library…", 16, Accent, true); Rows.Children.Add(status);
        int issues = 0; var known = new List<string>();
        try
        {
            foreach (var file in lib.Files.ToArray())
            {
                if (exiting || !Page.IsVisible || PageTitle.Text != "Library health" || status.Parent != Rows) return;
                status.Text = $"Checking {known.Count + 1} of {lib.Files.Count}";
                string? problem = null;
                try
                {
                    var match = await Task.Run(() => Match(file, known));
                    if (match.existing != null) problem = match.reason + "   ·   " + Resolve(match.existing);
                    else problem = await MediaIssue(file);
                }
                catch (FileNotFoundException) { problem = "File missing"; }
                catch (Exception e) { problem = e.Message; }
                known.Add(file);
                if (exiting || status.Parent != Rows) return;
                if (problem == null) continue;
                issues++;
                Row("\uE8B7", Path.GetFileName(file), problem + "   ·   " + Resolve(file), Btn("Locate…", async () =>
                {
                    var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Wallpapers|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.jfif;*.mp4;*.mov;*.avi;*.m4v;*.wmv;*.mkv;*.webm;*.gif;*.hevc;*.av1" };
                    if (picker.ShowDialog(this) == true && (await ImportFiles(picker.FileNames, locate: file)).Count > 0) Health();
                }));
            }
            status.Text = $"{known.Count} checked   ·   {issues} to review";
        }
        finally { importing = false; }
    }
}
