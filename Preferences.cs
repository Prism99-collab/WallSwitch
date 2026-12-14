using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using static WallSwitch.Library;
namespace WallSwitch;

public partial class MainWindow
{
    void Back(object s, RoutedEventArgs e)
    {
        ProofPanel.Children.Clear(); ProofWidth.Width = new GridLength(0); proofRequest?.Cancel(); Page.Visibility = Visibility.Collapsed; LibraryPage.Visibility = Visibility.Visible;
        SyncPreview();
        Reveal(LibraryPage); Controls();
    }
    void OpenPage(string title)
    {
        ProofPanel.Children.Clear(); ProofWidth.Width = new GridLength(0); proofRequest?.Cancel(); bool refresh = Page.IsVisible && PageTitle.Text == title;
        ImportStatus.Text = ""; PageTitle.Text = title; Page.Visibility = Visibility.Visible; LibraryPage.Visibility = Visibility.Collapsed;
        ReleasePreview();
        Rows.Children.Clear(); Tabs.Children.Clear(); if (!refresh) { PageScroll.ScrollToTop(); Reveal(Rows); }
    }
    void Section(string title)
    {
        var t = Text(title, 14, Accent, true); t.Margin = new Thickness(1, Rows.Children.Count > 0 ? 20 : 2, 0, 11); Rows.Children.Add(t);
    }
    void Row(string icon, string title, string sub, FrameworkElement control)
    {
        var p = new DockPanel();
        control.VerticalAlignment = VerticalAlignment.Center; control.Margin = new Thickness(20, 0, 0, 0); DockPanel.SetDock(control, Dock.Right); p.Children.Add(control);
        var glyph = Glyph(icon); glyph.Margin = new Thickness(1, 0, 19, 0); glyph.Foreground = Muted; p.Children.Add(glyph);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var heading = Text(title, 14, Foreground, true); heading.ToolTip = title;
        stack.Children.Add(heading);
        var desc = Text(sub, 12, Muted); desc.ToolTip = sub; desc.TextWrapping = TextWrapping.Wrap; desc.Margin = new Thickness(0, 4, 0, 0); if (!string.IsNullOrWhiteSpace(sub)) stack.Children.Add(desc);
        p.Children.Add(stack);
        p.SizeChanged += (_, _) =>
        {
            bool compact = p.ActualWidth < 610;
            DockPanel.SetDock(control, compact ? Dock.Bottom : Dock.Right);
            control.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            control.Margin = compact ? new Thickness(0, 10, 0, 0) : new Thickness(20, 0, 0, 0);
        };
        var surface = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 12, 20, 12), Margin = new Thickness(0, 0, 0, 8), Child = p }; surface.SetResourceReference(BackgroundProperty, "Surface"); Rows.Children.Add(surface);
    }
    void Switch(string icon, string title, string sub, bool value, Action<bool> set)
    {
        var check = new CheckBox { IsChecked = value, ToolTip = title };
        check.Click += (_, _) => { try { set(check.IsChecked == true); Save(); Playback(); Reveal(check); } catch (Exception ex) { check.IsChecked = value; MessageBox.Show(this, ex.Message); } };
        Row(icon, title, sub, check);
    }
    void Choice(string icon, string title, string sub, string[] items, int index, Action<int> update)
    {
        var label = Text("", 14);
        label.MaxWidth = 220;
        void Select(int i)
        {
            var value = items[Math.Clamp(i, 0, items.Length - 1)];
            label.Text = value; label.ToolTip = value;
        }
        Select(index);
        var content = new DockPanel();
        var arrow = Glyph("\uE70D"); arrow.FontSize = 11; arrow.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(arrow, Dock.Right); content.Children.Add(arrow); content.Children.Add(label);
        var b = new Button { Content = content, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinWidth = 160, Background = ControlFill };
        b.Click += (_, _) => Options(b, items, i => { Select(i); update(i); Playback(); });
        Row(icon, title, sub, b);
    }
    void Launch(string name)
    {
        try { Process.Start(new ProcessStartInfo(name) { UseShellExecute = true }); } catch (Exception e) { MessageBox.Show(this, e.Message); }
    }
    void Settings(object s, RoutedEventArgs e) => Preferences(0);
    void Preferences(int tab)
    {
        OpenPage("Settings");
        foreach (var (label, i) in new[] { "General", "Performance", "Wallpaper", "Screensaver", "System", "Appearance" }.Select((v, i) => (v, i)))
        {
            var b = Btn(label, () => Preferences(i)); b.Padding = new Thickness(8, 6, 8, 6); b.Margin = new Thickness(0, 0, 6, 0); b.Background = i == tab ? (Brush)Resources["Selection"] : Brushes.Transparent; b.Foreground = i == tab ? Accent : Muted; Tabs.Children.Add(b);
        }
        switch (tab)
        {
            case 5: Appearance(); break;
            case 0:
                Section("Appearance & behavior");
                const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
                using (var read = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(run))
                {
                    Switch("\uE7E8", "Start with Windows", "Restore your rotation and pinned displays at sign-in.", read?.GetValue("WallSwitch") != null, b =>
                    {
                        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(run);
                        if (b) key.SetValue("WallSwitch", "\"" + Environment.ProcessPath + "\" --tray");
                        else key.DeleteValue("WallSwitch", false);
                    });
                }
                Switch("\uE7F4", "Show tray icon while open", "Closing the window keeps wallpapers running. Right-click the tray icon and choose Exit WallSwitch to quit.", lib.ShowTray, b => { lib.ShowTray = b; RefreshTray(); });
                Switch("\uE945", "Interface motion", "Animate page changes, previews and thumbnail movement.", lib.Animate, b => lib.Animate = b);
                Row("\uE790", "Appearance", "Glass, colors and surface transparency", Btn("Customize", () => Preferences(5)));
                Section("Audio");
                Choice("\uE767", "Wallpaper volume", "One live source plays through the Windows default output. Previews stay silent.", new[] { "Muted", "10%", "25%", "50%", "75%", "100%" }, Array.IndexOf(new[] { 0, 10, 25, 50, 75, 100 }, lib.Volume), i => lib.Volume = new[] { 0, 10, 25, 50, 75, 100 }[i]);
                Switch("\uE7F4", "Only play audio on desktop", "Mute wallpaper sound while using other apps.", lib.FocusAudio, b => lib.FocusAudio = b);
                Section("Files");
                Row("\uED25", "Default import folder", lib.FolderPath ?? "Use the last folder you opened.", Btn("Choose folder", () =>
                {
                    var dlg = new Microsoft.Win32.OpenFolderDialog(); if (dlg.ShowDialog(this) == true) { lib.FolderPath = dlg.FolderName; Save(); Preferences(0); }
                }));
                break;
            case 1:
                Section("Power & playback"); PerformanceOptions();
                Switch("\uE850", "Pause rotation on battery", "Hold the countdown until power is connected.", lib.Battery, b => lib.Battery = b);
                Switch("\uE769", "Pause video on battery", "Freeze live wallpapers on their current frame.", lib.PauseBattery, b => lib.PauseBattery = b);
                Switch("\uE740", "Pause during full screen", "Suspend rotation and live playback for full-screen games and video.", lib.PauseFull, b => lib.PauseFull = b);
                Section("Library");
                Switch("\uE80A", "Compact thumbnails", "Fit more items into each row.", lib.Compact, b => { lib.Compact = b; Refresh(); });
                Row("\uE8B7", "Thumbnail cache", thumbs.Count + " entries held in memory. Original files stay untouched.", Btn("Refresh cache", () => { thumbs.Clear(); Refresh(); Preferences(1); }));
                break;
            case 2:
                Section("Rotation   ·   " + NameOf(targetId)); TransitionOptions();
                Switch("\uE916", "Show countdown", "Show time until the next wallpaper in the sidebar and tray tooltip.", Active.Countdown, b => Active.Countdown = b);
                Switch("\uEB51", "Rotate favorites only", "Keep other wallpapers in your library for manual use.", Active.OnlyStars, b => { Active.OnlyStars = b; CheckEligibility(Active); Controls(); });
                Choice("\uE8AB", "Crossfade", "Blend the next photo or video over the previous desktop.", new[] { "Off", "Quick · 350 ms", "Soft · 700 ms", "Slow · 1.4 s" }, Array.IndexOf(new[] { 0, 350, 700, 1400 }, lib.Fade), i => lib.Fade = new[] { 0, 350, 700, 1400 }[i]);
                Section("Framing");
                Choice("\uEB9F", "Photo fit", "Fill crops edges. Fit preserves the full picture. Stretch changes proportions.", fits, Active.Fit, i => { Active.Fit = i; Poster.Stretch = Stretches[i]; });
                Choice("\uE714", "Video fit", "Applied independently on each display with the next wallpaper change.", fits, Active.VideoFit, i => { Active.VideoFit = i; Movie.Stretch = Stretches[i]; });
                Row("\uE7F4", "Connected displays", "Keep a different wallpaper on each screen.", Btn("Manage displays", () => Displays(this, new())));
                break;
            case 3:
                Section("Idle behavior");
                Choice("\uE916", "Rotate only when idle", "Freeze the rotation countdown until the keyboard and mouse are idle.", new[] { "Always rotate", "After 1 min", "After 5 min", "After 10 min", "After 30 min" }, Array.IndexOf(new[] { 0, 1, 5, 10, 30 }, lib.Idle), i => lib.Idle = new[] { 0, 1, 5, 10, 30 }[i]);
                Row("\uE7F4", "Windows screen saver", "Choose a Windows screen saver, timeout and sign-in behavior.", Btn("Open settings", () => Process.Start("control.exe", "desk.cpl,,1")));
                Row("\uE72E", "Lock screen", "Choose a still image from the library or change Windows Spotlight.", Btn("Personalize", () => Launch("ms-settings:lockscreen")));
                break;
            case 4:
                Section("WallSwitch " + UpdateFeed.Current);
                UpdateSettings();
                Section("System");
                SystemOptions();
                Row("\uE8B7", "Library health", "Check for missing links, duplicates and unreadable media.", Btn("Check library", Health));
                Row("\uE9D9", "Diagnostics", "Review connected displays, memory use and recent playback errors.", Btn("Diagnostics", Diagnostics));
                Row("\uE7F4", "Display settings", "Adjust resolution, scaling and display arrangement in Windows.", Btn("Open settings", () => Launch("ms-settings:display")));
                Row("\uE767", "Audio output", "Set Windows playback devices and app volume.", Btn("Sound settings", () => Launch("ms-settings:sound")));
                Row("\uED25", "Local storage", "Library, display pins, preferences and converted wallpapers.", Btn("Open folder", () => { Save(); Launch(Root); }));
                Row("\uE8A5", "Playback engine", "Windows Media Foundation and WPF. Use H.264 MP4 for broad compatibility.", Btn("Read guide", () => Launch(Path.Combine(AppContext.BaseDirectory, "README.md"))));
                Row("\uE7E8", "Exit WallSwitch", "Stop background playback and rotation until the next launch.", Btn("Exit app", Quit));
                break;
        }
    }
    void Displays(object sender, RoutedEventArgs e)
    {
        OpenPage("Displays");
        var screens = Forms.Screen.AllScreens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToArray();
        Tabs.Children.Add(Btn("Identify displays", () => Identify(this, new())));
        Tabs.Children.Add(Text("    Choose a display to edit its rotation and playlist.", 14, Muted));
        var all = Forms.SystemInformation.VirtualScreen;
        var map = new Canvas { Width = 640, Height = 172, HorizontalAlignment = HorizontalAlignment.Center };
        double scale = Math.Min(620d / all.Width, 155d / all.Height);
        foreach (var s in screens)
        {
            string n = s.DeviceName.Split('\\').Last().Replace("DISPLAY", "");
            var r = s.Bounds;
            var label = Text(n, 24, s.Primary ? Accent : Foreground, true); label.HorizontalAlignment = HorizontalAlignment.Center;
            var box = new Border { CornerRadius = new CornerRadius(12), Background = PanelBrush, BorderBrush = s.Primary ? Accent : Muted, BorderThickness = new Thickness(2), Child = label, Width = Math.Max(1, r.Width * scale - 6), Height = Math.Max(1, r.Height * scale - 6) };
            var key = KeyFor(s.DeviceName);
            var preview = new Image { Stretch = Stretch.UniformToFill, Opacity = .45 };
            SmallImage(preview, Effective(key).Current);
            var content = new Grid { ClipToBounds = true };
            box.Child = null; content.Children.Add(preview); content.Children.Add(label); box.Child = content;
            box.AllowDrop = true; box.Drop += async (_, e) => { e.Handled = true; if (e.Data.GetData("WallSwitch.Card") is string item) await Assign(s.DeviceName, item); else if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && (await ImportFiles(paths)).FirstOrDefault() is string imported) await Assign(s.DeviceName, imported); };
            box.Cursor = System.Windows.Input.Cursors.Hand;
            box.ToolTip = "Edit " + NameOf(key);
            box.MouseLeftButtonUp += (_, _) => { if (connected.ContainsKey(key)) { SelectTarget(key); Back(this, new()); } };
            Canvas.SetLeft(box, (640 - all.Width * scale) / 2 + (r.X - all.Left) * scale + 3); Canvas.SetTop(box, (172 - all.Height * scale) / 2 + (r.Y - all.Top) * scale + 3); map.Children.Add(box);
        }
        Rows.Children.Add(new Viewbox { Child = map, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }); DisplayOptions();
        Section("Selected   ·   " + (selected == null ? "No selection" : Path.GetFileNameWithoutExtension(selected)));
        foreach (var screen in screens)
        {
            string name = screen.DeviceName;
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            var id = KeyFor(name);
            if (id == "") continue;
            if (lib.Displays[id].Independent)
            {
                var sync = Btn("Sync", () => { SyncDisplay(id); Displays(this, new()); });
                sync.Margin = new Thickness(0, 0, 8, 0); p.Children.Add(sync);
            }
            p.Children.Add(Btn("Edit rotation", () => { SelectTarget(id); Customize(); Back(this, new()); }));
            var choose = Btn("Choose file", async () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Wallpapers|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.jfif;*.mp4;*.mov;*.avi;*.m4v;*.wmv;*.mkv;*.webm;*.gif;*.hevc;*.av1" };
                if (Directory.Exists(lib.FolderPath)) dlg.InitialDirectory = lib.FolderPath;
                if (dlg.ShowDialog(this) != true) return;
                if ((await ImportFiles(dlg.FileNames)).FirstOrDefault() is not string file) return;
                await Pin(name, file); Displays(this, new());
            }); choose.IsEnabled = !busy; choose.Margin = new Thickness(8, 0, 0, 0); p.Children.Add(choose);
            var pin = Btn("Pin selected", async () => { if (selected != null) { if (!lib.Files.Contains(selected)) { lib.Files.Add(selected); UpdateNav(); Save(); } await Pin(name, selected); Displays(this, new()); } });
            pin.Margin = new Thickness(8, 0, 0, 0); pin.IsEnabled = !busy && selected != null; p.Children.Add(pin);
            Row("\uE7F4", name.Split('\\').Last().Replace("DISPLAY", "Display ") + (screen.Primary ? "   ·   Primary" : "") + "    " + screen.Bounds.Width + " × " + screen.Bounds.Height, (Effective(id).Running ? "Rotating" : "Fixed") + (lib.Displays[id].Independent ? "   ·   Independent" : "   ·   Synced") + "   ·   " + (Path.GetFileNameWithoutExtension(Effective(id).Current) ?? "Windows desktop"), p);
        }
        Row("\uE8B1", "Sync all displays", "Remove individual pins and return every screen to the shared desktop.", Btn("Unpin all", async () => { if (lib.Current != null) await Change("", lib.Current, syncAll: true); else { undo = CaptureScene(); ClearPins(true); Controls(); UpdateGlass(); Save(); } Displays(this, new()); }));
        Row("\uE713", "Windows display settings", "Identify display numbers or change their arrangement.", Btn("Open settings", () => Launch("ms-settings:display")));
    }
    void Tips(object s, RoutedEventArgs e)
    {
        OpenPage("Quick guide");
        Tabs.Children.Add(Text("Keyboard shortcuts & library controls", 15, Muted));
        Row("\uE7A7", "Undo wallpaper change", "Restore the last set of display assignments.", Text("Ctrl + Z", 14, Accent));
        Row("\uE710", "Import files", "Drop files or folders anywhere in WallSwitch.", Text("Ctrl + O", 14, Accent));
        Row("\uE721", "Find a wallpaper", "Search by file name in the current section.", Text("Ctrl + F", 14, Accent));
        Row("\uE76C", "Browse previews", "Choose a wallpaper without changing the desktop.", Text("Left / Right", 14, Accent));
        Row("\uE893", "Play next", "Queue one wallpaper on the current display or synced group. Clear it with the × next to the thumbnail.", Text("Right-click a card", 14, Accent));
        Row("\uE8FD", "Create a playlist", "Choose a display, select cards, then click Use selection. Drag rows to change their order.", Text("Ctrl + click", 14, Accent));
        Row("\uE7F4", "Multiple displays", "Pin a selection to one screen. Set desktop replaces all pins.", Btn("Displays", () => Displays(this, new())));
        Row("\uE916", "Countdown & transitions", "Customize timing and fades in Wallpaper settings.", Btn("Customize", () => Preferences(2)));
    }
}
