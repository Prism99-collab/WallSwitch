using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using Windows.Media.Control;
using Forms = System.Windows.Forms;
namespace WallSwitch;

public record Gadget(int Kind)
{
    public int X { get; set; } = 8;
    public int Y { get; set; } = 10;
    public int Size { get; set; } = 36;
    public string Color { get; set; } = "#FFFFFF";
    public string Caption { get; set; } = "Stay curious";
}
public partial class Library
{
    public List<Gadget> Widgets { get; set; } = new();
}
internal sealed class WidgetState
{
    internal List<Gadget> Items = new();
    internal string Weather = "", Track = "", Stats = "";
    internal readonly Queue<float> Peaks = new();
    internal void Draw(DrawingContext dc, Rect viewport)
    {
        foreach (var item in Items)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(item.Color));
            double size = Math.Clamp(item.Size, 12, 120);
            string line = item.Kind switch
            {
                0 => DateTime.Now.ToString("HH:mm"),
                1 => DateTime.Now.ToString("dddd, d MMMM"),
                2 => item.Caption,
                3 => Weather,
                4 => Track,
                5 => Stats,
                6 => Forms.SystemInformation.PowerStatus.BatteryLifePercent is float p && p >= 0 && p <= 1 ? $"Battery   {p:P0}" : "AC power",
                _ => ""
            };
            var text = new FormattedText(line, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), size, brush, 1) { MaxTextWidth = Math.Max(1, viewport.Width * .9), MaxLineCount = 2, Trimming = TextTrimming.CharacterEllipsis };
            double width = item.Kind == 7 ? size * 4 : item.Kind == 8 ? size * 7 : text.Width;
            double height = item.Kind == 7 ? size * 4 : item.Kind == 8 ? size * 2 : text.Height;
            double x = viewport.X + Math.Max(0, viewport.Width - width) * item.X / 100d, y = viewport.Y + Math.Max(0, viewport.Height - height) * item.Y / 100d;
            dc.PushClip(new RectangleGeometry(viewport));
            if (item.Kind == 7)
            {
                var center = new Point(x + size * 2, y + size * 2);
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), new Pen(brush, 2), center, size * 1.94, size * 1.94);
                void Hand(double hour, double len, double weight)
                {
                    var a = hour * Math.PI * 2;
                    dc.DrawLine(new Pen(brush, weight), center, new Point(center.X + Math.Sin(a) * size * len, center.Y - Math.Cos(a) * size * len));
                }
                var now = DateTime.Now; Hand((now.Hour + now.Minute / 60d) / 12, 1.02, 4); Hand(now.Minute / 60d, 1.56, 2);
            }
            else if (item.Kind == 8)
            {
                int j = 0; foreach (var peak in Peaks) { var h = Math.Max(2, height * peak); dc.DrawRoundedRectangle(brush, null, new Rect(x + j++ * width / 32, y + (height - h) / 2, width / 48, h), 2, 2); }
            }
            else if (line.Length > 0)
            {
                text.SetForegroundBrush(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0))); dc.DrawText(text, new Point(x + 1, y + 2));
                text.SetForegroundBrush(brush); dc.DrawText(text, new Point(x, y));
            }
            dc.Pop();
        }
    }
}
internal sealed class Sensors : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source, nint data, out nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(nint query, string path, nint data, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out Value value);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, nint buffer);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);
    [StructLayout(LayoutKind.Sequential)] struct Value { public uint Status; public double Reading; }
    [StructLayout(LayoutKind.Sequential)] struct Item { public nint Name; public Value Data; }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Enumerator
    {
        void Skip(); void GetDefaultAudioEndpoint(int flow, int role, out Device device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Device
    {
        void Activate(ref Guid guid, int context, nint args, [MarshalAs(UnmanagedType.Interface)] out Meter meter);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface Meter { void GetPeakValue(out float value); }
    Meter? meter;
    long retryAudio;
    nint query, cpu, ram, gpu;
    public float Peak()
    {
        try
        {
            if (meter == null)
            {
                if (Environment.TickCount64 < retryAudio) return 0;
                var enumerator = (Enumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
                try
                {
                    enumerator.GetDefaultAudioEndpoint(0, 0, out var device);
                    try { var id = typeof(Meter).GUID; device.Activate(ref id, 23, 0, out meter); }
                    finally { Marshal.ReleaseComObject(device); }
                }
                finally { Marshal.ReleaseComObject(enumerator); }
            }
            meter.GetPeakValue(out var value); return value;
        }
        catch
        {
            if (meter != null) Marshal.ReleaseComObject(meter);
            meter = null; retryAudio = Environment.TickCount64 + 5000;
            return 0;
        }
    }
    public string Stats()
    {
        if (query == 0)
        {
            if (PdhOpenQueryW(null, 0, out query) != 0) { query = 0; return "Counters unavailable"; }
            if (PdhAddEnglishCounterW(query, @"\Processor(_Total)\% Processor Time", 0, out cpu) != 0) cpu = 0;
            if (PdhAddEnglishCounterW(query, @"\Memory\Available MBytes", 0, out ram) != 0) ram = 0;
            if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", 0, out gpu) != 0) gpu = 0;
        }
        if (PdhCollectQueryData(query) != 0) return "Counters unavailable";
        string Read(nint c, string suffix) => c != 0 && PdhGetFormattedCounterValue(c, 512, 0, out var value) == 0 ? $"{value.Reading:0}{suffix}" : "—";
        string graphics = "—";
        uint bytes = 0;
        if (gpu != 0) PdhGetFormattedCounterArrayW(gpu, 512, ref bytes, out _, 0);
        if (bytes > 0 && bytes < 16777216)
        {
            var buffer = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (PdhGetFormattedCounterArrayW(gpu, 512, ref bytes, out var count, buffer) == 0)
                {
                    double sum = 0;
                    for (int i = 0; i < count; i++)
                    {
                        var item = Marshal.PtrToStructure<Item>(buffer + i * Marshal.SizeOf<Item>());
                        if (item.Data.Status <= 1 && Marshal.PtrToStringUni(item.Name)?.EndsWith("engtype_3D") == true) sum += item.Data.Reading;
                    }
                    graphics = $"{Math.Min(100, sum):0}%";
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return $"CPU {Read(cpu, "%")}    GPU 3D {graphics}    Free RAM {Read(ram, " MB")}";
    }
    public void Dispose() { if (query != 0) PdhCloseQuery(query); query = 0; if (meter != null) Marshal.ReleaseComObject(meter); meter = null; }
}
public partial class MainWindow
{
    readonly WidgetState widgets = new();
    readonly Sensors sensors = new();
    readonly DispatcherTimer peakTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    readonly string[] kinds = { "Digital clock", "Date", "Custom text", "Weather", "Now playing", "System usage", "Battery", "Analog clock", "Audio visualizer" };
    bool musicBusy, statsBusy;
    DateTime nextSong;
    void RedrawWidgets()
    {
        foreach (var w in pins.Values.Append(live).Append(stillCover)) if (w?.Content is VideoSurface v) v.InvalidateVisual();
    }
    async void WidgetTick()
    {
        if (lib.Widgets.Count == 0) return;
        RedrawWidgets();
        if (!statsBusy && lib.Widgets.Any(x => x.Kind == 5))
        {
            statsBusy = true;
            try { widgets.Stats = await System.Threading.Tasks.Task.Run(sensors.Stats); } catch { widgets.Stats = "Counters unavailable"; } finally { statsBusy = false; if (exiting) sensors.Dispose(); }
        }
        if (!musicBusy && lib.Widgets.Any(x => x.Kind == 4) && DateTime.UtcNow >= nextSong)
        {
            musicBusy = true; nextSong = DateTime.UtcNow.AddSeconds(5);
            try
            {
                var session = (await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).GetCurrentSession();
                widgets.Track = "";
                if (session != null) { var m = await session.TryGetMediaPropertiesAsync(); widgets.Track = (m.Artist + "   " + m.Title).Trim(); }
            }
            catch { widgets.Track = ""; }
            finally { musicBusy = false; }
        }
    }
    async void ApplyWidgets()
    {
        widgets.Items = lib.Widgets;
        peakTimer.IsEnabled = widgets.Items.Any(x => x.Kind == 8) && lib.Animate && SystemParameters.ClientAreaAnimation;
        if (!waitingForDesktop && lib.Widgets.Count > 0 && live == null && stillCover == null && lib.Current != null && !lib.Busy) await Change("", lib.Current, false);
        RedrawWidgets(); Save();
    }
    void WidgetsPage()
    {
        OpenPage("Desktop widgets");
        var add = PrimaryAction("Add widget", () => { });
        add.Click += (_, _) => Options(add, kinds, i => { lib.Widgets.Add(new(i) { Y = 10 + lib.Widgets.Count * 13 % 80, Size = i is 4 or 5 ? 18 : 36 }); ApplyWidgets(); WidgetsPage(); });
        Tabs.Children.Add(Line(add, Text("Apply a wallpaper to show widgets behind your desktop icons.", 13, Muted)));
        foreach (var item in lib.Widgets.ToList())
        {
            Section(kinds[item.Kind]);
            Slider Level(int value, int low, int high, Action<int> update)
            {
                var s = new Slider { Width = 124, Minimum = low, Maximum = high, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true };
                s.ValueChanged += (_, _) => { update((int)s.Value); RedrawWidgets(); };
                s.LostMouseCapture += (_, _) => Save(); s.KeyUp += (_, _) => Save(); return s;
            }
            Row("\uE790", "Position and size", "Adjust on the desktop.", Line(Text("X"), Level(item.X, 0, 100, v => item.X = v), Text("Y"), Level(item.Y, 0, 100, v => item.Y = v), Text("Size"), Level(item.Size, 12, 96, v => item.Size = v),
            Btn("Color", () => { using var d = new Forms.ColorDialog(); if (d.ShowDialog() == Forms.DialogResult.OK) { item.Color = $"#{d.Color.R:X2}{d.Color.G:X2}{d.Color.B:X2}"; ApplyWidgets(); } }),
            Btn("Remove", () => { lib.Widgets.Remove(item); ApplyWidgets(); WidgetsPage(); })));
            if (item.Kind == 2) { var caption = Entry(item.Caption, 320); caption.TextChanged += (_, _) => { item.Caption = caption.Text; RedrawWidgets(); }; caption.LostFocus += (_, _) => Save(); Row("\uE8D2", "Text", "", caption); }
        }
        if (lib.Widgets.Any(x => x.Kind == 3)) WeatherSettings();
    }
}
