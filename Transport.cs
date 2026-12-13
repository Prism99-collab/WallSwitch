using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using System.Windows.Threading;
using static WallSwitch.Library;

namespace WallSwitch;

public partial class MainWindow
{
    readonly HashSet<string> marked = new();
    readonly DispatcherTimer ringTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(66) };
    readonly PathFigure arcPath = new() { StartPoint = new Point(30, 1.5), IsClosed = false };
    readonly ArcSegment arc = new() { Size = new Size(28.5, 28.5), SweepDirection = SweepDirection.Clockwise };
    void InitTransport()
    {
        arcPath.Segments.Add(arc); Ring.Data = new PathGeometry(new[] { arcPath }); ringTimer.Tick += (_, _) => DrawClock();
    }
    void DrawClock()
    {
        var r = Active;
        var fraction = Math.Clamp((r.Due - DateTime.UtcNow).TotalMilliseconds / (r.Minutes * 60000d), .00001, .99999);
        arc.IsLargeArc = fraction > .5; double theta = fraction * 2 * Math.PI;
        arc.Point = new Point(30 + 28.5 * Math.Sin(theta), 30 - 28.5 * Math.Cos(theta));
    }
    void UpdateClock()
    {
        var r = Active;
        bool show = r.Countdown && r.Running;
        ClockBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Now.Text = blocked && r.Running ? "On hold" : r.Running ? r.Randomize ? "Shuffle" : "In order" : targetId != "" && !r.Independent ? "Synced" : "Now playing";
        var left = r.Due - DateTime.UtcNow;
        int seconds = Math.Max(0, (int)Math.Ceiling(left.TotalSeconds));
        string text = seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" : $"{seconds / 60:00}:{seconds % 60:00}";
        if (Countdown.Text != text) { Countdown.Text = text; Countdown.FontSize = text.Length > 5 ? 10 : 13; }
        bool animate = show && lib.Animate && SystemParameters.ClientAreaAnimation && !blocked && IsVisible && WindowState != WindowState.Minimized && LibraryPage.IsVisible;
        if (animate != ringTimer.IsEnabled) ringTimer.IsEnabled = animate;
        if (show && !animate) DrawClock();
        var label = show ? "WallSwitch · " + NameOf(targetId) + " · " + text : "WallSwitch";
        if (tray.Text != label) tray.Text = label;
    }
    async void SmallImage(Image image, string? file)
    {
        if ((string?)image.Tag == file) return;
        image.Tag = file;
        if (file == null) { image.Source = null; return; }
        try
        {
            var bitmap = thumbs.GetValueOrDefault(file) ?? await Thumb(file);
            if ((string?)image.Tag == file) { image.Source = bitmap; Reveal(image); }
        }
        catch { if ((string?)image.Tag == file) image.Source = null; }
    }
    void UpdateTransport()
    {
        var r = Active;
        var playing = Effective(targetId).Current;
        var upcoming = Effective(targetId); var next = upcoming.Peek(upcoming.Candidates(lib));
        NowTitle.Text = playing == null ? "Choose a wallpaper" : Path.GetFileNameWithoutExtension(playing); NowTitle.ToolTip = NowTitle.Text;
        SmallImage(Playing, playing); SmallImage(NextImage, next);
        NextTitle.Text = next == null ? "Playlist empty" : "Next · " + Path.GetFileNameWithoutExtension(next); NextTitle.ToolTip = NextTitle.Text;
        PlayPause.Content = r.Running ? "\uE769" : "\uE768"; PlayPause.ToolTip = r.Running ? "Pause rotation" : "Start rotation";
        RotationTitle.Text = Label(12) + (targetId == "" ? "" : "  ·  " + NameOf(targetId));
        double x = r.Randomize ? 125 : 0;
        double from = ModeX.X;
        ModeX.BeginAnimation(TranslateTransform.XProperty, null); ModeX.X = x;
        if (lib.Animate && SystemParameters.ClientAreaAnimation && Math.Abs(from - x) > 1) ModeX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, x, TimeSpan.FromMilliseconds(185)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        Order.Foreground = r.Randomize ? Muted : Accent; Shuffle.Foreground = r.Randomize ? Accent : Muted;
        UpdateMarked();
    }
    void ShowTime(object sender, RoutedEventArgs e) { Active.Countdown = !Active.Countdown; UpdateClock(); Save(); }
    void UpdateMarked() { EditList.Content = marked.Count > 0 ? $"Use selection ({marked.Count})" : "Playlist  ·  " + Active.Candidates(lib).Count; }
    void Mark(string file)
    {
        if (!marked.Add(file)) marked.Remove(file);
        UpdateMarked(); PaintCards();
    }
    void PaintCards()
    {
        foreach (StackPanel item in Cards.Children)
        {
            string f = (string)item.Tag;
            bool picked = marked.Contains(f);
            ((Border)item.Children[0]).BorderBrush = f == selected || picked ? Accent : Brushes.Transparent;
            ((TextBlock)item.Children[1]).Foreground = lib.Style == 3 ? Foreground : f == selected || picked ? Accent : Brushes.White;
            item.Background = picked ? (Brush)Resources["Selection"] : Brushes.Transparent;
        }
    }
    void EditPlaylist(object sender, RoutedEventArgs e)
    {
        var files = marked.Count > 0 ? lib.Files.Concat(gallery).Where(marked.Contains).Distinct().ToList() : (Active.Playlist ?? lib.Files).ToList();
        OpenPage("Playlist  ·  " + NameOf(targetId));
        var list = new ListBox { SelectionMode = SelectionMode.Extended, Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0), AllowDrop = true, Height = Math.Max(280, ActualHeight - 320), ItemContainerStyle = new Style(typeof(ListBoxItem)) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.ItemContainerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 9, 12, 9)));
        list.ItemContainerStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        list.ItemContainerStyle.Setters.Add(new Setter(Control.BackgroundProperty, PanelBrush));
        list.ItemContainerStyle.Setters.Add(new Setter(MarginProperty, new Thickness(0, 2, 0, 2)));
        list.ItemContainerStyle.Setters.Add(new Setter(Control.TemplateProperty, Resources["PlaylistItem"]));
        void Redraw()
        {
            list.Items.Clear(); int i = 0;
            foreach (var f in files) list.Items.Add(new ListBoxItem { Content = Text($"{++i:00}     {Path.GetFileNameWithoutExtension(f)}"), Tag = f, ToolTip = Resolve(f) });
        }
        Redraw();
        Point start = default;
        list.PreviewMouseLeftButtonDown += (_, args) => start = args.GetPosition(list);
        list.PreviewMouseMove += (_, args) =>
        {
            if (args.LeftButton == MouseButtonState.Pressed && list.SelectedItems.Count > 0 && (args.GetPosition(list) - start).Length > 7)
                DragDrop.DoDragDrop(list, new DataObject("WallSwitch.Order", true), DragDropEffects.Move);
        };
        list.Drop += (_, args) =>
        {
            if (!args.Data.GetDataPresent("WallSwitch.Order")) return;
            args.Handled = true;
            var dest = ItemsControl.ContainerFromElement(list, (DependencyObject)args.OriginalSource) as ListBoxItem;
            var group = list.SelectedItems.Cast<ListBoxItem>().Select(x => (string)x.Tag).ToHashSet();
            int index = dest == null ? files.Count : files.IndexOf((string)dest.Tag);
            var chosen = files.Where(group.Contains).ToList();
            files.RemoveAll(group.Contains); files.InsertRange(Math.Min(index, files.Count), chosen); Redraw();
        };
        Tabs.Children.Add(Btn("Use entire library", () => { Active.Playlist = null; Finish(); }));
        Tabs.Children.Add(Btn("Remove selected", () => { foreach (var item in list.SelectedItems.Cast<ListBoxItem>().ToList()) files.Remove((string)item.Tag); Redraw(); }));
        Tabs.Children.Add(Btn("Add files", async () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "Wallpapers|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.jfif;*.mp4;*.mov;*.avi;*.m4v;*.wmv;*.mkv;*.webm;*.gif;*.hevc;*.av1" };
            if (dlg.ShowDialog(this) == true) { files.AddRange((await ImportFiles(dlg.FileNames, draft: files)).Except(files).ToArray()); Redraw(); }
        }));
        void Finish()
        {
            Active.Remaining.Clear(); Active.Ready = null; Active.Warm = null; Active.OnlyStars = false;
            marked.Clear(); Back(this, new()); PaintCards(); Save();
        }
        var apply = Btn("Save playlist", async () =>
        {
            if (files.Count == 0) { Section("Choose at least one wallpaper."); return; }
            foreach (var f in files) if (!lib.Files.Contains(f)) lib.Files.Add(f);
            var r = Active; r.Playlist = files.ToList(); r.Randomize = true;
            Finish(); Refresh();
            var initial = r.Current != null && files.Contains(r.Current) ? r.Current : files[0];
            if (await Change(targetId, initial, syncAll: r == lib)) { r.Running = files.Count > 1; Controls(); Save(); }
        });
        apply.Style = (Style)Resources["Primary"]; Tabs.Children.Add(apply);
        foreach (Button b in Tabs.Children) b.Margin = new Thickness(0, 0, 8, 0);
        Section("Drag to reorder   ·   Ctrl or Shift selects multiple rows   ·   Save starts shuffle");
        Rows.Children.Add(list);
    }
}
