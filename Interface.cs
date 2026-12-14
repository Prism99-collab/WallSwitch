using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Diagnostics;
using static WallSwitch.Library;
using Forms = System.Windows.Forms;
namespace WallSwitch;

public partial class MainWindow
{
    readonly string[] titles = { "All wallpapers", "Favorites", "Photos", "Live wallpapers", "Gallery", "My wallpapers" };
    static readonly Stretch[] Stretches = { Stretch.UniformToFill, Stretch.Uniform, Stretch.Fill };
    static Brush Ink(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    Brush PanelBrush => (Brush)Resources["Surface"];
    TextBlock Text(string s, double size = 14, Brush? color = null, bool bold = false)
    {
        var text = new TextBlock { Text = s, FontSize = size, FontFamily = bold ? (FontFamily)Resources["Bold"] : FontFamily, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (color == null || color == Muted || color == Accent)
            text.SetResourceReference(TextBlock.ForegroundProperty, color == null ? "BodyInk" : color == Muted ? "Muted" : "Accent");
        else text.Foreground = color;
        return text;
    }
    TextBlock Glyph(string s) { var t = Text(s, 16); t.FontFamily = new FontFamily("Segoe MDL2 Assets"); t.Margin = new Thickness(0, 0, 10, 0); return t; }
    Button Btn(object content, Action action) { var b = new Button { Content = content }; b.Click += (_, _) => action(); return b; }
    void Reveal(UIElement el)
    {
        if (!lib.Animate || !SystemParameters.ClientAreaAnimation) return;
        if (el == Rows || el == LibraryPage || el == Cards)
        {
            var offset = new TranslateTransform(); el.RenderTransform = offset;
            offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(9 * lib.Motion / 100d, 0, TimeSpan.FromMilliseconds(210)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(1 - .12 * lib.Motion / 100d, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
    static readonly DependencyProperty WheelOffset = DependencyProperty.RegisterAttached("WheelOffset", typeof(double), typeof(MainWindow), new PropertyMetadata(0d, (d, e) => ((ScrollViewer)d).ScrollToVerticalOffset((double)e.NewValue)));
    void SmoothWheel(ScrollViewer view)
    {
        double target = 0;
        int generation = 0;
        view.PreviewMouseWheel += (_, e) =>
        {
            if (!lib.Animate || !SystemParameters.ClientAreaAnimation || view.ScrollableHeight <= 0) return;
            e.Handled = true;
            double current = view.VerticalOffset;
            if (generation == 0) target = current;
            target = Math.Clamp(target - e.Delta * (view == Scroll ? .93 : .78), 0, view.ScrollableHeight);
            int id = ++generation;
            var motion = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(225)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            motion.Completed += (_, _) => { if (generation != id) return; generation = 0; view.SetValue(WheelOffset, target); view.BeginAnimation(WheelOffset, null); };
            view.BeginAnimation(WheelOffset, motion);
        };
    }
    void Hover(FrameworkElement el)
    {
        var t = new TranslateTransform(); ((StackPanel)el).Children[0].RenderTransform = t; ((StackPanel)el).Background = Brushes.Transparent;
        void Slide(double y) { if (lib.Animate && SystemParameters.ClientAreaAnimation || y == 0) t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(145)) { EasingFunction = new QuadraticEase() }); }
        el.MouseEnter += (_, _) => Slide(-2); el.MouseLeave += (_, _) => Slide(0);
    }
    void Setup()
    {
        InitTransport(); glassTimer.Tick += (_, _) => DrawGlass(false); IsVisibleChanged += (_, _) => RefreshVisibility();
        Palette();
        SmoothWheel(PageScroll);
        Scroll.PreviewMouseWheel += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return; e.Handled = true;
            lib.TileSize = Math.Clamp((lib.TileSize > 0 ? lib.TileSize : 224) + Math.Sign(e.Delta) * 36, 144, 440); Refresh(); Save();
        };
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var drawing = new System.Windows.Shapes.Path { Data = Geometry.Parse(new[] { "M0,2 H16 V13 H0 Z M4,0 V15 M12,0 V15", "M0,2 H16 V13 H0 Z M3,5 H13 V10 H3 Z", "M0,2 H16 V13 H0 Z M3,5 L13,10 M3,10 L13,5" }[i]), Stroke = Brushes.White, StrokeThickness = 1.1, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(drawing); line.Children.Add(Text(fits[i], 12));
            var b = Btn(line, () => { if (Video(selected)) Active.VideoFit = index; else Active.Fit = index; Poster.Stretch = Stretches[Video(selected) ? Active.VideoFit : Active.Fit]; Movie.Stretch = Stretches[Active.VideoFit]; Reveal(Hero); Controls(); Save(); Say("Preview updated. Apply to save this framing to your desktop."); });
            b.Height = 36; b.Padding = new Thickness(2); b.Margin = new Thickness(2, 0, 2, 0);
            b.ToolTip = new[] { "Crop edges to cover the display", "Show the complete frame", "Scale each axis independently" }[i]; FitButtons.Children.Add(b);
        }
        foreach (int i in new[] { 0, 4, 5, 1, 2, 3 })
        {
            var dock = new DockPanel();
            var count = Text("", 12, Muted); DockPanel.SetDock(count, Dock.Right); dock.Children.Add(count);
            dock.Children.Add(Glyph(new[] { "\uE80A", "\uEB51", "\uEB9F", "\uE714", "\uE8B9", "\uE898" }[i]));
            dock.Children.Add(Text(titles[i], 13));
            var b = Btn(dock, () => { subset = null; subsetTitle = null; filter = i; Query.Clear(); Refresh(); Reveal(Cards); });
            b.Tag = i; b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Height = 40; b.Padding = new Thickness(11, 0, 9, 0); b.Margin = new Thickness(0, 1, 0, 1);
            Nav.Children.Add(b);
        }
    }
    void UpdateNav()
    {
        Heading.Text = subsetTitle ?? Label(filter);
        foreach (Button b in Nav.Children)
        {
            int i = (int)b.Tag;
            int n = lib.Files.Count(f => i switch { 1 => lib.Hearts.Contains(f), 2 => !Video(f), 3 => Video(f), 4 => !Path.IsPathRooted(f), 5 => Path.IsPathRooted(f), _ => true });
            if (i == 4) n = gallery.Count;
            var p = (DockPanel)b.Content; ((TextBlock)p.Children[0]).Text = n.ToString();
            ((TextBlock)p.Children[1]).Foreground = i == filter ? Accent : Muted;
            b.Background = i == filter ? (Brush)Resources["Selection"] : Brushes.Transparent;
        }
    }
    void UpdateTools()
    {
        FitLabel.Text = Video(selected) ? Label(21) : Label(20);
        for (int i = 0; i < 3; i++)
        {
            var b = (Button)FitButtons.Children[i]; bool active = i == (Video(selected) ? Active.VideoFit : Active.Fit);
            b.Background = active ? (Brush)Resources["Selection"] : ControlFill;
            ((System.Windows.Shapes.Path)((StackPanel)b.Content).Children[0]).Stroke = active ? Accent : Muted;
        }
        DisplayCount.Text = Forms.Screen.AllScreens.Length.ToString();
        QuickDisplays();
        UpdateClock();
    }
    void Search(object s, TextChangedEventArgs e) { if (!IsLoaded) return; Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; Refresh(); }
    void Density(object s, RoutedEventArgs e) { lib.TileSize = 0; lib.Compact = !lib.Compact; Refresh(); Reveal(Cards); Save(); }
    void SortFiles(object s, RoutedEventArgs e) => Options(s, new[] { "Sort by name", "Photos first", "Videos first", "Reverse order" }, i =>
    {
        lib.Files = (i switch { 0 => lib.Files.OrderBy(f => Path.GetFileName(f)), 1 => lib.Files.OrderBy(Video), 2 => lib.Files.OrderByDescending(Video), _ => lib.Files.AsEnumerable().Reverse() }).ToList(); Refresh(); Say("Library order updated.");
    });
    async void Skip(object s, RoutedEventArgs e) => await Advance();
    void Keys(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { if (Page.IsVisible) Back(this, new()); else Query.Clear(); return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) { Add(this, new()); return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) { Back(this, new()); Query.Focus(); return; }
        if (Query.IsKeyboardFocused || Page.IsVisible) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z) { UndoChange(); e.Handled = true; return; }
        if (e.Key == Key.Left || e.Key == Key.Right) { Browse(e.Key == Key.Left ? -1 : 1); e.Handled = true; }
    }
    ContextMenu DarkMenu() => new() { Resources = new ResourceDictionary { MergedDictionaries = { Resources } }, Style = (Style)Resources[typeof(ContextMenu)], ItemContainerStyle = (Style)Resources["Item"] };
    void RevealFile(string f) { if (File.Exists(Resolve(f))) Process.Start("explorer.exe", "/select,\"" + Resolve(f) + "\""); else Say("Source file unavailable."); }
    void More(object s, RoutedEventArgs e) => Options(s, new[] { "Add folder", "Show selected file", "Restore gallery", "Undo wallpaper change", "Library health", "Diagnostics", "Exit WallSwitch" }, async i =>
    {
        if (i == 0) Folder(this, new());
        if (i == 1 && selected != null) RevealFile(selected);
        if (i == 2)
        {
            await ImportFiles(gallery.Except(lib.Files).ToArray());
            subset = null; subsetTitle = null; filter = 4; Query.Clear(); Refresh(); Back(this, new());
        }
        if (i == 3) UndoChange(); if (i == 4) Health(); if (i == 5) Diagnostics(); if (i == 6) Quit();
    });
}
