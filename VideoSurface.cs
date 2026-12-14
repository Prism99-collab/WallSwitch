using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace WallSwitch;

// One native-resolution decoder, one draw per display. Both screens share the
// playback clock. Only the final mapping from video to screen changes scale.
internal sealed partial class VideoSurface : FrameworkElement
{
    internal string? SourcePath;
    internal bool Paused { get; set; }
    public MediaPlayer Player { get; }
    readonly int fit;
    internal System.Windows.Media.Imaging.BitmapSource? Still { get; set; }
    readonly Rect[] screens;

    public VideoSurface(int fit, bool isolated, MediaPlayer? warm = null)
    {
        Player = warm ?? new MediaPlayer { IsMuted = true };
        this.fit = fit;
        screens = isolated ? new[] { new Rect(0, 0, 1, 1) } :
            Forms.Screen.AllScreens.Select(s => new Rect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).ToArray();
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Player.MediaOpened += (_, _) => InvalidateVisual();
    }

    internal static Rect Viewport(Rect screen, Rect desktop, Size surface)
    {
        // Convert physical coordinates (including negative origins) to WPF units.
        double sx = surface.Width / desktop.Width, sy = surface.Height / desktop.Height;
        return new Rect((screen.X - desktop.X) * sx, (screen.Y - desktop.Y) * sy,
            screen.Width * sx, screen.Height * sy);
    }

    internal static Rect Frame(Rect viewport, double width, double height, int fit)
    {
        if (fit == 2) return viewport;
        double x = viewport.Width / width, y = viewport.Height / height;
        double scale = fit == 0 ? Math.Max(x, y) : Math.Min(x, y);
        double w = width * scale, h = height * scale;
        return new Rect(viewport.X + (viewport.Width - w) / 2,
            viewport.Y + (viewport.Height - h) / 2, w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        int width = Still?.PixelWidth ?? Player.NaturalVideoWidth, height = Still?.PixelHeight ?? Player.NaturalVideoHeight;
        if (width <= 0 || height <= 0) return;
        Rect desktop = Rect.Empty;
        foreach (var screen in screens) desktop.Union(screen);
        foreach (var screen in Span ? new[] { desktop } : screens)
        {
            var viewport = Viewport(screen, desktop, RenderSize);
            var frame = Frame(viewport, width, height, fit);
            dc.PushClip(new RectangleGeometry(viewport));
            if (Still != null) dc.DrawImage(Still, frame); else dc.DrawVideo(Player, frame);
            dc.Pop();
            Widgets?.Draw(dc, viewport);
        }
        if (FadeBrush != null && FadeAmount > 0) { dc.PushOpacity(FadeAmount); dc.DrawRectangle(FadeBrush, null, new Rect(RenderSize)); dc.Pop(); }
    }
}
