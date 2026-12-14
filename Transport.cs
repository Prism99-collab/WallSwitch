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
        var r = Effective(targetId);
        var fraction = Math.Clamp((r.Due - DateTime.UtcNow).TotalMilliseconds / (r.Minutes * 60000d), .00001, .99999);
        arc.IsLargeArc = fraction > .5; double theta = fraction * 2 * Math.PI;
        arc.Point = new Point(30 + 28.5 * Math.Sin(theta), 30 - 28.5 * Math.Cos(theta));
    }
    void UpdateClock()
    {
        var r = Effective(targetId);
        bool idleGroup = r == lib && !HasSharedDisplay;
        bool show = !idleGroup && r.Countdown && r.Running;
        ClockBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Now.Text = idleGroup ? "Independent" : blocked && r.Running ? "On hold" : r.Running ? r.Randomize ? "Shuffle" : "In order" : targetId != "" && !r.Independent ? "Synced" : "Now playing";
        var left = r.Due - DateTime.UtcNow;
        int seconds = Math.Max(0, (int)Math.Ceiling(left.TotalSeconds));
        string text = seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" : $"{seconds / 60:00}:{seconds % 60:00}";
        if (Countdown.Text != text) { Countdown.Text = text; Countdown.FontSize = text.Length > 5 ? 10 : 13; }
        bool animate = show && lib.Animate && SystemParameters.ClientAreaAnimation && !blocked && IsVisible && WindowState != WindowState.Minimized && LibraryPage.IsVisible;
        if (animate != ringTimer.IsEnabled) ringTimer.IsEnabled = animate;
        if (show && !animate && !InBackground && LibraryPage.IsVisible) DrawClock();
        var label = show ? "WallSwitch · " + NameOf(targetId) + " · " + text : "WallSwitch";
        if (tray.Text != label) tray.Text = label;
    }
    async void SmallImage(Image image, string? file)
    {
        if ((string?)image.Tag == file && (file != null || image.Source == null)) return;
        image.Tag = file;
        if (file == null) { image.Source = null; return; }
        try
        {
            var bitmap = thumbs.GetValueOrDefault(file) ?? await Thumb(file);
            if ((string?)image.Tag == file) { image.Source = bitmap; Reveal(image); }
        }
        catch { if ((string?)image.Tag == file) image.Source = null; }
    }
    bool HasSharedDisplay => connected.Keys.Any(id => !lib.Displays[id].Independent);
    void SetNext(Rotation r, string? file)
    {
        if (r != Effective(targetId) || r.Busy || syncing || restoring) { Say("Wait for the wallpaper to finish changing."); return; }
        if (file != null && (!lib.Files.Contains(file) || file == r.Current)) return;
        r.QueueNext(file);
        Controls(); Save(); Reveal(Upcoming);
        Say(file == null ? "Cleared the next wallpaper." :
            (r.Running ? "Playing next" : "Press Next to play") + "   ·   " + Path.GetFileNameWithoutExtension(file));
    }
    void ClearNext(object sender, RoutedEventArgs e) => SetNext(Effective(targetId), null);
    void UpdateTransport()
    {
        var r = PanelSession;
        var playing = targetId == "" && !HasSharedDisplay ? null : Effective(targetId).Current;
        var upcoming = Effective(targetId); bool available = upcoming != lib || HasSharedDisplay;
        var pool = upcoming.Candidates(lib);
        var next = available && (upcoming.Queued != null || pool.Count != 1 || pool[0] != playing) ? upcoming.Upcoming(pool) : null;
        bool queued = available && upcoming.Queued != null;
        DismissNext.Visibility = queued ? Visibility.Visible : Visibility.Collapsed;
        NextButton.IsEnabled = next != null && !upcoming.Busy;
        PreviousButton.IsEnabled = available && !upcoming.Busy && (upcoming.History.Count > 0 || next != null);
        NowTitle.Text = !available ? "Per-display playback" : playing == null ? "Choose a wallpaper" : Path.GetFileNameWithoutExtension(playing); NowTitle.ToolTip = NowTitle.Text;
        SmallImage(Playing, playing); SmallImage(NextImage, next);
        NextStatus.Text = queued ? "QUEUED" : "UP NEXT";
        NextStatus.Foreground = queued ? Accent : Muted;
        NextStatus.Visibility = next == null ? Visibility.Collapsed : Visibility.Visible;
        NextTitle.Text = !available ? "Choose a display" : next == null ? "Playlist empty" : Path.GetFileNameWithoutExtension(next);
        NextTitle.ToolTip = NextTitle.Text;
        PlayPause.IsEnabled = ReshuffleButton.IsEnabled = available && !upcoming.Busy;
        PlayPause.Content = upcoming.Running ? "\uE769" : "\uE768";
        PlayPause.ToolTip = (upcoming.Running ? "Pause rotation" : "Start rotation") + (upcoming == lib ? " on synced displays" : " on " + NameOf(targetId));
        System.Windows.Automation.AutomationProperties.SetName(PlayPause, (string)PlayPause.ToolTip);
        RotationTitle.Text = FollowsGroup ? "Synced" : targetId == draftDisplay ? "Set up  ·  " + NameOf(targetId) :
            Label(12) + (targetId == "" ? "" : "  ·  " + NameOf(targetId));
        RotationTitle.ToolTip = FollowsGroup ? "Playing the shared playlist. Customize to set up this screen separately." : RotationTitle.Text;
        double x = r.Randomize ? 125 : 0;
        double from = ModeX.X;
        ModeX.BeginAnimation(TranslateTransform.XProperty, null); ModeX.X = x;
        if (lib.Animate && SystemParameters.ClientAreaAnimation && Math.Abs(from - x) > 1) ModeX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, x, TimeSpan.FromMilliseconds(185)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        Order.Foreground = r.Randomize ? Muted : Accent; Shuffle.Foreground = r.Randomize ? Accent : Muted;
        UpdateMarked(r == upcoming ? pool.Count : null);
    }
    void ShowTime(object sender, RoutedEventArgs e) { var r = Effective(targetId); r.Countdown = !r.Countdown; UpdateClock(); Save(); }
    void UpdateMarked(int? count = null) { EditList.Content = marked.Count > 0 ? $"Use selection ({marked.Count})" : "Playlist  ·  " + (count ?? PanelSession.Candidates(lib).Count); }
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
            ((TextBlock)item.Children[1]).Foreground = f == selected || picked ? Accent : Foreground;
            item.Background = picked ? (Brush)Resources["Selection"] : Brushes.Transparent;
        }
    }
    void EditPlaylist(object sender, RoutedEventArgs e)
    {
        Customize();
        var session = Active;
        var display = targetId;
        var files = marked.Count > 0 ? lib.Files.Concat(gallery).Where(marked.Contains).Distinct().ToList() : (Active.Playlist ?? lib.Files).ToList();
        OpenPage("Playlist  ·  " + NameOf(targetId));
        var list = new ListBox { SelectionMode = SelectionMode.Extended, Background = Brushes.Transparent, Foreground = this.Foreground, BorderThickness = new Thickness(0), AllowDrop = true, Height = Math.Max(280, ActualHeight - 320), ItemContainerStyle = new Style(typeof(ListBoxItem)) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.ItemContainerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 9, 12, 9)));
        list.ItemContainerStyle.Setters.Add(new Setter(Control.ForegroundProperty, this.Foreground));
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
            if (dest != null && group.Contains((string)dest.Tag)) return;
            var chosen = files.Where(group.Contains).ToList();
            files.RemoveAll(group.Contains);
            int index = dest == null ? files.Count : files.IndexOf((string)dest.Tag);
            if (dest != null && args.GetPosition(dest).Y >= dest.ActualHeight / 2) index++;
            files.InsertRange(index, chosen); Redraw();
            foreach (ListBoxItem row in list.Items) row.IsSelected = group.Contains((string)row.Tag);
        };
        bool StillEditing()
        {
            if (display == targetId && session == Active && !syncing && !restoring && !session.Busy) return true;
            ImportStatus.Text = "Display changed or busy. Reopen this playlist."; return false;
        }
        Tabs.Children.Add(Btn("Use entire library", () => { if (StillEditing()) { session.Playlist = null; session.OrderAnchor = null; Finish(); } }));
        Tabs.Children.Add(Btn("Remove selected", () => { foreach (var item in list.SelectedItems.Cast<ListBoxItem>().ToList()) files.Remove((string)item.Tag); Redraw(); }));
        Tabs.Children.Add(Btn("Add files", async () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "Wallpapers|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.jfif;*.mp4;*.mov;*.avi;*.m4v;*.wmv;*.mkv;*.webm;*.gif;*.hevc;*.av1" };
            if (dlg.ShowDialog(this) == true) { files.AddRange((await ImportFiles(dlg.FileNames, draft: files)).Except(files).ToArray()); Redraw(); }
        }));
        void Finish()
        {
            Active.Remaining.Clear(); Active.ClearWarm(); Active.OnlyStars = false;
            marked.Clear(); Back(this, new()); PaintCards(); Save();
        }
        var apply = Btn("Save playlist", async () =>
        {
            if (!StillEditing()) return;
            if (files.Count == 0) { ImportStatus.Text = "Choose at least one wallpaper."; return; }
            var draft = files.Distinct().ToList();
            var initial = session.Randomize && session.Current != null && draft.Contains(session.Current) ? session.Current : draft[0];
            // No playlist, queue or library mutation until the new layer is visible.
            Tabs.IsEnabled = list.IsEnabled = false;
            try
            {
                if (!await Change(display, initial, syncAll: session == lib, commit: () =>
                {
                    var known = lib.Files.ToHashSet();
                    foreach (var f in draft) if (known.Add(f)) lib.Files.Add(f);
                    session.Playlist = draft;
                    session.OrderAnchor = null; session.QueueNext(null);
                    session.Remaining.Clear(); session.OnlyStars = false; session.Running = draft.Count > 1;
                }))
                {
                    ImportStatus.Text = "Playlist unchanged. " + Status.Text;
                    return;
                }
                marked.Clear();
                if (Rows.Children.Contains(list)) Back(this, new());
                Refresh();
            }
            finally { Tabs.IsEnabled = list.IsEnabled = true; }
        });
        apply.Style = (Style)Resources["Primary"]; Tabs.Children.Add(apply);
        foreach (Button b in Tabs.Children) b.Margin = new Thickness(0, 0, 8, 0);
        Section("Drag to reorder   ·   Ctrl or Shift selects multiple rows   ·   " + (session.Randomize ? "Shuffle" : "In order") + (display == "" ? " on all displays" : " on " + NameOf(display)));
        Rows.Children.Add(list);
    }
}
