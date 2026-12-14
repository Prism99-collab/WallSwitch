using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Linq;
namespace WallSwitch;

public partial class MainWindow
{
    readonly string[][] labels ={
        new[]{"All wallpapers","Favorites","Photos","Live wallpapers","Gallery","My wallpapers","Set all displays","Set display","Collection","Add files","Search library","Workspace","Rotation","Change every","In order","Shuffle","Set lock screen","Identify","Studio","Add folder","Picture fit","Video fit","MY LIBRARY"},
        new[]{"Tous les fonds","Favoris","Photos","Fonds animés","Galerie","Mes fonds","Tous les écrans","Écran","Collection","Importer","Rechercher","Espace","Rotation","Intervalle","En ordre","Aléatoire","Écran verrouillé","Identifier","Studio","Ajouter un dossier","Cadrage","Format vidéo","BIBLIOTHÈQUE"},
        new[]{"كل الخلفيات","المفضلة","الصور","خلفيات متحركة","المعرض","خلفياتي","كل الشاشات","شاشة","المجموعة","إضافة ملفات","بحث","مساحة العمل","التدوير","تغيير كل","بالترتيب","عشوائي","شاشة القفل","تحديد","استوديو","إضافة مجلد","حجم الصورة","حجم الفيديو","مكتبتي"}
    };
    string Label(int index) => labels[Math.Clamp(lib.Language, 0, 2)][index];
    void Translate()
    {
        foreach (Button b in Nav.Children)
        {
            var t = (TextBlock)((DockPanel)b.Content).Children[2]; t.Text = Label((int)b.Tag); t.ToolTip = t.Text;
        }
        foreach (var pair in new (TextBlock text, int index)[] { (SectionName, 8), (AddLabel, 9), (Hint, 10), (EveryLabel, 13), (OrderLabel, 14), (ShuffleLabel, 15), (LockLabel, 16), (FolderLabel, 19), (RailLabel, 22) }) pair.text.Text = Label(pair.index);
        WorkspaceButton.Content = Label(11); IdentifyButton.Content = Label(17); StudioButton.Content = Label(18);
        UpdateNav(); Controls();
    }
    void LookSettings()
    {
        var themeNames = new[] { "Classic", "Glass", "OLED", "Light", "Adaptive" };
        Choice("\uE790", "Theme", "Adaptive follows the dominant color on the main display.", themeNames, lib.Style < 0 ? (lib.Glass ? 1 : 0) : lib.Style, i =>
        {
            lib.Style = i; lib.Glass = i is 1 or 4; derived = null; Palette();
            if (i == 4 && Effective(KeyFor(System.Windows.Forms.Screen.PrimaryScreen?.DeviceName ?? "")).Current is string f) WallpaperColor(f);
            Preferences(5);
        });
        var font = Entry(lib.Font);
        Row("\uE8D2", "Interface font", "Enter an installed family name or Manrope.", Line(font, Btn("Apply", () =>
        {
            if (font.Text == "Manrope" || Fonts.SystemFontFamilies.Any(x => x.Source.Equals(font.Text, StringComparison.OrdinalIgnoreCase))) { lib.Font = font.Text; Palette(); Save(); }
            else ImportStatus.Text = "Font not found.";
        })));
        Choice("\uE91B", "Button corners", "", new[] { "Square", "Subtle", "Rounded", "Pill" }, Array.IndexOf(new[] { 0, 4, 8, 18 }, lib.Radius), i => { lib.Radius = new[] { 0, 4, 8, 18 }[i]; Palette(); });
        Choice("\uE945", "Motion intensity", "Windows reduced motion takes priority.", new[] { "Off", "Subtle", "Standard" }, lib.Animate ? lib.Motion == 50 ? 1 : 2 : 0, i => { lib.Animate = i != 0; lib.Motion = i == 1 ? 50 : 100; });
        var slot = Entry("My style", 148);
        var load = Btn("Load", () => { });
        load.Click += (_, _) =>
        {
            var names = lib.Looks.Keys.ToArray(); if (names.Length == 0) { ImportStatus.Text = "Save a preset first."; return; }
            Options(load, names, i =>
            {
                var v = lib.Looks[names[i]];
                lib.Style = v.Style; lib.Glass = v.Style is 1 or 4; lib.Buttons = v.Buttons; lib.Highlights = v.Highlights; lib.Tint = v.Tint; lib.Blur = v.Blur; lib.TintAmount = v.TintAmount; lib.Transparency = v.Transparency; lib.Font = v.Font; lib.Radius = v.Radius; lib.Motion = v.Motion; lib.Animate = v.Motion > 0; lib.Compact = v.Compact; Palette(); Refresh(); Preferences(5);
            });
        };
        Row("\uE74E", "Appearance presets", "Save the current theme, color palette, motion and typography.", Line(slot, Btn("Save", () =>
        {
            if (slot.Text.Trim() == "") return;
            lib.Looks[slot.Text.Trim()] = new(lib.Style < 0 ? (lib.Glass ? 1 : 0) : lib.Style, lib.Buttons, lib.Highlights, lib.Tint, lib.Blur, lib.TintAmount, lib.Transparency, lib.Font, lib.Radius, lib.Animate ? lib.Motion : 0, lib.Compact); Save(); ImportStatus.Text = "Preset saved.";
        }), load));
    }
    Brush ControlFill => (Brush)Resources["ControlFill"];
    Brush PopupFill => (Brush)Resources["PopupFill"];
    static Color LightAccent(Color c)
    {
        // Keep the chosen hue readable even on the tinted selection surface.
        while (Light(c) > .088)
        {
            int shift = Math.Min(6, (int)Math.Min(c.R, Math.Min(c.G, c.B)));
            byte Tone(byte channel) => (byte)(shift > 0 ? channel - shift : channel * .96);
            c = Color.FromRgb(Tone(c.R), Tone(c.G), Tone(c.B));
        }
        return c;
    }

