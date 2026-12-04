using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CueScreens;

public static class Dialogs
{
    static Store Lib => Store.Shared;

    /// A window with fields and OK / Cancel. `ok` returns a problem to show, or null to close.
    static bool Form(Window owner, string title, double width, Panel body, string okTitle, Func<string?> ok)
    {
        var w = new Window
        {
            Title = title, Owner = owner, Width = width, SizeToContent = SizeToContent.Height, MaxHeight = 900, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface, Foreground = Ui.Ink, FontFamily = Ui.Font, FontSize = 13,
        };
        var problem = new TextBlock { Foreground = Ui.Danger, TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
        var yes = Ui.Button(okTitle, () => { if (ok() is { } p) problem.Text = p; else w.DialogResult = true; }, null, true);
        var no = Ui.Button("Cancel", () => w.DialogResult = false);
        no.IsCancel = true; yes.Focusable = no.Focusable = true;
        var buttons = Ui.Row(no, yes);
        buttons.HorizontalAlignment = HorizontalAlignment.Right; buttons.Margin = new(0, 14, 0, 0);
        var all = Ui.Column(body, problem, buttons);
        all.Margin = new(18);
        w.Content = Ui.Scroll(all);
        return w.ShowDialog() == true;
    }

    static T Add<T>(Panel p, string label, T e) where T : FrameworkElement
    {
        var t = Ui.Text(label, 12, Ui.Muted);
        t.Margin = new(0, 8, 0, 3);
        p.Children.Add(t); p.Children.Add(e);
        return e;
    }
    static TextBox Lines(string text, double height) => new()
    {
        Text = text, Height = height, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
    };
    static CheckBox Check(string title, bool on) => new() { Content = title, IsChecked = on, Foreground = Ui.Ink, Margin = new(0, 8, 14, 0) };
    static bool Num(TextBox t, out double v) => double.TryParse(t.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out v) && double.IsFinite(v);

    public static string? Ask(Window owner, string title, string label, string start)
    {
        var p = new StackPanel();
        var t = Add(p, label, new TextBox { Text = start });
        return Form(owner, title, 380, p, "OK", () => t.Text.Trim() == "" ? "Type something first." : null) ? t.Text.Trim() : null;
    }

    public static void NewSong(MainWindow owner)
    {
        var p = new StackPanel();
        var name = Add(p, "Title", new TextBox());
        var words = Add(p, "Lyrics. Put a section name like \"Verse 1\" on its own line; a blank line starts a new slide.", Lines("", 320));
        var per = Add(p, "Lines on each slide", new ComboBox { ItemsSource = new[] { "As pasted", "1", "2", "3", "4" }, SelectedIndex = 0 });
        Presentation? made = null;
        if (Form(owner, "New song", 560, p, "Add song", () =>
            {
                var groups = LyricParser.Parse(words.Text, per.SelectedIndex);
                if (name.Text.Trim() == "") return "Give the song a title.";
                if (groups.Count == 0) return "Paste the lyrics first.";
                made = new() { Name = name.Text.Trim(), Groups = groups };
                return null;
            })) { Lib.Add(made!); owner.OpenNew(made!); }
    }

    public static void Scripture(MainWindow owner)
    {
        var p = new StackPanel();
        var r = Add(p, "Reference (King James Version)", new TextBox { ToolTip = "John 3:16, 1 Cor 13:4-7, Psalm 23. Several with semicolons." });
        var numbers = Check("Verse numbers", false);
        p.Children.Add(numbers);
        Presentation? made = null;
        if (Form(owner, "Scripture", 420, p, "Add scripture", () =>
            {
                try { made = Bible.Kjv.ToPresentation(Bible.Kjv.Passages(r.Text), 220, numbers.IsChecked == true); return null; }
                catch (FormatException e) { return e.Message; }
            })) { Lib.Add(made!); owner.OpenNew(made!); }
    }

    public static void EditSlide(Window owner, Presentation p, Slide s)
    {
        var body = new StackPanel();
        var texts = s.Elements.Where(e => e.Kind == "text").ToList();
        if (texts.Count == 0) texts.Add(new() { Text = "" });
        var boxes = texts.Select((e, i) => Add(body, texts.Count == 1 ? "Words" : $"Text box {i + 1}", Lines(e.Text, texts.Count == 1 ? 180 : 90))).ToList();
        if (s.Chords != null) body.Children.Add(new TextBlock { Text = "This slide has chords. Changing its words removes them.", Foreground = Ui.Warning, Margin = new(0, 4, 0, 0) });
        var label = Add(body, "Label", new TextBox { Text = s.Label });
        var notes = Add(body, "Notes, for the stage display", Lines(s.Notes, 70));
        var advance = Add(body, "Move on by itself after (seconds, empty for never)", new TextBox { Text = s.AutoAdvance?.ToString() ?? "" });
        double secs = 0;
        if (!Form(owner, "Edit slide", 520, body, "Save", () => advance.Text.Trim() != "" && (!Num(advance, out secs) || secs < 0.5) ? "The time must be half a second or more." : null)) return;
        Lib.Edit(p, () =>
        {
            for (int i = 0; i < texts.Count; i++)
            {
                var now = boxes[i].Text.ReplaceLineEndings("\n");
                if (now == texts[i].Text) continue;
                texts[i].Text = now;
                texts[i].Spans = null;              // formatting laid over the old words no longer fits
                s.Chords = null;
                if (!s.Elements.Contains(texts[i])) s.Elements.Add(texts[i]);
            }
            s.Label = label.Text.Trim(); s.Notes = notes.Text.ReplaceLineEndings("\n");
            s.AutoAdvance = advance.Text.Trim() == "" ? null : secs;
        });
    }

    /// Each screen's display, and what it shows in the current look.
    public static void Screens(Window owner)
    {
        var look = Lib.CurrentLook;
        var displays = DisplayInfo.All();
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = $"What each screen shows is for the \"{look.Name}\" look. Choose another look in the toolbar to change that one.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted });
        var apply = new List<Action>();
        var chosen = new List<(ScreenConfig Screen, Func<string?> Device)>();
        foreach (var s in Lib.Show.Screens)
        {
            var outs = new List<(string Title, SwiftEnum Value)> { ("No output", SwiftEnum.Of("none")), ("A window, for testing", SwiftEnum.Of("window")) };
            outs.AddRange(displays.Select(d => (d.Title, SwiftEnum.Of("display", d.Device))));
            if (outs.All(o => o.Value.ToString() != s.Output.ToString()))
                outs.Add((s.Output.Case == "display" ? $"{s.Output.Str()} (not connected)" : $"{s.Output.Case} (not available on Windows yet)", s.Output));
            var pick = Add(body, s.Name + (s.Role == "stage" ? "  (stage display)" : ""), new ComboBox { ItemsSource = outs.Select(o => o.Title).ToList(), SelectedIndex = outs.FindIndex(o => o.Value.ToString() == s.Output.ToString()) });
            chosen.Add((s, () => outs[pick.SelectedIndex].Value is { Case: "display" } v ? v.Str() : null));
            apply.Add(() => s.Output = outs[pick.SelectedIndex].Value);
            if (s.Role == "stage") continue;

            var mine = look.For(s.Id);
            var row = new WrapPanel();
            var boxes = ScreenLook.AllLayers.Select(l => (l, Box: Check(l switch { "media" => "Media", "slide" => "Slides", "announcements" => "Announcements", "props" => "Overlays", _ => "Messages" }, mine.Layers.Contains(l)))).ToList();
            foreach (var (_, b) in boxes) row.Children.Add(b);
            var theme = new ComboBox { Margin = new(0, 8, 0, 0), ToolTip = "Draw the words in this theme on this screen, as a lower third does" };
            theme.Items.Add("Each presentation's theme");
            foreach (var t in Lib.Show.Themes) theme.Items.Add(t.Name);
            theme.SelectedIndex = Lib.Show.Themes.FindIndex(t => t.Id == mine.ThemeID) + 1;
            row.Children.Add(theme);
            body.Children.Add(row);
            apply.Add(() =>
            {
                // Layers this version doesn't know stay as they were.
                mine.Layers = [.. boxes.Where(b => b.Box.IsChecked == true).Select(b => b.l), .. mine.Layers.Except(ScreenLook.AllLayers)];
                mine.ThemeID = theme.SelectedIndex <= 0 ? null : Lib.Show.Themes[theme.SelectedIndex - 1].Id;
                look.Screens[s.Id] = mine;
            });
        }
        if (Form(owner, "Screens", 560, body, "Save", () =>
            {
                var twice = chosen.Select(c => c.Device()).OfType<string>().GroupBy(d => d).FirstOrDefault(g => g.Count() > 1);
                if (twice != null) return "Two screens can't share one display.";
                var main = displays.FirstOrDefault(d => d.Main)?.Device;
                var over = chosen.FirstOrDefault(c => main != null && c.Device() == main && c.Screen.Output.Str() != main).Screen;
                return over != null && MessageBox.Show(owner, $"{over.Name} will cover your main display, where this window may be. Ctrl+1 hides the outputs.", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK
                    ? "Choose another display." : null;
            })) Lib.EditShow(_ => { foreach (var a in apply) a(); });
    }

    public static void Themes(Window owner)
    {
        int at = 0;
        while (at >= 0) at = Theme(owner, at);
    }

    /// Returns the theme to open next, or -1 when done.
    static int Theme(Window owner, int index)
    {
        var t = Lib.Show.Themes[index];
        var st = t.Text;
        var body = new StackPanel();
        var pick = Add(body, "Theme", new ComboBox { ItemsSource = Lib.Show.Themes.Select(x => x.Name).ToList(), SelectedIndex = index });
        int next = -1;
        pick.SelectionChanged += (_, _) => { next = pick.SelectedIndex; Window.GetWindow(pick)!.DialogResult = false; };

        var name = Add(body, "Name", new TextBox { Text = t.Name });
        var font = Add(body, "Font", new ComboBox { IsEditable = true, ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).Order().ToList(), Text = st.Font });
        var size = Add(body, "Size", new TextBox { Text = st.Size.ToString() });
        string[] weightNames = ["Light", "Regular", "Medium", "Semibold", "Bold", "Heavy", "Black"];
        var weight = Add(body, "Weight", new ComboBox { ItemsSource = weightNames, SelectedIndex = Math.Clamp((int)Math.Round(st.Weight / 100.0) - 3, 0, 6) });
        var color = Add(body, "Words (#RRGGBB)", new TextBox { Text = st.Color.HexString });
        var back = Add(body, "Background (#RRGGBB, empty for none)", new TextBox { Text = t.Background.A == 0 ? "" : t.Background.HexString });
        string[] hs = ["leading", "center", "trailing"], vs = ["top", "middle", "bottom"];
        var h = Add(body, "Side to side", new ComboBox { ItemsSource = new[] { "Left", "Center", "Right" }, SelectedIndex = Array.IndexOf(hs, st.HAlign) });
        var v = Add(body, "Up and down", new ComboBox { ItemsSource = new[] { "Top", "Middle", "Bottom" }, SelectedIndex = Array.IndexOf(vs, st.VAlign) });
        var box = Add(body, "Text box: left, top, width, height on a 1920 by 1080 screen", new TextBox { Text = string.Join("; ", t.TextBox.X, t.TextBox.Y, t.TextBox.W, t.TextBox.H) });
        var caps = Check("All caps", st.Uppercase);
        var shadow = Check("Shadow", st.Shadow);
        body.Children.Add(Ui.Row(caps, shadow));

        double newSize = 0;
        double[] b = [];
        bool saved = Form(owner, "Themes", 460, body, "Save", () =>
        {
            if (!Num(size, out newSize) || newSize is < 8 or > 600) return "The size must be from 8 to 600.";
            if (RGBA.Hex(color.Text) == null || back.Text.Trim() != "" && RGBA.Hex(back.Text) == null) return "Write colors like #FFFFFF.";
            b = box.Text.Split(';').Select(x => double.TryParse(x, out var d) && double.IsFinite(d) ? d : double.NaN).ToArray();
            return b.Length != 4 || b.Any(double.IsNaN) || b[2] < 40 || b[3] < 40 ? "The text box needs four numbers with semicolons between them." : null;
        });
        if (!saved) return next;
        Lib.EditShow(_ =>
        {
            t.Name = name.Text.Trim() == "" ? t.Name : name.Text.Trim();
            st.Font = font.Text; st.Size = newSize; st.Weight = (weight.SelectedIndex + 3) * 100;
            if (color.Text.Trim() != st.Color.HexString) st.Color = RGBA.Hex(color.Text)!;
            if (back.Text.Trim() == "") t.Background = RGBA.Clear;
            else if (t.Background.A == 0 || back.Text.Trim() != t.Background.HexString) t.Background = RGBA.Hex(back.Text)!;
            if (h.SelectedIndex >= 0) st.HAlign = hs[h.SelectedIndex];
            if (v.SelectedIndex >= 0) st.VAlign = vs[v.SelectedIndex];
            t.TextBox = new(b[0], b[1], b[2], b[3]);
            st.Uppercase = caps.IsChecked == true; st.Shadow = shadow.IsChecked == true;
        });
        return -1;
    }
}
