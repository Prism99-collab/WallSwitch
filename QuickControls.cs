using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Threading.Tasks;
using Forms = System.Windows.Forms;

namespace WallSwitch;

public partial class MainWindow
{
    static string MonitorNumber(Forms.Screen screen) => screen.DeviceName.Split('\\').Last().Replace("DISPLAY", "");
    void QuickDisplays()
    {
        bool all = targetId == "";
        foreach (Button b in TargetStrip.Children)
        {
            var id = (string)b.Tag; if (id != "" && !connected.ContainsKey(id)) continue;
            b.Background = id == targetId ? (Brush)Resources["Selection"] : Brushes.Transparent;
            b.Foreground = lib.Style == 3 ? Foreground : id == targetId ? Accent : Muted;
            var session = Effective(id);
            b.ToolTip = (id == "" ? "Shared desktop" : (connected[id].Primary ? "Primary   ·   " : "") + connected[id].Bounds.Width + " × " + connected[id].Bounds.Height) + "   ·   " + (session.Running ? "Rotating" : "Fixed") + "   ·   " + Path.GetFileNameWithoutExtension(session.Current);
        }
        ApplyText.Text = all ? Label(6) : Label(7) + " " + MonitorNumber(connected[targetId]);
        Apply.ToolTip = all ? "Apply and synchronize every monitor" : "Apply only to this monitor";
    }
    async Task Assign(string name, string file)
    {
        if (busy) return;
        if (!lib.Files.Contains(file)) { lib.Files.Add(file); UpdateNav(); Save(); }
        await Pin(name, file);
        if (Effective(KeyFor(name)).Current == file) Say("Set on display " + name.Split('\\').Last().Replace("DISPLAY", "") + "   ·   " + Path.GetFileNameWithoutExtension(file));
    }
    // Reuse the desktop decoder for a matching preview. A separate preview
    // decoder is released when browsing away or hiding the window.
    string? previewFile;
    System.Threading.CancellationTokenSource? previewRequest;
    void ReleasePreview()
    {
        previewRequest?.Cancel(); previewRequest?.Dispose(); previewRequest = null;
        previewFile = null;
        if (Movie.Source != null) { Movie.Close(); Movie.Source = null; }
        if (Poster.Source is DrawingImage) Poster.Source = null;
    }
    void SyncPreview()
    {
        if (selected is not string f || !Library.Video(f)) return;
        if (!IsVisible || WindowState == WindowState.Minimized || !LibraryPage.IsVisible) { ReleasePreview(); return; }
        var window = live != null && lib.Current == f ? live : pins.FirstOrDefault(p => Effective(KeyFor(p.Key)).Current == f).Value;
        if (window?.Content is VideoSurface surface && surface.Still == null)
        {
            if (Poster.Source is DrawingImage di && di.Drawing is VideoDrawing vd && vd.Player == surface.Player) return;
            ReleasePreview();
            var player = surface.Player;
            Poster.Stretch = Stretches[Active.VideoFit];
            Poster.Source = new DrawingImage(new VideoDrawing { Player = player, Rect = new Rect(0, 0, player.NaturalVideoWidth, player.NaturalVideoHeight) });
            PreviewReady(version); Meta.Text = $"{player.NaturalVideoWidth} × {player.NaturalVideoHeight}   •   Live desktop";
            return;
        }
        if (previewFile == f) return;
        if (Poster.Source is DrawingImage) CapturePreview();
        ReleasePreview(); previewFile = f;
        OpenPreview(f, version);
    }
    async void OpenPreview(string file, int token)
    {
        try
        {
            previewRequest = new(); var ct = previewRequest.Token;
            await Task.Delay(140, ct);
            if (token != version || previewFile != file) return;
            var path = await Workshop.Render(Library.Resolve(file), new(), 0, lib.Hardware, ct).WaitAsync(ct);
            if (token != version || previewFile != file) return;
            Movie.Stretch = Stretches[Active.VideoFit]; Movie.Source = new Uri(path); Movie.Play();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (token != version || previewFile != file) return;
            ClearHold(); Meta.Text = "Preview unavailable"; Say(ex.Message);
        }
    }