    void ApplyLook()
    {
        bool light = lib.Style == 3;
        Background = Ink(light ? "#F1F2F6" : lib.Style == 2 ? "#000000" : "#111218");
        Shade.Visibility = lib.Glass ? Visibility.Visible : Visibility.Collapsed;
        Resources["BodyInk"] = Ink(light ? "#14151D" : "#F6F6FA");
        Resources["PageMuted"] = Resources["Muted"] = Ink(light ? "#50566B" : "#CDD0DE");
        Resources["ControlFill"] = Ink(light ? "#E9ECF3" : "#2A2C36");
        Resources["Rule"] = Ink(light ? "#D9DDE7" : "#2B2D38");
        Resources["InputFill"] = Ink(light ? "#FFFFFF" : "#20212A");
        Resources["TrackFill"] = Ink(light ? "#D3D8E4" : "#4C4D5B");
        Resources["ModeFill"] = Ink(light ? "#F0F2F7" : "#121319");
        Resources["PopupFill"] = Ink(light ? "#FFFFFF" : "#262832");
        Resources["HoverFill"] = Ink(light ? "#E5E9F2" : "#434553");
        Resources["ToggleOff"] = Ink(light ? "#777E90" : "#444752");
        Resources["ToggleDot"] = light ? Brushes.White : Ink("#181520");
        if (light)
        {
            Resources["Rail"] = Ink("#FAFBFD");
            Resources["Surface"] = Brushes.White;
            var highlight = LightAccent(Parse(lib.Highlights!));
            Resources["Accent"] = Alpha(highlight, 1);
            Resources["Selection"] = Alpha(highlight, .10);
        }
        Resources["ButtonRadius"] = new CornerRadius(Math.Clamp(lib.Radius, 0, 18));
        if (lib.Style == 2) { Resources["Rail"] = Brushes.Black; Resources["Surface"] = Ink("#101014"); }
        if (lib.Font != "Manrope") FontFamily = new FontFamily(lib.Font); else FontFamily = (FontFamily)Resources["Regular"];
        Foreground = (Brush)Resources["BodyInk"];
        if (lib.Style == 4 && derived is Color c)
        {
            Resources["ButtonColor"] = new SolidColorBrush(c); Resources["Accent"] = new SolidColorBrush(c); Resources["OnButton"] = Brushes.Black; Resources["Selection"] = Alpha(c, .16);
        }
        PageTitle.Foreground = Foreground;
        foreach (var b in new[] { Heading, SectionName }) b.Foreground = Foreground;
        foreach (var b in new[] { Count, Status }) b.Foreground = (Brush)Resources["PageMuted"];
    }
    static void Accessibility(object sender, RoutedEventArgs args)
    {
        if (sender is Control c && c.ToolTip is string label && AutomationProperties.GetName(c) == "") AutomationProperties.SetName(c, label);
    }
}
