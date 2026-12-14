using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using static WallSwitch.Library;

namespace WallSwitch;

public sealed record Grade
{
    public double Zoom { get; set; } = 1;
    public double X { get; set; } = .5;
    public double Y { get; set; } = .5;
    public double Light { get; set; }
    public double Contrast { get; set; } = 1;
    public double Saturation { get; set; } = 1;
    public double Warmth { get; set; }
    public int Blur { get; set; }
    public bool Mirror { get; set; }
    public bool Flip { get; set; }
    public bool Vignette { get; set; }
    public double Start { get; set; }
    public double End { get; set; }
    public double Speed { get; set; } = 1;
    public string Filters(bool video, int fps, int preview = 0)
    {
        var filters = new List<string>();
        if (preview > 0) filters.Add("scale=" + preview + ":-2");
        static string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        if (Zoom > 1)
        {
            var z = N(Math.Clamp(Zoom, 1, 5));
            filters.Add($"crop=iw/{z}:ih/{z}:(iw-ow)*{N(X)}:(ih-oh)*{N(Y)}");
            filters.Add($"scale=round(iw*{z}/2)*2:round(ih*{z}/2)*2:flags=lanczos");
        }
        if (Mirror) filters.Add("hflip");
        if (Flip) filters.Add("vflip");
        if (Light != 0 || Contrast != 1 || Saturation != 1) filters.Add($"eq=brightness={N(Light)}:contrast={N(Contrast)}:saturation={N(Saturation)}");
        if (Warmth != 0) filters.Add($"colorbalance=rm={N(Warmth)}:bm={N(-Warmth)}");
        if (Blur > 0) filters.Add("gblur=sigma=" + Math.Clamp(Blur, 1, 32));
        if (Vignette) filters.Add("vignette");
        if (video)
        {
            if (fps > 0) filters.Add("fps=" + Math.Clamp(fps, 10, 120));
            filters.Add("pad=ceil(iw/2)*2:ceil(ih/2)*2");
        }
        return string.Join(",", filters);
    }
}
internal static class Workshop
{
    static readonly SemaphoreSlim jobs = new(1);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> probes = new();
    internal static async Task<bool> Run(string exe, IEnumerable<string> args, CancellationToken token)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start) ?? throw new IOException("Could not start FFmpeg.");
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromMinutes(20), token); }
        catch { if (!process.HasExited) process.Kill(); await process.WaitForExitAsync(); throw; }
        await errors;
        return process.ExitCode == 0;
    }
    static async Task<bool> NeedsConversion(string path, string key, CancellationToken token)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is ".mkv" or ".webm" or ".gif" or ".hevc" or ".av1") return true;
        if (probes.TryGetValue(key, out var value)) return value;
        var dir = Path.GetDirectoryName(CompatibleVideo.Tool());
        if (dir == null || !File.Exists(Path.Combine(dir, "ffprobe.exe"))) return false;
        var start = new ProcessStartInfo(Path.Combine(dir, "ffprobe.exe")) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var arg in new[] { "-v", "error", "-protocol_whitelist", "file", "-select_streams", "v:0", "-show_entries", "stream=codec_name", "-of", "csv=p=0", path }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        try
        {
            string result = (await process.StandardOutput.ReadToEndAsync(token).WaitAsync(TimeSpan.FromSeconds(10), token)).Trim();
            if (probes.Count >= 1024) probes.Clear();
            return probes[key] = result is "hevc" or "av1" or "vp9" or "vp8";
        }
        finally { if (!process.HasExited) process.Kill(); }
    }
    internal static Task<string> Render(string path, Grade edit, int fps, bool hardware, CancellationToken token, int preview = 0, bool force = false) => Task.Run(async () =>
    {
        bool movie = Video(path), video = movie && preview == 0;
        if (!movie && edit == new Grade() && preview == 0) return path;
        var source = new FileInfo(path);
        string id = $"{path}|{source.LastWriteTimeUtc.Ticks}|{source.Length}";
        var filters = edit.Filters(video, fps, preview);
        if (video && !force && fps == 0 && (edit with { Speed = 1 }) == new Grade() && !await NeedsConversion(path, id, token))
            return await CompatibleVideo.Prepare(path, token);
        if (edit.End > 0 && edit.End <= edit.Start) throw new IOException("End time must be after start time.");
        var exe = CompatibleVideo.Tool() ?? throw new IOException("Install FFmpeg for Studio and extended formats.");
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id + JsonSerializer.Serialize(edit) + filters)));
        var dir = Directory.CreateDirectory(Path.Combine(Root, preview > 0 ? "Proofs" : "Renders"));
        var output = Path.Combine(dir.FullName, key + (video ? ".mp4" : ".png"));
        if (File.Exists(output)) return output;
        await jobs.WaitAsync(token);
        var temp = output + ".tmp" + Path.GetExtension(output);
        try
        {
            if (File.Exists(output)) return output;
            async Task<bool> Encode(bool gpu)
            {
                var threads = Math.Clamp(Environment.ProcessorCount / 3, 1, 4).ToString(CultureInfo.InvariantCulture);
                var args = new List<string> { "-v", "error", "-nostdin", "-y", "-protocol_whitelist", "file", "-threads", threads, "-filter_threads", threads };
                if (gpu) args.AddRange(new[] { "-hwaccel", "auto" });
                if (movie && edit.Start > 0) args.AddRange(new[] { "-ss", edit.Start.ToString(CultureInfo.InvariantCulture) });
                args.AddRange(new[] { "-i", path, "-map", "0:v:0", "-map_metadata", "-1" });
                if (video && edit.End > 0) args.AddRange(new[] { "-t", (edit.End - edit.Start).ToString(CultureInfo.InvariantCulture) });
                if (filters.Length > 0) args.AddRange(new[] { "-vf", filters });
                if (video) args.AddRange(new[] { "-map", "0:a:0?", "-c:a", "aac", "-c:v", "libx264", "-preset", "veryfast", "-crf", "16", "-pix_fmt", "yuv420p", "-movflags", "+faststart" });
                else args.AddRange(new[] { "-frames:v", "1", "-update", "1" });
                args.AddRange(new[] { "-threads", threads, temp });
                return await Run(exe, args, token) && File.Exists(temp) && new FileInfo(temp).Length > 0;
            }
            if (!(video && hardware && await Encode(true)) && !await Encode(false)) throw new IOException("Unable to render this source. Check the file and trim range.");
            File.Move(temp, output, true);
            long bytes = 0;
            foreach (var f in dir.GetFiles().OrderByDescending(f => f.LastWriteTimeUtc))
            {
                bytes += f.Length;
                if (bytes > (preview > 0 ? 48000000L : 4000000000L) && f.FullName != output) try { f.Delete(); } catch (IOException) { }
            }
            return output;
        }
        finally { jobs.Release(); try { File.Delete(temp); } catch (IOException) { } }
    }, token);
}

