using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;
using System.Runtime.InteropServices.WindowsRuntime;

namespace WallSwitch;

public class Rotation
{
    public int Fps { get; set; }
    public int Sound { get; set; } = -1;
    public int Transition { get; set; }
    public int Duration { get; set; } = -1;
    public int Curve { get; set; }
    public string FadeColor { get; set; } = "#171821";
    public string? Current { get; set; }
    public string? Queued { get; set; }
    public string? OrderAnchor { get; set; }
    internal void QueueNext(string? file)
    {
        Queued = file; ClearWarm();
    }
    internal string? Upcoming(List<string> pool) => Queued ?? Peek(pool);
    internal void CommitWallpaper(string file, Library library)
    {
        if (Queued == file)
        {
            // Resume the ordered list after a one-off pick outside it.
            var pool = Candidates(library);
            if (pool.Contains(file)) OrderAnchor = null;
            else if (Current != null && pool.Contains(Current)) OrderAnchor = Current;
            Queued = null;
        }
        else if (Current != file) OrderAnchor = null;
        Current = file; Remaining.Remove(file); Reset();
    }
    internal void Forget(string file)
    {
        if (Queued == file) QueueNext(null);
        if (OrderAnchor == file) OrderAnchor = null;
        if (Warm == file) ClearWarm();
        Playlist?.RemoveAll(f => f == file); Remaining.RemoveAll(f => f == file);
        if (History.Contains(file))
        {
            var keep = History.Reverse().Where(f => f != file).ToArray();
            History.Clear();
            foreach (var path in keep) History.Push(path);
        }
    }
    public bool Countdown { get; set; } = true;
    public bool Randomize { get; set; }
    public bool Running { get; set; }
    public bool OnlyStars { get; set; }
    public int Minutes { get; set; } = 15;
    public int VideoFit { get; set; } = 1;
    public int Fit { get; set; }
    public List<string>? Playlist { get; set; }
    public List<string> Remaining { get; set; } = new();
    public bool Independent { get; set; }
    internal DateTime Due;
    internal TimeSpan Left;
    internal readonly Stack<string> History = new();
    internal readonly System.Threading.SemaphoreSlim Gate = new(1);
    internal System.Threading.CancellationTokenSource? Change;
    internal bool Busy => Change != null;
    internal readonly System.Threading.SemaphoreSlim Presentation = new(1);
    internal System.Windows.Media.MediaPlayer? ReadyVideo;
    internal string? Warm;
    internal System.Threading.CancellationTokenSource? Warming;
    internal void ClearWarm()
    {
        Warming?.Cancel();
        Warming = null; Warm = null; Ready = null;
        ReadyVideo?.Close(); ReadyVideo = null;
    }
    internal System.Windows.Media.Imaging.BitmapImage? Ready;
    public Rotation Copy() => new() { Fps = Fps, Sound = Sound, Transition = Transition, Duration = Duration, Curve = Curve, FadeColor = FadeColor, Current = Current, Randomize = Randomize, OnlyStars = OnlyStars, Minutes = Minutes, VideoFit = VideoFit, Fit = Fit, Countdown = Countdown, Playlist = Playlist?.ToList() };
    public List<string> Candidates(Library l)
    {
        var files = Playlist ?? l.Files;
        if (!OnlyStars) return files.Distinct().ToList();
        var favorites = l.Hearts.ToHashSet();
        return files.Where(favorites.Contains).Distinct().ToList();
    }
    public string? Peek(List<string> pool)
    {
        if (pool.Count == 0) return null;
        if (pool.Count == 1) return pool[0];
        if (!Randomize)
        {
            int index = pool.IndexOf(Current ?? "");
            if (index < 0 && OrderAnchor != null) index = pool.IndexOf(OrderAnchor);
            return pool[(index + 1) % pool.Count];
        }
        var included = pool.ToHashSet(); Remaining.RemoveAll(f => f == Current || !included.Contains(f));
        if (Remaining.Count == 0)
        {
            Remaining = pool.Where(f => f != Current).ToList();
            Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Remaining));
        }
        return Remaining[0];
    }
    public string? Next(List<string> pool)
    {
        var file = Peek(pool); if (Randomize && file != null) Remaining.Remove(file); return file;
    }
    internal void Restore(Rotation source, bool resumeTime)
    {
        Fit = source.Fit; VideoFit = source.VideoFit; Fps = source.Fps; Sound = source.Sound;
        Duration = source.Duration; Transition = source.Transition; Curve = source.Curve; FadeColor = source.FadeColor;
        Independent = source.Independent; Current = source.Current; Running = source.Running;
        Minutes = source.Minutes; Randomize = source.Randomize; OnlyStars = source.OnlyStars; Countdown = source.Countdown;
        Queued = source.Queued; OrderAnchor = source.OrderAnchor;
        History.Clear();
        foreach (var item in source.History.Reverse()) History.Push(item);
        Playlist = source.Playlist?.ToList(); Remaining = source.Remaining.ToList();
        Reset();
        if (resumeTime && source.Left > TimeSpan.Zero)
        {
            if (Running) Due = DateTime.UtcNow + source.Left;
            else Left = source.Left;
        }
    }
    internal void Reset() { Due = DateTime.UtcNow.AddMinutes(Minutes); Left = default; ClearWarm(); }
}
public partial class Library : Rotation
{
    public Dictionary<string, Rotation> Displays { get; set; } = new();
    public bool Glass { get; set; }
    public string? Buttons { get; set; }
    public string? Highlights { get; set; }
    public string Tint { get; set; } = "#252338";
    public int Blur { get; set; } = 16;
    public int TintAmount { get; set; } = 42;
    public int Transparency { get; set; } = 38;
    public static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WallSwitch");
    public static readonly string Assets = Path.Combine(AppContext.BaseDirectory, "Assets");
    static string Config => Path.Combine(Root, "library.json");
    public List<string> Files { get; set; } = new();
    public List<string> Hearts { get; set; } = new();
    public string? Selected { get; set; }
    public bool Animate { get; set; } = true;
    public bool PauseFull { get; set; } = true;
    public bool PauseBattery { get; set; } = true;
    public bool FocusAudio { get; set; } = true;
    public bool Compact { get; set; }
    public bool ShowTray { get; set; } = true;
    public int Fade { get; set; } = 700;
    public int Volume { get; set; }
    public int Palette { get; set; }
    public int Idle { get; set; }
    public string? FolderPath { get; set; }
    public Dictionary<string, string> Pins { get; set; } = new();
    public bool ResumeLive { get; set; }
    public bool Battery { get; set; } = true;
    public bool Tray { get; set; } = true;
    public static string Resolve(string file) => Path.IsPathRooted(file) ? file : Path.Combine(Assets, file);
    public static bool Video(string? file) => Path.GetExtension(file)?.ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".wmv" or ".avi" or ".gif" or ".mkv" or ".webm" or ".hevc" or ".av1";
    public static bool Supported(string file) => Video(file) || Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".tif" or ".tiff" or ".webp" or ".jfif";
    internal static Library Deserialize(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty(nameof(Files), out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Library entries are missing.");
        return document.RootElement.Deserialize<Library>() ?? throw new InvalidDataException("Invalid settings.");
    }
    public static Library Load()
    {
        Library Defaults() => new() { Files = Directory.GetFiles(Assets, "*.jpg").Select(f => Path.GetFileName(f)).OrderBy(f => f != "Ember Ridge.jpg").ToList() };
        Library? TryRead(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var data = Deserialize(File.ReadAllText(path));
                data.VideoFit = Math.Clamp(data.VideoFit, 0, 2);
                data.Fit = Math.Clamp(data.Fit, 0, 2);
                data.Minutes = Math.Clamp(data.Minutes, 1, 1440);
                MainWindow.Validate(data);
                return data;
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or FormatException or ArgumentException or NotSupportedException) { return null; }
        }
        var current = TryRead(Config);
        if (current != null) return current;
        var backup = TryRead(Config + ".bak");
        if (!File.Exists(Config) && !File.Exists(Config + ".bak")) return Defaults();
        // Keep damaged data for manual recovery. Never replace an earlier recovery copy.
        void Preserve(string file)
        {
            if (!File.Exists(file)) return;
            var copy = file + ".damaged";
            if (File.Exists(copy)) copy += "-" + Guid.NewGuid().ToString("N");
            File.Copy(file, copy);
        }
        Preserve(Config);
        if (backup == null) Preserve(Config + ".bak");
        var recovered = backup ?? Defaults();
        recovered.RecoveryMessage = backup != null ? "Recovered your saved library from backup." :
            "Unable to read settings. Damaged files were preserved in the data folder.";
        if (backup != null) File.Copy(Config + ".bak", Config, true);
        return recovered;
    }
    internal string? RecoveryMessage;
    readonly object writeLock = new();
    long saveRevision;
    string? lastSave;
    // Snapshot mutable state on the dispatcher. A newer request supersedes
    // queued writes, and a synchronous save on exit waits for any active write.
    internal Task SaveAsync()
    {
        var json = JsonSerializer.Serialize(this);
        var path = Config;
        long revision = System.Threading.Interlocked.Increment(ref saveRevision);
        return Task.Run(() => WriteSnapshot(path, json, revision));
    }
    public void Save() => WriteSnapshot(Config, JsonSerializer.Serialize(this), System.Threading.Interlocked.Increment(ref saveRevision));
    void WriteSnapshot(string path, string json, long revision)
    {
        lock (writeLock)
        {
            if (revision != System.Threading.Interlocked.Read(ref saveRevision) || json == lastSave) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", json);
            if (File.Exists(path)) File.Replace(path + ".tmp", path, path + ".bak");
            else File.Move(path + ".tmp", path);
            lastSave = json;
        }
    }
    public List<string> Pool() => Candidates(this).Where(f => File.Exists(Resolve(f))).ToList();
    public static BitmapImage Decode(Stream stream, int width)
    {
        var b = new BitmapImage();
        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad;
        b.StreamSource = stream;
        b.DecodePixelWidth = width;
        b.EndInit(); b.Freeze(); return b;
    }
    public static BitmapImage Read(string file, int width)
    {
        using var stream = File.OpenRead(Resolve(file));
        return Decode(stream, width);
    }
    public static async Task<BitmapImage?> Thumb(string file, System.Threading.CancellationToken token = default)
    {
        if (!Video(file)) return await Task.Run(() => Read(file, 320), token);
        // Opening a collection must not transcode every video for a thumbnail.
        // Ask Windows first and decode at most one frame on fallback.
        var source = Resolve(file);
        return await Task.Run(async () =>
        {
            try
            {
                var sf = await StorageFile.GetFileFromPathAsync(source).AsTask(token);
                using var thumb = await sf.GetThumbnailAsync(ThumbnailMode.VideosView, 320).AsTask(token);
                if (thumb?.Type == ThumbnailType.Image)
                {
                    using var stream = thumb.AsStreamForRead();
                    return Decode(stream, 320);
                }
            }
            catch (Exception) when (!token.IsCancellationRequested) { }
            token.ThrowIfCancellationRequested();
            var preview = await Workshop.Render(source, new(), 0, false, token, preview: 320);
            return Read(preview, 320);
        }, token);
    }
    public static string Export(string file, bool forLock = false)
    {
        var b = Read(file, 0);
        Directory.CreateDirectory(Root);
        var dest = Path.Combine(Root, forLock ? "lock.png" : "desktop.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(b));
        using var output = File.Create(dest); encoder.Save(output);
        return dest;
    }
}
