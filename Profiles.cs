using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text.Json;
using System.IO;

namespace WallSwitch;

public record Scene(Dictionary<string, Rotation> Screens, bool Span, int Volume);
public record Rule(string Profile, int Trigger, string Condition, int Days);
public partial class Library
{
    public Dictionary<string, Scene> Scenes { get; set; } = new();
    public List<Rule> Rules { get; set; } = new();
    public bool Automation { get; set; }
    public bool Forecast { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}
public partial class MainWindow
{
    static readonly HttpClient weatherClient = new() { Timeout = TimeSpan.FromSeconds(10) };
    DateTime forecastDue;
    string? weather;
    int sunrise = -1, sunset = -1;
    async void Forecast()
    {
        if (!lib.Forecast || testing || DateTime.UtcNow < forecastDue) return;
        forecastDue = DateTime.UtcNow.AddMinutes(30);
        var coords = (lib.Latitude, lib.Longitude);
        try
        {
            var url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={coords.Latitude:F3}&longitude={coords.Longitude:F3}&current=temperature_2m,weather_code&daily=sunrise,sunset&timezone=auto&forecast_days=1&timeformat=unixtime");
            using var doc = JsonDocument.Parse(await weatherClient.GetStringAsync(url));
            if (!lib.Forecast || coords != (lib.Latitude, lib.Longitude)) return;
            var root = doc.RootElement;
            var current = root.GetProperty("current");
            int Solar(string name) => (int)DateTimeOffset.FromUnixTimeSeconds(root.GetProperty("daily").GetProperty(name)[0].GetInt64()).LocalDateTime.TimeOfDay.TotalMinutes;
            sunrise = Solar("sunrise"); sunset = Solar("sunset");
            weather = current.GetProperty("weather_code").GetInt32() switch { 0 => "Clear", <= 3 => "Cloudy", <= 48 => "Fog", <= 67 => "Rain", <= 77 => "Snow", <= 82 => "Rain", <= 86 => "Snow", _ => "Storm" };
            widgets.Weather = $"{current.GetProperty("temperature_2m").GetDouble():0}°   {weather}   ·   Open-Meteo";
        }
        catch (Exception e) { weather = null; sunrise = sunset = -1; widgets.Weather = "Forecast unavailable"; Log("Forecast", e.GetType().Name); }
    }
    void WeatherSettings()
    {
        var lat = Entry(lib.Latitude.ToString(), 84); var lon = Entry(lib.Longitude.ToString(), 84);
        Row("\uE753", "Location", "Latitude and longitude. Use coordinates in your Windows time zone.", Line(lat, lon, Btn("Save", () =>
        {
            if (double.TryParse(lat.Text, out var a) && double.TryParse(lon.Text, out var b) && a is >= -90 and <= 90 && b is >= -180 and <= 180) { lib.Latitude = a; lib.Longitude = b; forecastDue = default; Save(); Forecast(); ImportStatus.Text = "Location saved."; } else ImportStatus.Text = "Check the coordinates.";
        })));
        Switch("\uE753", "Online forecast & daylight", "Send coordinates to Open-Meteo every 30 minutes for weather, sunrise and sunset. Off by default.", lib.Forecast, b =>
        {
            lib.Forecast = b; weather = null; sunrise = sunset = -1; widgets.Weather = ""; forecastDue = default; Forecast();
        });
    }
    static readonly string[] triggers = { "At time", "Sunrise", "Sunset", "Weather", "Foreground app", "Connected displays" };
    static readonly string[] days = { "Every day", "Weekdays", "Weekends" };
    string? automaticScene;
    Scene? resumeScene;
    DateTime nextEvaluation;
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out uint id);
    string ForegroundApp()
    {
        try { if (GetWindowThreadProcessId(GetForegroundWindow(), out var id) == 0) return ""; using var app = Process.GetProcessById((int)id); return app.ProcessName; } catch { return ""; }
    }
    string SetupKey() => string.Join("|", connected.Keys.Order());
    internal static string? ResolveRule(IEnumerable<Rule> rules, DateTime now, string foreground, string? sky, int rise, int dusk, string setup)
    {
        string? fallback = null; int latest = int.MinValue;
        for (int offset = 0; offset <= 7; offset++)
        {
            var date = now.Date.AddDays(-offset);
            bool weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            foreach (var r in rules)
            {
                if ((r.Days == 1 && weekend) || (r.Days == 2 && !weekend)) continue;
                if (offset == 0)
                {
                    if (r.Trigger == 4 && string.Equals(foreground, Path.GetFileNameWithoutExtension(r.Condition), StringComparison.OrdinalIgnoreCase)) return r.Profile;
                    if (r.Trigger == 3 && string.Equals(sky, r.Condition, StringComparison.OrdinalIgnoreCase)) return r.Profile;
                    if (r.Trigger == 5 && setup == r.Condition) return r.Profile;
                }
                int at = r.Trigger switch { 0 when TimeOnly.TryParseExact(r.Condition, "HH:mm", out var t) => t.Hour * 60 + t.Minute, 1 => rise, 2 => dusk, _ => -1 };
                if (at < 0) continue;
                int score = at - offset * 1440;
                if (score <= now.TimeOfDay.TotalMinutes && score >= latest) { latest = score; fallback = r.Profile; }
            }
        }
        return fallback;
    }
    Scene CaptureScene() => new(Snapshot(), lib.Span, lib.Volume);
    async Task<bool> UseScene(Scene scene, bool undoing = false)
    {
        if (exiting || restoring || syncing || lib.Busy || lib.Displays.Values.Any(r => r.Busy)) return false;
        var prior = CaptureScene();
        var layers = new Dictionary<string, DesktopHost.Pending>();
        using var cancellation = new System.Threading.CancellationTokenSource();
        sceneRequest = cancellation;
        restoring = true;
        try
        {
            // Prepare every surface at alpha zero. Keep all current windows and
            // all session state until even the last decoder has produced a frame.
            var targets = scene.Screens.Where(x => x.Key == "" || connected.ContainsKey(x.Key))
                .OrderBy(x => x.Key != "").ToArray();
            foreach (var (id, desired) in targets)
            {
                if (id != "" && !desired.Independent || desired.Current == null) continue;
                var behind = id == "" && connected.Keys.Any(k => !scene.Screens.ContainsKey(k)) ? LastPin() : 0;
                layers.Add(id, await PrepareLayer(id, desired.Current, desired, scene.Span, behind, cancellation.Token));
            }
            var primary = connected.FirstOrDefault(x => x.Value.Primary).Key ?? "";
            if (!layers.ContainsKey(primary)) primary = "";
            async Task Reveal(string id, DesktopHost.Pending layer)
            {
                await layer.Reveal(id == primary ? surface => StageGlass(surface, layer.Path) : null);
            }
            await Task.WhenAll(layers.Select(pair => Reveal(pair.Key, pair.Value)));
            cancellation.Token.ThrowIfCancellationRequested();
            foreach (var layer in layers.Values) layer.Validate();

            lib.Span = scene.Span; lib.Volume = scene.Volume;
            foreach (var (id, desired) in targets)
            {
                if (layers.TryGetValue(id, out var layer)) InstallLayer(id, layer, desired.Fit);
                else if (id == "") EndLive();
                else Unpin(connected[id].DeviceName);
                var session = id == "" ? lib : lib.Displays[id];
                session.Restore(desired, undoing);
            }
            draftDisplay = null;
            FinishGlass(true);
            undo = undoing ? null : prior;
            if (Effective(primary).Current is string current) WallpaperColor(current);
            Save();
            return true;
        }
        catch (Exception e) { Log("Profile", e.Message); Say(e.Message); return false; }
        finally
        {
            FinishGlass(false);
            foreach (var layer in layers.Values) layer.Dispose();
            sceneRequest = null; restoring = false;
            if (!exiting) { Controls(); SyncPreview(); UpdateGlass(); Playback(); }
        }
    }
    System.Threading.CancellationTokenSource? sceneRequest;
    async void EvaluateRules()
    {
        if (testing || restoring || exiting || syncing || DateTime.UtcNow < nextEvaluation) return;
        nextEvaluation = DateTime.UtcNow.AddSeconds(3);
        Forecast();
        if (!lib.Automation && automaticScene == null) return;
        var name = lib.Automation ? ResolveRule(lib.Rules, DateTime.Now, lib.Rules.Any(r => r.Trigger == 4) ? ForegroundApp() : "", weather, sunrise, sunset, SetupKey()) : null;
        if (name == automaticScene) return;
        if (name != null && lib.Scenes.TryGetValue(name, out var scene))
        {
            resumeScene ??= CaptureScene();
            if (await UseScene(scene)) automaticScene = name;
            else nextEvaluation = DateTime.UtcNow.AddMinutes(1);
        }
        else if (resumeScene != null && await UseScene(resumeScene)) { resumeScene = null; automaticScene = null; }
    }
    void Profiles()
    {
        OpenPage("Profiles & schedules");
        var name = Entry("My desktop", 200);
        Tabs.Children.Add(Line(name, PrimaryAction("Save current setup", () =>
        {
            var key = name.Text.Trim(); if (key.Length == 0) return;
            if (lib.Scenes.ContainsKey(key) && MessageBox.Show(this, "Replace this saved setup?", key, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var saved = CaptureScene();
            foreach (var screen in saved.Screens.Values) screen.QueueNext(null);
            lib.Scenes[key] = saved; Save(); Profiles();
        }), Text("Includes connected displays, playlists, audio and framing.", 13, Muted)));
        Section("Desktop profiles");
        foreach (var (title, scene) in lib.Scenes)
        {
            Row("\uE7F4", title, scene.Screens.Count(x => x.Value.Independent) + " independent displays   ·   " + Path.GetFileName(scene.Screens[""].Current), Line(
                Btn("Apply", async () => { if (await UseScene(scene)) Back(this, new()); else ImportStatus.Text = Status.Text; }),
                Btn("Remove", () => { if (MessageBox.Show(this, "Remove this profile and its rules?", title, MessageBoxButton.YesNo) == MessageBoxResult.Yes) { lib.Scenes.Remove(title); lib.Rules.RemoveAll(r => r.Profile == title); Save(); Profiles(); } })));
        }
        Section("Automation");
        Switch("\uE916", "Enable scheduling", "Rules run locally. App, weather and display matches take priority over the latest scheduled time.", lib.Automation, b => { lib.Automation = b; nextEvaluation = default; });
        if (lib.Scenes.Count > 0)
        {
            var names = lib.Scenes.Keys.ToArray(); int profile = 0, trigger = 0, day = 0;
            var value = Entry("08:00", 180);
            Choice("\uE7F4", "Profile", "Choose the setup to activate.", names, 0, i => profile = i);
            Choice("\uE823", "When", "Use a 24-hour time, weather category or process name. Display rules remember this monitor setup.", triggers, 0, i => { trigger = i; value.IsEnabled = i is 0 or 3 or 4; value.Text = i switch { 0 => "08:00", 3 => "Rain", 4 => "notepad", _ => "" }; });
            Choice("\uE787", "Days", "", days, 0, i => day = i);
            Row("\uE710", "Condition", "Weather categories include Clear, Cloudy, Rain, Snow, Fog and Storm.", Line(value, Btn("Add rule", () =>
            {
                string condition = trigger == 5 ? SetupKey() : value.Text.Trim();
                if (trigger == 0 && !TimeOnly.TryParseExact(condition, "HH:mm", out _) || trigger is 3 or 4 && condition == "") { ImportStatus.Text = "Check the condition."; return; }
                lib.Rules.Add(new(names[profile], trigger, condition, day)); Save(); Profiles();
            })));
        }
        foreach (var rule in lib.Rules) Row("\uE823", rule.Profile, days[rule.Days] + "   ·   " + triggers[rule.Trigger] + "   " + (rule.Trigger == 5 ? "Saved layout" : rule.Condition), Btn("Remove", () => { lib.Rules.Remove(rule); Save(); Profiles(); }));
        Section("Weather & daylight");
        WeatherSettings();
    }
}
