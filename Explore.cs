using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using static WallSwitch.Library;
namespace WallSwitch;

public partial class MainWindow
{
    internal record Details(long Size, long Stamp, int Width, int Height, double Duration, Color Tone, ulong Fingerprint);
    readonly Dictionary<string, Details> metadata = new();
    internal static (Color, ulong) Analyze(BitmapSource source)
    {
        var small = new TransformedBitmap(source, new ScaleTransform(9d / source.PixelWidth, 8d / source.PixelHeight));
        var bitmap = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[288]; bitmap.CopyPixels(pixels, 36, 0);
        ulong hash = 0;
        var groups = new Dictionary<int, List<Color>>();
        for (int i = 0; i < 72; i++)
        {
            var color = Color.FromRgb(pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4]);
            int bucket = (color.R >> 6) * 16 + (color.G >> 6) * 4 + (color.B >> 6);
            if (!groups.ContainsKey(bucket)) groups[bucket] = new();
            groups[bucket].Add(color);
            if (i % 9 == 8) continue;
            static int L(byte[] p, int o) => p[o] * 11 + p[o + 1] * 59 + p[o + 2] * 30;
            hash = (hash << 1) | (L(pixels, i * 4) > L(pixels, i * 4 + 4) ? 1UL : 0);
        }
        var g = groups.Values.MaxBy(c => c.Count)!;
        return (Color.FromRgb((byte)g.Average(c => c.R), (byte)g.Average(c => c.G), (byte)g.Average(c => c.B)), hash);
    }
    async Task<Details> Inspect(string file)
    {
        var info = await Task.Run(() => { var f = new FileInfo(Resolve(file)); f.Refresh(); return f; });
        if (metadata.TryGetValue(file, out var cached) && cached.Size == info.Length && cached.Stamp == info.LastWriteTimeUtc.Ticks) return cached;
        var thumb = thumbs.GetValueOrDefault(file) ?? await Thumb(file) ?? throw new IOException();
        var sf = await Windows.Storage.StorageFile.GetFileFromPathAsync(Video(file) ? await Workshop.Render(info.FullName, new(), 0, lib.Hardware, default) : info.FullName);
        int w, h; double duration = 0;
        if (Video(file)) { var v = await sf.Properties.GetVideoPropertiesAsync(); w = (int)v.Width; h = (int)v.Height; duration = v.Duration.TotalSeconds; }
        else { var p = await sf.Properties.GetImagePropertiesAsync(); w = (int)p.Width; h = (int)p.Height; }
        var (color, hash) = Analyze(thumb);
        return metadata[file] = new(info.Length, info.LastWriteTimeUtc.Ticks, w, h, duration, color, hash);
    }
    int colorToken;
    Color? derived;
    async void WallpaperColor(string file)
    {
        if (lib.Style != 4) return;
        int serial = ++colorToken;
        try { var data = await Inspect(file); if (serial == colorToken && lib.Style == 4) { derived = Safe(data.Tone); Palette(); } }
        catch (Exception e) { Log("Adaptive color", e.Message); }
    }
    void Explore()
    {
        OpenPage("Explore library");
        var height = Entry("0", 90); var mb = Entry("0", 90); var seconds = Entry("0", 90);
        int shape = 0; bool similar = false; Color? color = null;
        Section("Match all filters   ·   Zero removes a limit");
        Row("\uE7F4", "Minimum height", "Pixels", height);
        Choice("\uE8AB", "Orientation", "", new[] { "Any", "Landscape", "Portrait", "Square", "Ultrawide" }, 0, i => shape = i);
        Row("\uE8B7", "Maximum size", "Megabytes", mb);
        Row("\uE916", "Minimum duration", "Seconds", seconds);
        var tint = Btn("Choose color", () => { });
        tint.Click += (_, _) => { using var picker = new System.Windows.Forms.ColorDialog(); if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK) { color = Color.FromRgb(picker.Color.R, picker.Color.G, picker.Color.B); tint.Content = $"#{color.Value.R:X2}{color.Value.G:X2}{color.Value.B:X2}"; } };
        Row("\uE790", "Dominant color", "Find wallpapers with a similar palette.", Line(tint, Btn("Clear", () => { color = null; tint.Content = "Choose color"; })));
        Switch("\uE8B9", "Visually similar pairs", "Compare thumbnail patterns. Review suggestions before removing anything.", false, b => similar = b);
        var status = Text("", 13, Muted);
        var run = PrimaryAction("Find wallpapers", async () =>
        {
            if (!double.TryParse(mb.Text, out var bytes) || !int.TryParse(height.Text, out var min) || !double.TryParse(seconds.Text, out var duration)) { status.Text = "Enter numbers for the limits."; return; }
            var matches = new List<string>(); int checkedCount = 0, missing = 0;
            foreach (var file in lib.Files.ToList())
            {
                if (!status.IsVisible) return;
                status.Text = $"Checking {++checkedCount} of {lib.Files.Count}";
                try
                {
                    var m = await Inspect(file);
                    if (m.Height < min || bytes > 0 && m.Size > bytes * 1048576 || m.Duration < duration) continue;
                    if (shape switch { 1 => m.Width <= m.Height, 2 => m.Width >= m.Height, 3 => m.Width != m.Height, 4 => m.Width < 2 * m.Height, _ => false }) continue;
                    if (color is Color c && Math.Abs(c.R - m.Tone.R) + Math.Abs(c.G - m.Tone.G) + Math.Abs(c.B - m.Tone.B) > 150) continue;
                    matches.Add(file);
                }
                catch { missing++; }
            }
            if (!status.IsVisible) return;
            if (similar) matches = matches.Where(a => matches.Any(b => a != b && System.Numerics.BitOperations.PopCount(metadata[a].Fingerprint ^ metadata[b].Fingerprint) <= 6)).ToList();
            BrowseSet(similar ? "Similar wallpapers" : "Search results", matches);
            Say($"{matches.Count} results    ·    {missing} unavailable");
        });
        Tabs.Children.Add(Line(run, status));
    }
}
