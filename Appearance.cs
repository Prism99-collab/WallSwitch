using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
namespace WallSwitch;

public partial class MainWindow
{
    readonly DispatcherTimer glassTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(90) };
    static readonly string[] colors = { "#C3B0FF", "#8BCEFF", "#93E0C3", "#FFBE94", "#FF98B8", "#FFD36A", "#F3F3F5", "#65DCE0" };
    static double Light(Color c)
    {
        static double L(double x) => x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        return .2126 * L(c.R / 255d) + .7152 * L(c.G / 255d) + .0722 * L(c.B / 255d);
    }
    static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);
    static Color Safe(Color c)
    {
        while (Light(c) < .47) c = Color.FromRgb((byte)(c.R + (255 - c.R) * .2), (byte)(c.G + (255 - c.G) * .2), (byte)(c.B + (255 - c.B) * .2));
        return c;
    }
    static SolidColorBrush Alpha(Color c, double opacity) { var b = new SolidColorBrush(c) { Opacity = opacity }; b.Freeze(); return b; }
    void Palette()
    {
        var fallback = colors[Math.Clamp(lib.Palette, 0, 3)];
        lib.Buttons ??= fallback; lib.Highlights ??= fallback;
        var button = Parse(lib.Buttons); var highlight = Safe(Parse(lib.Highlights));
        Resources["Accent"] = new SolidColorBrush(highlight);
        Resources["OverlayAccent"] = Resources["Accent"];
        Resources["ButtonColor"] = new SolidColorBrush(button);
        Resources["OnButton"] = Light(button) > .179 ? Brushes.Black : Brushes.White;
        Resources["Selection"] = Alpha(highlight, .15);
        double opacity = lib.Glass ? 1 - Math.Clamp(lib.Transparency, 0, 65) / 100d : 1;
        Resources["Rail"] = Alpha(Parse("#18191F"), opacity);
        Resources["Surface"] = Alpha(Parse("#21232C"), opacity);
        Wash.Background = lib.Glass ? Alpha(Parse(lib.Tint), Math.Clamp(lib.TintAmount, 0, 75) / 100d) : Brushes.Transparent;
        GlassLayers.Visibility = lib.Glass ? Visibility.Visible : Visibility.Collapsed;

        Wash.Opacity = Light(Parse(lib.Tint)) > .12 ? .12 : .72;
        ApplyLook();
        if (IsLoaded) { UpdateGlass(true); UpdateNav(); PaintCards(); Controls(); }
    }
    void Appearance()
    {
        Section("Window style");
        LookSettings();
        Section("Colors");
        void ColorRow(string title, string initial, Action<string> save)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var hex = new TextBox { Text = initial, Width = 88, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(7, 5, 7, 5), Background = ControlFill, Foreground = this.Foreground, CaretBrush = this.Foreground, BorderThickness = new Thickness(0), MaxLength = 7 };
            void ChangeColor(string value)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$")) { hex.Foreground = Brushes.Salmon; return; }
                hex.Foreground = Foreground; hex.Text = value.ToUpperInvariant(); save(hex.Text); Palette(); Save();
            }
            foreach (var swatch in colors)
            {
                var b = Btn("", () => ChangeColor(swatch)); b.ToolTip = swatch; b.Width = 28; b.MinHeight = 28; b.Height = 28; b.Background = Ink(swatch); b.Margin = new Thickness(0, 0, 6, 0); row.Children.Add(b);
            }
            row.Children.Add(hex);
            hex.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) ChangeColor("#" + hex.Text.TrimStart('#')); };
            hex.LostKeyboardFocus += (_, _) => ChangeColor("#" + hex.Text.TrimStart('#'));
            var pick = Btn("Pick", () =>
            {
                var current = Parse(title == "Buttons" ? lib.Buttons! : title == "Highlights" ? lib.Highlights! : lib.Tint);
                using var dialog = new Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B) };
                if (dialog.ShowDialog() == Forms.DialogResult.OK) ChangeColor($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
            }); pick.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(pick);
            Row("\uE790", title, title == "Highlights" ? "Highlight contrast adjusts to the theme." : "Choose a swatch or enter a HEX value.", row);
        }
        ColorRow("Buttons", lib.Buttons!, s => lib.Buttons = s); ColorRow("Highlights", lib.Highlights!, s => lib.Highlights = s); ColorRow("Glass tint", lib.Tint, s => lib.Tint = s);
        Section("Glass finish");
        void Level(string label, string help, int value, int max, Action<int> set)
        {
            var slider = new Slider { Width = 225, Minimum = 0, Maximum = max, Value = value, IsSnapToTickEnabled = true, TickFrequency = 1 };
            slider.ValueChanged += (_, _) => { set((int)slider.Value); Palette(); };
            slider.LostMouseCapture += (_, _) => Save(); slider.KeyUp += (_, _) => Save(); Row("\uE9E9", label, help, slider);
        }
        Level("Blur", "Soften the wallpaper beneath the controls.", lib.Blur, 32, v => lib.Blur = v);
        Level("Tint strength", "Blend the selected tint over the wallpaper.", lib.TintAmount, 75, v => lib.TintAmount = v);
        Level("Surface transparency", "Reveal more of the wallpaper through the panels.", lib.Transparency, 65, v => lib.Transparency = v);
        var reset = Btn("Restore defaults", () => { lib.Buttons = lib.Highlights = colors[0]; lib.Tint = "#252338"; lib.Blur = 16; lib.TintAmount = 42; lib.Transparency = 38; Palette(); Save(); Preferences(5); });
        reset.Style = (Style)Resources["Primary"]; Row("\uE777", "Reset colors and finish", "Keep the current window style.", reset);
    }
    string? glassFile;
    MediaPlayer? glassPlayer;
    bool glassBusy;
    int pressure, glassGeneration;
    DateTime coolUntil;
    void UpdateGlassMotion()
    {
        bool animate = glassPlayer != null && !InBackground && !exiting && !sessionLocked && lib.Glass &&
            lib.Animate && SystemParameters.ClientAreaAnimation && !BatteryPower && DateTime.UtcNow >= coolUntil &&
            pins.Values.Append(live).Any(win => win?.Content is VideoSurface { Paused: false } s && s.Player == glassPlayer);
        if (glassTimer.IsEnabled != animate) glassTimer.IsEnabled = animate;
    }
    void UpdateGlass(bool force = false)
    {
        if (!lib.Glass || !IsVisible || WindowState == WindowState.Minimized || exiting)
        {
            glassTimer.Stop(); glassPlayer = null; glassFile = null; glassGeneration++;
            if (!lib.Glass) Backdrop.Source = null; return;
        }
        var primary = Forms.Screen.PrimaryScreen;
        if (primary == null) return;
        string id = KeyFor(primary.DeviceName);
        var pin = pins.GetValueOrDefault(primary.DeviceName);
        var current = pin == null ? lib.Current : Effective(id).Current;
        if ((pin ?? stillCover)?.Content is VideoSurface { Still: not null, SourcePath: string rendered }) current = rendered;
        if (current == null) { glassTimer.Stop(); glassGeneration++; glassFile = null; glassPlayer = null; Backdrop.Source = null; return; }
        var player = (pin ?? live)?.Content is VideoSurface surface && surface.Still == null ? surface.Player : null;
        if (!force && glassFile == current && glassPlayer == player) return;
        glassGeneration++; glassFile = current; glassPlayer = player;
        UpdateGlassMotion();
        if (!force && current == stagedFile && Backdrop.Source != null) { stagedFile = null; return; }
        stagedFile = null; DrawGlass(true);
    }
    async void DrawGlass(bool force)
    {
        if (!lib.Glass || !IsVisible || WindowState == WindowState.Minimized || glassFile == null) return;
        if (stagingGlass) return;
        // Reading a video frame into CPU memory synchronizes with the renderer.
        // Let the library scroll first. Transitions still stage the incoming frame.
        if (!force && (glassBusy || Environment.TickCount64 - lastScroll < 180 ||
            DateTime.UtcNow < coolUntil || !lib.Animate || !SystemParameters.ClientAreaAnimation)) return;
        if (glassBusy) { int pending = glassGeneration; await Task.Delay(120); if (pending == glassGeneration) DrawGlass(true); return; }
        glassBusy = true;
        int gen = glassGeneration;
        try
        {
            var result = await GlassFrame(glassFile, glassPlayer);
            if (result == null || gen != glassGeneration || stagingGlass) return;
            Backdrop.Source = result;
        }
        catch (Exception) { coolUntil = DateTime.UtcNow.AddSeconds(20); }
        finally { glassBusy = false; }
    }
    string? stagedFile;
    bool stagingGlass;
    async Task<Action<double>?> StageGlass(VideoSurface surface, string file)
    {
        if (!lib.Glass || !IsVisible || WindowState == WindowState.Minimized) return null;
        stagingGlass = true;
        glassGeneration++;
        try
        {
            var frame = await GlassFrame(file, surface.Still == null ? surface.Player : null);
            if (frame == null) return null;
            stagedFile = file; IncomingGlass.Source = frame;
            return mix => IncomingGlass.Opacity = mix;
        }
        catch (Exception e) { Log("Glass", e.Message); return null; }
    }
    void FinishGlass(bool commit)
    {
        if (!stagingGlass) return;
        if (!commit) stagedFile = null;
        if (commit && IncomingGlass.Source != null) Backdrop.Source = IncomingGlass.Source;
        IncomingGlass.Opacity = 0;
        IncomingGlass.Source = null;
        stagingGlass = false;
    }
    async Task<BitmapSource?> GlassFrame(string file, MediaPlayer? player)
    {
        const int width = 160, height = 90;
        var pixels = new byte[width * height * 4];
        var drawing = new DrawingVisual(); var rect = new Rect(0, 0, width, height);
        var still = player == null ? await Task.Run(() => Library.Read(file, width)) : null;

        var watch = Stopwatch.StartNew();
        using (var dc = drawing.RenderOpen())
        {
            if (still != null) dc.DrawImage(still, rect);
            else dc.DrawVideo(player!, rect);
        }
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(drawing); image.CopyPixels(pixels, width * 4, 0);
        if (watch.ElapsedMilliseconds > 12) pressure++; else pressure = Math.Max(0, pressure - 1);
        if (pressure >= 3) { coolUntil = DateTime.UtcNow.AddSeconds(20); pressure = 0; }
        if (player != null)
        {
            bool visible = false;
            for (int i = 0; i < pixels.Length; i += 4) if (pixels[i] > 3 || pixels[i + 1] > 3 || pixels[i + 2] > 3) { visible = true; break; }
            if (!visible) return null;
        }
        int radius = Math.Max(2, lib.Blur);
        await Task.Run(() => BlurPixels(pixels, width, height, radius));

        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4); result.Freeze();
        return result;
    }
    static void BlurPixels(byte[] data, int w, int h, int radius)
    {
        if (radius <= 0) return;
        byte[] temp = new byte[data.Length];
        void Pass(byte[] input, byte[] output, int length, int rows, int step, int stride)
        {
            for (int y = 0; y < rows; y++) for (int c = 0; c < 4; c++)
            {
                int pos = y * stride + c, sum = 0;
                for (int j = -radius; j <= radius; j++) sum += input[pos + Math.Clamp(j, 0, length - 1) * step];
                for (int x = 0; x < length; x++)
                {
                    output[pos + x * step] = (byte)(sum / (2 * radius + 1));
                    sum += input[pos + Math.Min(length - 1, x + radius + 1) * step] - input[pos + Math.Max(0, x - radius) * step];
                }
            }
        }
        for (int i = 0; i < 2; i++) { Pass(data, temp, w, h, 4, w * 4); Pass(temp, data, h, w, w * 4, 4); }
    }
}
