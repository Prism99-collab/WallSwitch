using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using Forms = System.Windows.Forms;
using static WallSwitch.Library;

namespace WallSwitch;

public partial class MainWindow : Window
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--apply-update")
        {
            Environment.ExitCode = args.Length == 2 && int.TryParse(args[1], out var pid) ? UpdateInstaller.Apply(pid) : 1;
            return;
        }
        Forms.Application.SetHighDpiMode(Forms.HighDpiMode.PerMonitorV2);
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag"))) Root = Path.Combine(AppContext.BaseDirectory, "Data");
        if (args.FirstOrDefault() == "--clips") { CheckClips(args.Skip(1).ToArray()); return; }
        if (args.Contains("--display-check")) { CheckDisplays(); return; }
        if (args.Contains("--stability-check")) { CheckStability(); return; }
        if (args.Contains("--stress")) { Stress(); return; }
        if (args.Contains("--startup-check")) { CheckStartup(); return; }
        if (args.Contains("--update-checks")) { CheckUpdates(); return; }
        if (args.Contains("--test")) { RunChecks(); return; }
        if (args.Length == 2 && args[0] == "--restart" && int.TryParse(args[1], out var parent)) try { using var previous = Process.GetProcessById(parent); previous.WaitForExit(6000); } catch (ArgumentException) { }
        bool trayStart = args.Contains("--tray");
        using var mutex = new Mutex(true, @"Local\WallSwitch.Main", out bool first);
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WallSwitch.Show");
        if (!first) { if (!trayStart) signal.Set(); return; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Directory.CreateDirectory(Root);
            string marker = Path.Combine(Root, "session.active");
            bool recovery = File.Exists(marker);
            File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
            var window = new MainWindow();
            if (recovery && !trayStart) window.Loaded += (_, _) => window.Say("Recovered your last saved settings. Use Diagnostics to review playback.");
            window.Closed += (_, _) => { try { File.Delete(marker); } catch (IOException) { } };
            var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => window.Dispatcher.InvokeAsync(window.OpenWindow), null, -1, false);
            window.RunWindow(app, trayStart);
            wait.Unregister(null);
        }
        catch (Exception e) { MessageBox.Show(e.Message, "WallSwitch"); }
    }
    readonly Library lib = Library.Load();
    readonly Forms.NotifyIcon tray = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly string[] filters = { "All files", "Favorites", "Photos", "Videos" };
    readonly string[] fits = { "Fill", "Fit", "Stretch" };
    readonly OrderedDictionary<string, BitmapImage?> thumbs = new();
    readonly SemaphoreSlim slots = new(3);
    int filter, version;
    bool exiting, busy;

    Window? live;
    string? selected => lib.Selected;
    Brush Accent => (Brush)Resources["Accent"];
    Brush Muted => (Brush)Resources["Muted"];
    public MainWindow()
    {
        EventManager.RegisterClassHandler(typeof(Button), LoadedEvent, new RoutedEventHandler(Accessibility));
        EventManager.RegisterClassHandler(typeof(CheckBox), LoadedEvent, new RoutedEventHandler(Accessibility));
        InitializeComponent();
        if (testing) { lib.PauseFull = false; lib.PauseBattery = false; lib.Battery = false; }
        if (!testing)
        {
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        }
        SizeChanged += (_, _) => FitWindow();
        LibraryPage.SizeChanged += (_, _) => FitWindow();
        LibraryPage.IsVisibleChanged += (_, _) => FitWindow();
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray.Text = "WallSwitch";
        tray.DoubleClick += (_, _) => OpenWindow();
        tray.ContextMenuStrip = new();
        tray.ContextMenuStrip.Items.Add("Open WallSwitch", null, (_, _) => OpenWindow());
        tray.ContextMenuStrip.Items.Add("Next wallpaper", null, async (_, _) => await Advance());
        tray.ContextMenuStrip.Items.Add("Start / pause rotation", null, (_, _) => Toggle(this, new()));
        tray.ContextMenuStrip.Items.Add("Exit WallSwitch", null, (_, _) => Quit());
        Discover(); Setup(); InitRelease(); Translate();
        Closing += (_, e) =>
        {
            if (!exiting)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            sceneRequest?.Cancel();
            StopRelease();
            foreach (var r in lib.Displays.Values.Append(lib)) { r.Change?.Cancel(); r.ClearWarm(); }
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= ChangedDisplays;
            timer.Stop(); glassTimer.Stop(); ringTimer.Stop();
            photoRequest?.Cancel(); ReleasePreview(); ClearRows();
            ClearPins(false); tray.Dispose(); stillCover?.Close(); live?.Close(); Save();
        };
        Closed += (_, _) => Application.Current.Shutdown();
        StateChanged += (_, _) =>
        {
            Shell.Margin = WindowState == WindowState.Maximized ? new Thickness(8) : new Thickness(0);
            RefreshVisibility();
        };
        Movie.MediaEnded += (_, _) => { Movie.Position = TimeSpan.Zero; Movie.Play(); };
        Movie.MediaOpened += async (_, _) => { var current = version; var uri = Movie.Source; if (uri == null) return; for (int i = 0; i < 60 && Movie.Position.TotalMilliseconds < 32 && current == version; i++) await Task.Delay(20); if (current != version || Movie.Source != uri) return; Meta.Text = $"{Movie.NaturalVideoWidth} × {Movie.NaturalVideoHeight}   •   Video preview"; PreviewReady(version); };
        Movie.MediaFailed += (_, _) => { ClearHold(); Say("Preview failed. Try an H.264 MP4 video."); };
        Loaded += (_, _) =>
        {
            Refresh();
            Say(lib.RecoveryMessage ?? "Drop files or folders here   •   Right-click a card to reorder or remove");
            StartPlayback();
        };
    }
    void RunWindow(Application app, bool trayStart)
    {
        app.SessionEnding += (_, _) => exiting = true;
        RefreshTray();
        if (!trayStart) { app.Run(this); return; }

        // Run(Window) requests a native show. Loaded can fire before it completes,
        // leaving a visible HWND behind even if WPF has already processed Hide().
        app.MainWindow = this;
        app.Startup += (_, _) =>
        {
            // Create the shortcut/message target without showing or activating it.
            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            StartPlayback();
        };
        app.Run();
    }
    async void StartPlayback()
    {
        if (exiting || timer.IsEnabled) return;
        ResetTimer();
        timer.Tick += (_, _) => Tick();
        timer.Start();
        if (!testing) Microsoft.Win32.SystemEvents.DisplaySettingsChanged += ChangedDisplays;
        Log("Startup", $"{(IsVisible ? "Window" : "Tray")} · {connected.Count} displays · {Sessions().Count(x => x.r.Independent)} independent · resume live {lib.ResumeLive}");
        await RestoreSessions();
        if (exiting) return;
        UpdateGlass(); StartRelease();
    }
    bool InBackground => !IsVisible || WindowState == WindowState.Minimized;
    bool NeedsTray => lib.ShowTray || InBackground;
    void RefreshTray() => tray.Visible = !testing && !exiting && NeedsTray;
    void RefreshVisibility()
    {
        if (exiting) return;
        RefreshTray();
        if (InBackground)
        {
            ringTimer.Stop();
            foreach (StackPanel panel in Cards.Children)
                if (((Grid)((Border)panel.Children[0]).Child).Tag is Action stopHover) stopHover();
            ReleasePreview();
            ClearHold();
        }
        else if (IsLoaded) { Controls(); SyncPreview(); }
        UpdateGlass();
    }
    void OpenWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!testing) Activate();
        // Child visibility may still be propagating during IsVisibleChanged.
        RefreshVisibility();
    }
    void Quit() { exiting = true; Close(); }
    void CloseWindow(object s, RoutedEventArgs e) => Close();
    void Minimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Say(string message) { Status.ToolTip = Status.Text = message; if (importing && Page.IsVisible) ImportStatus.Text = message; }
    async void Save()
    {
        if (replacing) return;
        try
        {
            if (exiting || testing) lib.Save();
            else await lib.SaveAsync();
        }
        catch (Exception e) { if (!exiting) Say("Can't save library. " + e.Message); }
    }
    void ResetTimer() => Active.Reset();
    readonly List<string> gallery = Directory.GetFiles(Assets, "*.jpg").Select(f => Path.GetFileName(f)).ToList();
    List<string> VisibleFiles()
    {
        var favorites = filter == 1 ? lib.Hearts.ToHashSet() : null;
        var query = Query.Text.Trim();
        return BrowseSource().Where(f => filter switch { 1 => favorites!.Contains(f), 2 => !Video(f), 3 => Video(f), 4 => !Path.IsPathRooted(f), 5 => Path.IsPathRooted(f), _ => true })
            .Where(f => query.Length == 0 || Path.GetFileNameWithoutExtension(f).Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
    }
    void Round(object sender, SizeChangedEventArgs e)
    {
        var g = (Grid)sender; double r = g.Name == "Hero" ? 16 : g.Name == "UpcomingFrame" ? 5 : 12;
        g.Clip = new RectangleGeometry(new Rect(e.NewSize), r, r);
    }
    void Controls()
    {
        if (InBackground && IsLoaded) return;
        var r = PanelSession;
        CustomizeButton.Visibility = FollowsGroup ? Visibility.Visible : Visibility.Collapsed;
        Auto.IsChecked = r.Running && (r != lib || HasSharedDisplay);
        Auto.IsEnabled = (r != lib || HasSharedDisplay) && !r.Busy;
        Auto.ToolTip = r == lib ? "Start or pause rotation on synced displays" : "Start or pause independent rotation on " + NameOf(targetId);
        UpdateTransport();
        Interval.Text = r.Minutes % 60 == 0 ? r.Minutes / 60 + " hr" : r.Minutes + " min";
        UpdateTools();
        Filter.Content = (filter < 4 ? filters[filter] : "Filter") + "   ˅";
        Heart.Content = selected != null && lib.Hearts.Contains(selected) ? "\uEB52" : "\uEB51";
        Heart.Foreground = Heart.Content.ToString() == "\uEB52" ? (Brush)Resources["OverlayAccent"] : Brushes.White;
        Heart.Visibility = selected == null ? Visibility.Hidden : Visibility.Visible;
        Apply.IsEnabled = !busy && selected != null;
        Lock.IsEnabled = !busy && selected != null && !Video(selected);
        Lock.ToolTip = "Choose a still image for the lock screen";
        Stop.Content = targetId == "" ? "Stop live wallpaper" : "Sync with all"; Stop.Visibility = (targetId == "" ? live != null : Active.Independent) ? Visibility.Visible : Visibility.Collapsed;
        int total = targetId == "" ? connected.Count : 1;
        int matches = targetId == "" ? connected.Keys.Count(id => Effective(id).Current == selected) :
            Effective(targetId).Current == selected ? 1 : 0;
        TagLine.Text = selected == null ? "PREVIEW" : matches == 0 ? Video(selected) ? "▶   LIVE PREVIEW" : "PREVIEW" :
            matches == total ? "●   APPLIED" : $"●   ON {matches} OF {total}";
    }
    void Refresh()
    {
        var files = VisibleFiles();
        if (selected == null || !files.Contains(selected)) lib.Selected = files.FirstOrDefault();
        UpdateNav(); Count.Text = files.Count.ToString();
        ClearRows();
        shownFiles = files; materialStart = -1;
        ResizeCards(null, null); UpdateCards();
        if (selected == lastPreview && selected != null && (Poster.Source != null || previewFile == selected)) { Controls(); PaintCards(); return; }
        Preview();
    }
    bool ShortWindow;
    long lastScroll;
    void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange != 0) lastScroll = Environment.TickCount64;
        if (e.ViewportWidthChange != 0 || !ShortWindow && e.ViewportHeightChange != 0) ResizeCards(null, null);
        UpdateCards();
    }
    void ResizeCards(object? s, SizeChangedEventArgs? e)
    {
        var width = Scroll.ViewportWidth;
        if (width < 10) return;
        int cols = Math.Max(3, (int)Math.Floor(width / (lib.TileSize > 0 ? lib.TileSize : lib.Compact ? 155 : 224)));
        columns = cols;
        cardWidth = Math.Floor((width - 2) / cols) - 10;
        cardHeight = Math.Clamp(Math.Min((cardWidth - 10) * .54, ShortWindow ? 150 : Scroll.ViewportHeight - 53), 65, lib.Compact ? 92 : 150);
        rowSize = cardHeight + 52;
        // One scroll range in short windows. Virtualize against the outer viewport.
        if (ShortWindow) ContentArea.Height = 556 + Math.Max(1, (shownFiles.Count + columns - 1) / columns) * rowSize;
        materialStart = -1; RenderRows();
    }
    readonly Stack<StackPanel> recycledCards = new();
    StackPanel NewCard()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 2, 10, 9), Cursor = Cursors.Hand, Focusable = true };
        var box = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2), Padding = new Thickness(3) };
        var g = new Grid();
        g.SetResourceReference(Panel.BackgroundProperty, "ControlFill");
        g.SizeChanged += Round;
        g.Children.Add(new Image { Stretch = Stretch.UniformToFill });
        g.Children.Add(new TextBlock { Text = "♥", Foreground = Brushes.White, FontSize = 20, Margin = new Thickness(9, 4, 9, 0), HorizontalAlignment = HorizontalAlignment.Right });
        box.Child = g;
        panel.Children.Add(box);
        panel.Children.Add(new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 4, 4, 0) });
        panel.MouseLeftButtonDown += (_, ev) =>
        {
            if (panel.Tag is not string file) return;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) Mark(file); else Choose(file);
            ev.Handled = true;
        };
        Hover(panel);
        panel.KeyDown += (_, e) => { if (e.Key == Key.Enter && panel.Tag is string file) Choose(file); };
        CardActions(panel, g);
        panel.ContextMenuOpening += (_, ev) =>
        {
            if (panel.Tag is not string file) return;
            ev.Handled = true;
            var menu = MenuFor(file);
            menu.PlacementTarget = panel;
            menu.IsOpen = true;
        };
        return panel;
    }
    void Card(string file, bool prepend = false)
    {
        var panel = recycledCards.TryPop(out var cached) ? cached : NewCard();
        panel.Width = cardWidth; panel.Height = rowSize - 11;
        panel.Tag = file; panel.ToolTip = Resolve(file);
        var grid = (Grid)((Border)panel.Children[0]).Child;
        grid.Height = cardHeight;
        grid.Children[1].Visibility = lib.Hearts.Contains(file) ? Visibility.Visible : Visibility.Collapsed;
        var label = (TextBlock)panel.Children[1];
        label.Text = (Video(file) ? "▶  " : "") + Path.GetFileNameWithoutExtension(file);
        if (prepend) Cards.Children.Insert(0, panel); else Cards.Children.Add(panel);
        LoadCard(file, (Image)grid.Children[0], label);
    }
    async void LoadCard(string file, Image im, TextBlock label)
    {
        if (thumbs.TryGetValue(file, out var b)) { im.Source = b; return; }
        using var cancel = new CancellationTokenSource(); im.Tag = cancel;
        var ct = cancel.Token;
        bool acquired = false;
        try
        {
            await slots.WaitAsync(ct); acquired = true;
            var picture = await Thumb(file, ct);
            ct.ThrowIfCancellationRequested();
            if (picture == null) { label.Text = "No preview · " + label.Text; return; }
            thumbs[file] = picture;
            if (im.Tag != null) im.Source = picture;
            if (thumbs.Count > 36) thumbs.RemoveAt(0);
        }
        catch (OperationCanceledException) { }
        catch { if (!ct.IsCancellationRequested) label.Text = "Unavailable · " + label.Text; }
        finally
        {
            if (im.Tag == cancel) im.ClearValue(TagProperty);
            if (acquired) slots.Release();
        }
    }
    void Choose(string file) { if (ShortWindow) BodyScroll.ScrollToTop(); if (selected == file) return; lib.Selected = file; Preview(); Save(); }
    string? lastPreview;
    CancellationTokenSource? photoRequest;
    async void Preview()
    {
        lastPreview = selected;
        photoRequest?.Cancel(); photoRequest?.Dispose(); photoRequest = new();
        var ct = photoRequest.Token;
        int token = ++version;
        Controls();
        PaintCards();
        int index = selected == null ? -1 : shownFiles.IndexOf(selected);
        if (!ShortWindow && index >= 0 && rowSize > 0)
        {
            double y = (index / columns) * rowSize;
            if (y < Scroll.VerticalOffset || y + rowSize > Scroll.VerticalOffset + Scroll.ViewportHeight) Scroll.ScrollToVerticalOffset(y);
        }
        CapturePreview(); ReleasePreview(); Poster.Source = null;
        TitleText.Text = Meta.Text = ""; TitleText.ToolTip = null;
        Empty.Visibility = selected == null ? Visibility.Visible : Visibility.Hidden;
        Empty.Text = filter == 0 ? "Drop photos or videos here" : "No matching wallpapers";
        if (selected is not string f) { ClearHold(); return; }
        TitleText.Text = Path.GetFileNameWithoutExtension(f); TitleText.ToolTip = TitleText.Text;
        if (!await Task.Run(() => File.Exists(Resolve(f))))
        {
            if (version == token) { ClearHold(); Meta.Text = "File missing"; }
            return;
        }
        if (version != token || exiting) return;
        if (Video(f)) { SyncPreview(); return; }
        try
        {
            int previewWidth = Math.Clamp((int)Hero.ActualWidth * 2, 720, 1440);
            var result = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested(); using var stream = File.OpenRead(Resolve(f));
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                return (frame.PixelWidth, frame.PixelHeight, Image: Read(f, Math.Min(frame.PixelWidth, previewWidth)));
            }, ct);
            if (version != token) return;
            Poster.Stretch = Stretches[Active.Fit]; Poster.Source = result.Image; PreviewReady(token);
            Meta.Text = $"{result.PixelWidth} × {result.PixelHeight}   •   {Path.GetExtension(f)[1..].ToUpperInvariant()}";
        }
        catch { if (version == token) { Meta.Text = "Cannot decode image"; ClearHold(); } }
    }
    void Browse(int step)
    {
        var files = VisibleFiles();
        if (selected != null && files.Count > 0) Choose(files[(files.IndexOf(selected) + step + files.Count) % files.Count]);
    }
    void Prev(object s, RoutedEventArgs e) => Browse(-1);
    void Next(object s, RoutedEventArgs e) => Browse(1);
    void Favorite(object s, RoutedEventArgs e) { if (selected != null) Star(selected); }
    void CheckEligibility(Rotation r)
    {
        r.ClearWarm();
        if (!r.Running || r.Candidates(lib).Count >= 2) return;
        r.Running = false; r.Left = default;
        Say("Rotation paused. Choose at least two eligible wallpapers.");
    }
    void Star(string f)
    {
        if (!lib.Files.Contains(f)) lib.Files.Add(f);
        if (!lib.Hearts.Remove(f)) lib.Hearts.Add(f);
        foreach (var r in lib.Displays.Values.Append(lib).Where(x => x.OnlyStars)) CheckEligibility(r);
        Refresh(); Save();
    }
    void Move(string f, int offset)
    {
        int i = lib.Files.IndexOf(f);
        if (i < 0) return;
        lib.Files.RemoveAt(i); lib.Files.Insert(Math.Clamp(i + offset, 0, lib.Files.Count), f);
        lib.Selected = f; Refresh(); Save();
    }
    ContextMenu MenuFor(string file)
    {
        var menu = DarkMenu();
        void Item(string title, Action action) => menu.Items.Add(new MenuItemAction(title, action));
        foreach (var screen in Forms.Screen.AllScreens.OrderBy(s => s.Bounds.Left)) Item("Set on display " + MonitorNumber(screen) + (screen.Primary ? "  ·  Primary" : ""), async () => await Assign(screen.DeviceName, file));
        var session = Effective(targetId);
        if (lib.Files.Contains(file) && session.Current != file && (session != lib || HasSharedDisplay))
        {
            var scope = session == lib ? "Synced displays" : NameOf(targetId);
            Item((session.Queued == file ? "Clear next" : "Play next") + "  ·  " + scope,
                () => SetNext(session, session.Queued == file ? null : file));
        }
        Item("Wallpaper Studio", () => Studio(file));
        Item("Add to collection", () => Collections(file));
        Item(marked.Contains(file) ? "Deselect" : "Select for playlist", () => Mark(file));
        if (!lib.Files.Contains(file)) { Item("Add to library", async () => await ImportFiles(new[] { file })); return menu; }
        Item(lib.Hearts.Contains(file) ? "Unfavorite" : "Favorite", () => Star(file));
        Item("Show in folder", () => RevealFile(file));
        Item("Move earlier", () => Move(file, -1));
        Item("Move later", () => Move(file, 1));
        Item("Move to start", () => Move(file, -lib.Files.Count));
        Item("Move to end", () => Move(file, lib.Files.Count));
        Item("Remove from library", () =>
        {
            if (busy || importing || syncing || restoring || Sessions().Any(x => x.r.Busy))
            {
                Say("Finish the current change before removing a wallpaper."); return;
            }
            undo = null;
            foreach (var pair in lib.Displays.ToArray())
            {
                if (pair.Value.Current == file && pair.Value.Independent)
                {
                    SyncDisplay(pair.Key); pair.Value.Independent = false; pair.Value.Running = false; pair.Value.Current = null;
                }
            }
            if (file == lib.Current) { lib.Change?.Cancel(); lib.ClearWarm(); EndLive(); lib.Current = null; }
            marked.Remove(file);
            Recycle(file); lib.Files.Remove(file); lib.Hearts.Remove(file); thumbs.Remove(file);
            foreach (var state in SavedRotations())
            {
                state.Forget(file);
                if (state.Current == file) { state.Current = null; state.Independent = false; }
                if (state.Candidates(lib).Count < 2) state.Running = false;
            }
            foreach (var album in lib.Albums.Values) album.Remove(file);
            lib.Recent.Remove(file);
            Refresh(); UpdateGlass(); Save(); Say("Removed from library. Original file kept.");
        });
        return menu;
    }
    sealed class MenuItemAction : MenuItem
    {
        public MenuItemAction(string label, Action action) { Header = label; Click += (_, _) => action(); }
    }
    void Options(object sender, string[] values, Action<int> set)
    {
        var menu = DarkMenu(); menu.MinWidth = Math.Max(148, ((Button)sender).ActualWidth); menu.VerticalOffset = 4; menu.PlacementTarget = (Button)sender; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        foreach (var (v, i) in values.Select((v, i) => (v, i))) menu.Items.Add(new MenuItemAction(v, () => { set(i); Controls(); Save(); }));
        menu.IsOpen = true;
    }
    void Filters(object s, RoutedEventArgs e) => Options(s, filters, i => { filter = i; Refresh(); });

    void Intervals(object s, RoutedEventArgs e)
    {
        int[] mins = { 1, 5, 10, 15, 30, 60, 120, 360, 720, 1440 };
        Options(s, mins.Select(m => m < 60 ? m + " min" : m / 60 + " hr").ToArray(), i => { Customize(); Active.Minutes = mins[i]; ResetTimer(); });
    }
    void Mode(object s, RoutedEventArgs e) { Customize(); Active.Randomize = s == Shuffle; Active.Remaining.Clear(); Active.ClearWarm(); Controls(); Save(); }
    void Add(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "Wallpapers|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.jfif;*.mp4;*.mov;*.avi;*.m4v;*.wmv;*.mkv;*.webm;*.gif;*.hevc;*.av1|All files|*.*" };
        if (Directory.Exists(lib.FolderPath)) dlg.InitialDirectory = lib.FolderPath;
        if (dlg.ShowDialog(this) == true) Import(dlg.FileNames);
    }
    void Folder(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog();
        if (dlg.ShowDialog(this) == true) Import(new[] { dlg.FolderName });
    }
    void Dropped(object s, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) Import(paths); }
}