public partial class MainWindow
{
    CancellationTokenSource? proofRequest;
    TextBox Entry(string initial, int width = 180) => new() { Text = initial, Width = width, Height = 36, Background = ControlFill, Foreground = this.Foreground, CaretBrush = this.Foreground, Padding = new Thickness(8, 4, 8, 4), VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0) };
    StackPanel Line(params FrameworkElement[] elements)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var el in elements) { el.Margin = new Thickness(0, 0, 8, 0); p.Children.Add(el); }
        return p;
    }
    Button PrimaryAction(string label, Action action)
    {
        var b = Btn(label, action); b.Style = (Style)Resources["Primary"]; b.Height = 40; return b;
    }
    void Studio(string file, Grade? reset = null)
    {
        OpenPage("Wallpaper Studio");
        var g = (reset ?? lib.Edits.GetValueOrDefault(file) ?? new Grade()) with { };
        var proof = new Image { Stretch = Stretch.Uniform, Cursor = Cursors.SizeAll, Height = 272 };
        var note = Text(Path.GetFileName(file), 13, Muted);
        var preview = new Border { Background = Ink("#101117"), CornerRadius = new CornerRadius(12), Child = proof, Padding = new Thickness(8) };
        ProofWidth.Width = new GridLength(.9, GridUnitType.Star);
        note.Margin = new Thickness(0, 12, 0, 0); note.TextWrapping = TextWrapping.Wrap;
        ProofPanel.Children.Add(preview); ProofPanel.Children.Add(note);
        var hint = Text("The preview uses a reduced still. Apply renders the full file locally, which can take time for videos.", 13, Muted);
        hint.TextWrapping = TextWrapping.Wrap; hint.Margin = new Thickness(0, 16, 0, 0); ProofPanel.Children.Add(hint);
        async void Proof()
        {
            proofRequest?.Cancel(); proofRequest?.Dispose(); proofRequest = new();
            var token = proofRequest.Token;
            try
            {
                await Task.Delay(220, token);
                var path = await Workshop.Render(Resolve(file), g with { }, 0, false, token, 720);
                var img = await Task.Run(() => Read(path, 720), token);
                if (token.IsCancellationRequested) return;
                proof.Source = img; note.Text = Path.GetFileName(file) + "    ·    Drag to frame after zooming";
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { note.Text = e.Message; }
        }
        void Level(string label, double min, double max, double step, double initial, Action<double> set)
        {
            var slider = new Slider { Width = 168, Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, Value = initial };
            var readout = Text(initial.ToString("0.##"), 14, Accent, true); readout.Width = 64;
            slider.ValueChanged += (_, _) => { set(slider.Value); readout.Text = slider.Value.ToString("0.##"); Proof(); };
            Row("\uE9E9", label, "", Line(slider, readout));
        }
        Point? drag = null;
        proof.MouseLeftButtonDown += (_, e) => { drag = e.GetPosition(proof); proof.CaptureMouse(); };
        proof.MouseMove += (_, e) =>
        {
            if (drag is not Point start || g.Zoom <= 1) return; var now = e.GetPosition(proof);
            g.X = Math.Clamp(g.X + (start.X - now.X) / Math.Max(1, proof.ActualWidth * (g.Zoom - 1)), 0, 1);
            g.Y = Math.Clamp(g.Y + (start.Y - now.Y) / Math.Max(1, proof.ActualHeight * (g.Zoom - 1)), 0, 1);
            drag = now; Proof();
        };
        proof.MouseLeftButtonUp += (_, _) => { drag = null; proof.ReleaseMouseCapture(); };
        Tabs.Children.Add(Line(PrimaryAction("Save & apply", async () =>
        {
            if (g.End > 0 && g.End <= g.Start) { note.Text = "End must be after start."; return; }
            var id = targetId;
            lib.Edits[file] = g with { }; Save(); note.Text = "Preparing original resolution…";
            if (await Change(id, file, syncAll: id == "")) { if (!lib.Files.Contains(file)) { lib.Files.Add(file); Save(); Refresh(); } if (ProofPanel.Children.Contains(preview)) Back(this, new()); } else note.Text = Status.Text;
        }), Btn("Save preset", () => { lib.Edits[file] = g with { }; Save(); note.Text = "Preset saved for this wallpaper."; }),
        Btn("Center", () => { g.X = g.Y = .5; Proof(); }), Btn("Reset", () => Studio(file, new Grade())), Text(NameOf(targetId), 13, Muted)));
        Level("Zoom", 1, 4, .05, g.Zoom, v => g.Zoom = v);
        if (Video(file))
        {
            Section("Video   ·   Seconds from the start");
            Level("Speed", .25, 2, .05, g.Speed, v => g.Speed = v);
            var begin = Entry(g.Start.ToString(), 68); var end = Entry(g.End.ToString(), 68);
            void Time() { if (double.TryParse(begin.Text, out var a) && double.TryParse(end.Text, out var b) && a >= 0 && b >= 0 && double.IsFinite(a + b)) { g.Start = a; g.End = b; Proof(); } else note.Text = "Enter valid seconds."; }
            begin.TextChanged += (_, _) => Time(); end.TextChanged += (_, _) => Time();
            Row("\uE714", "Trim range", "End at zero plays to the end.", Line(Text("Start"), begin, Text("End"), end));
        }
        Section("Color & finish");
        Level("Brightness", -.5, .5, .01, g.Light, v => g.Light = v);
        Level("Contrast", .2, 2, .05, g.Contrast, v => g.Contrast = v);
        Level("Saturation", 0, 2, .05, g.Saturation, v => g.Saturation = v);
        Level("Temperature", -.4, .4, .01, g.Warmth, v => g.Warmth = v);
        Level("Blur", 0, 25, 1, g.Blur, v => g.Blur = (int)v);
        Switch("\uE790", "Vignette", "Darken edges", g.Vignette, v => { g.Vignette = v; Proof(); });
        Switch("\uE8AB", "Mirror", "Horizontal", g.Mirror, v => { g.Mirror = v; Proof(); });
        Switch("\uE8AB", "Flip", "Vertical", g.Flip, v => { g.Flip = v; Proof(); });
        Proof();
    }
}