    List<string> shownFiles = new();
    int columns = 4, materialStart = -1, materialEnd;
    double cardWidth, cardHeight, rowSize;
    bool pendingCards;
    void CancelCard(StackPanel panel)
    {
        var grid = (Grid)((Border)panel.Children[0]).Child;
        if (grid.Tag is Action stopHover) stopHover();
        var image = (Image)grid.Children[0];
        if (image.Tag is System.Threading.CancellationTokenSource request) request.Cancel();
        image.ClearValue(TagProperty);
        image.Source = null;
        panel.Tag = null;
        panel.ToolTip = null;
        if (panel == dragPanel) dragPanel = null;
        if (recycledCards.Count < 48) recycledCards.Push(panel);
    }
    void ClearRows()
    {
        foreach (StackPanel panel in Cards.Children) CancelCard(panel);
        Cards.Children.Clear();
    }
    void UpdateCards()
    {
        if (pendingCards) return; pendingCards = true;
        Dispatcher.InvokeAsync(() => { pendingCards = false; RenderRows(); }, DispatcherPriority.Loaded);
    }
    void RenderRows()
    {
        if (rowSize <= 0) return;
        int count = (shownFiles.Count + columns - 1) / columns;
        var offset = ShortWindow ? Math.Max(0, BodyScroll.VerticalOffset - 516) : Scroll.VerticalOffset;
        var viewport = ShortWindow ? BodyScroll.ViewportHeight : Scroll.ViewportHeight;
        int start = Math.Clamp((int)(offset / rowSize) - 1, 0, Math.Max(0, count - 1));
        int end = Math.Min(count, start + 3 + (int)Math.Ceiling(viewport / rowSize));
        if (start == materialStart && end == materialEnd) return;
        int oldStart = materialStart * columns, oldEnd = Math.Min(materialEnd * columns, shownFiles.Count);
        int begin = start * columns, finish = Math.Min(end * columns, shownFiles.Count);
        void Drop(int at)
        {
            var card = (StackPanel)Cards.Children[at];
            CancelCard(card);
            Cards.Children.RemoveAt(at);
        }
        if (oldStart < 0 || oldStart >= finish || begin >= oldEnd)
        {
            ClearRows();
            for (int i = begin; i < finish; i++) Card(shownFiles[i]);
        }
        else
        {
            for (int i = oldStart; i < begin; i++) Drop(0);
            for (int i = finish; i < oldEnd; i++) Drop(Cards.Children.Count - 1);
            for (int i = oldStart - 1; i >= begin; i--) Card(shownFiles[i], true);
            for (int i = oldEnd; i < finish; i++) Card(shownFiles[i]);
        }
        materialStart = start; materialEnd = end;
        TopSpace.Height = start * rowSize; BottomSpace.Height = (count - end) * rowSize;
        PaintCards();
    }
    void CapturePreview()
    {
        if (Hold.Source != null && FrameHold.Opacity > .5) return;
        FrameHold.BeginAnimation(OpacityProperty, null);
        if (Poster.Source is System.Windows.Media.Imaging.BitmapSource photo) { Hold.Source = photo; Hold.Stretch = Poster.Stretch; }
        else if (Movie.Source != null || Poster.Source is DrawingImage)
        {
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(400, 225, 96, 96, PixelFormats.Pbgra32);
            var draw = new DrawingVisual();
            using (var dc = draw.RenderOpen()) dc.DrawRectangle(new VisualBrush(Movie.Source == null ? Poster : Movie), null, new Rect(0, 0, 400, 225));
            bitmap.Render(draw); Hold.Source = bitmap; Hold.Stretch = Stretch.UniformToFill;
        }
        FrameHold.Opacity = Hold.Source == null ? 0 : 1;
    }
    void ClearHold() { FrameHold.BeginAnimation(OpacityProperty, null); FrameHold.Opacity = 0; Hold.Source = null; }
    async void PreviewReady(int generation)
    {
        if (Hold.Source == null) return;
        try { await DesktopHost.Rendered(default); } catch (TimeoutException) { }
        if (generation != version) return;
        if (!lib.Animate || !SystemParameters.ClientAreaAnimation) { ClearHold(); return; }
        var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => { if (generation == version) ClearHold(); };
        FrameHold.BeginAnimation(OpacityProperty, fade);
    }
}
