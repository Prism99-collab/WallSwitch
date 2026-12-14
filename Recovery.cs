using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static WallSwitch.Library;

namespace WallSwitch;

public partial class MainWindow
{
    Dictionary<string, Rotation>? undo;
    Dictionary<string, Rotation> Snapshot() => lib.Displays.Append(new("", lib)).ToDictionary(x => x.Key, x =>
    {
        var source = x.Value;
        var copy = source.Copy();
        copy.Independent = source.Independent;
        copy.Queued = source.Queued; copy.OrderAnchor = source.OrderAnchor;
        copy.Running = source.Running;
        copy.Remaining = source.Remaining.ToList();
        copy.Left = source.Running ? source.Due - DateTime.UtcNow : source.Left;
        foreach (var entry in source.History.Reverse()) copy.History.Push(entry);
        return copy;
    });
    async void UndoChange()
    {
        if (undo == null || restoring || syncing || lib.Busy || lib.Displays.Values.Any(x => x.Busy)) { Say("No change ready to undo."); return; }
        var previous = undo;
        restoring = true;
        try
        {
            foreach (var (key, old) in previous.OrderBy(x => x.Key == ""))
            {
                if (key != "" && !connected.ContainsKey(key)) continue;
                Rotation current = key == "" ? lib : lib.Displays[key];
                if ((key == "" || old.Independent) && old.Current != null &&
                   (current.Current != old.Current || current.Independent != old.Independent || current.Fit != old.Fit || current.VideoFit != old.VideoFit))
                {
                    var fits = (current.Fit, current.VideoFit);
                    current.Fit = old.Fit; current.VideoFit = old.VideoFit;
                    if (!await Change(key, old.Current, false)) { (current.Fit, current.VideoFit) = fits; return; }
                }
                if (key == "" && old.Current == null) EndLive();
                if (key != "" && !old.Independent) Unpin(connected[key].DeviceName);
                current.Current = old.Current; current.Independent = old.Independent;
                current.Playlist = old.Playlist; current.Minutes = old.Minutes;
                current.Randomize = old.Randomize; current.OnlyStars = old.OnlyStars;
                current.Transition = old.Transition; current.Duration = old.Duration; current.Fps = old.Fps; current.Sound = old.Sound; current.Curve = old.Curve; current.FadeColor = old.FadeColor; current.Fit = old.Fit; current.VideoFit = old.VideoFit; current.Countdown = old.Countdown;
                current.Queued = old.Queued; current.OrderAnchor = old.OrderAnchor;
                current.Remaining = old.Remaining; current.History.Clear();
                foreach (var f in old.History.Reverse()) current.History.Push(f);
                current.Reset(); current.Running = old.Running;
                if (old.Running) current.Due = DateTime.UtcNow + old.Left; else current.Left = old.Left;
            }
            undo = null; Say("Restored previous display assignments.");
        }
        finally { restoring = false; Playback(); Controls(); SyncPreview(); UpdateGlass(); Save(); }
    }

    readonly Queue<string> recent = new();
    readonly object logLock = new();
    void Log(string area, string detail)
    {
        if (!lib.Logs) return;
        var line = $"{DateTime.Now:HH:mm:ss}   {area}   ·   {detail.ReplaceLineEndings(" ")}";
        if (line.Length > 400) line = line[..400];
        recent.Enqueue(line); if (recent.Count > 64) recent.Dequeue();
        _ = Task.Run(() =>
        {
            lock (logLock) try
                {
                    Directory.CreateDirectory(Root);
                    var file = Path.Combine(Root, "playback.log");
                    if (new FileInfo(file) is { Exists: true, Length: > 131072 }) File.Move(file, file + ".old", true);
                    File.AppendAllText(file, line + Environment.NewLine);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        });
    }
    void Diagnostics()
    {
        OpenPage("Diagnostics");
        Tabs.Children.Add(Btn("Refresh", Diagnostics));
        using var process = Process.GetCurrentProcess();
        int players = pins.Values.Append(live).Count(w => w?.Content is VideoSurface { Still: null }) + (Movie.Source == null ? 0 : 1);
        Section($"{process.WorkingSet64 / 1048576} MB in memory    ·    {players} video players    ·    {process.HandleCount} handles");
        foreach (var (id, screen) in connected)
        {
            var session = Effective(id);
            Row("\uE7F4", NameOf(id) + (screen.Primary ? "   ·   Primary" : ""), $"{screen.Bounds.Width} × {screen.Bounds.Height}    ·    {(session == lib ? "Shared" : "Independent")}    ·    {Path.GetFileName(session.Current)}", Btn("Displays", () => Displays(this, new())));
        }
        Section("Playback history");
        var logs = Path.Combine(Root, "playback.log");
        IEnumerable<string> entries = recent.Reverse();
        try { if (File.Exists(logs)) entries = File.ReadLines(logs).TakeLast(64).Reverse().ToList(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        foreach (var item in entries)
        {
            var t = Text(item, 13, Muted); t.ToolTip = item; t.Margin = new Thickness(0, 4, 0, 4); Rows.Children.Add(t);
        }
    }
}
