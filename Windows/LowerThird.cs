using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace CueScreens;

/// A bar with the live words in it, for a screen whose look picks one. Named and shaped as in
/// Sources/CueScreens/Model/LowerThird.swift.
public class LowerThird : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Lower third";
    public string Position { get; set; } = "left";
    public double Width { get; set; } = 1180;
    public double Height { get; set; } = 180;
    public double Margin { get; set; } = 96;            // from the side
    public double Bottom { get; set; } = 90;
    public double Padding { get; set; } = 40;
    public bool GrowsWithText { get; set; } = true;     // the bar fits the words, up to Width
    public RGBA Bar { get; set; } = new(9 / 255.0, 14 / 255.0, 20 / 255.0, 0.88);
    public RGBA? BarGradient { get; set; }
    public double Corner { get; set; } = 8;
    // None is written out, because a missing one means the usual one.
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public RGBA? Accent { get; set; } = RGBA.Refresh;
    public string AccentSide { get; set; } = "left";
    public double AccentSize { get; set; } = 10;
    public string? LogoPath { get; set; }
    public string Split { get; set; } = "firstLine";
    public TextStyle Line1 { get; set; } = Words(54, 800, RGBA.White);
    public TextStyle Line2 { get; set; } = Words(34, 500, RGBA.Refresh);
    public double LineGap { get; set; } = 6;
    public string Motion { get; set; } = "slide";
    public double Duration { get; set; } = 0.55;
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public TextAnimation? TextBuild { get; set; } = new() { Duration = 0.45, Stagger = 0.04 };
    public double TextDelay { get; set; } = 0.2;

    static TextStyle Words(double size, int weight, RGBA color) => new() { Size = size, Weight = weight, Color = color, HAlign = "leading", Shadow = false, LineSpacing = 2 };

    public static LowerThird[] Starters()
    {
        var caption = new LowerThird
        {
            Name = "Caption, middle", Position = "center", Width = 1500, Height = 150, Accent = null, Motion = "rise", Bar = new(0, 0, 0, 0.6), Corner = 14, Split = "none",
            TextBuild = new() { Unit = "line", Effect = "fade", Duration = 0.35, Stagger = 0.12 },
        };
        caption.Line1.HAlign = "center"; caption.Line1.Size = 46; caption.Line1.Weight = 700;
        return [new() { Name = "Bar, left" }, caption,
            new() { Name = "Name and title", Width = 900, Height = 170, Motion = "wipe", AccentSide = "bottom", AccentSize = 6, BarGradient = new(30 / 255.0, 52 / 255.0, 80 / 255.0, 0.9) }];
    }

    /// The words for each of the two lines.
    public (string First, string Below) Lines(string words)
    {
        var all = words.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return Split == "firstLine" && all.Length > 1 ? (all[0], string.Join("\n", all[1..])) : (string.Join("\n", all), "");
    }

    [JsonIgnore] public double OutLength => Motion == "cut" ? 0 : Duration * 0.8;

    double AccentWide => Accent != null && AccentSide == "left" ? AccentSize : 0;
    /// The logo's size in the bar, with nothing for one that isn't on this PC.
    Size Logo => CueScreens.Draw.Image(LogoPath) is { } img ? new(Height * 0.62 * img.PixelWidth / img.PixelHeight, Height * 0.62) : new(0, 0);

    static Size Needs(string text, TextStyle st, double width)
    {
        if (text == "") return new(0, 0);
        var (t, spans) = CueScreens.Draw.Ready(text, st);
        var l = CueScreens.Draw.Layout(t, st, st.Size, width, spans);
        return new(l.Width, l.Text.Height);
    }

    /// Where the bar is once it has come in.
    public Rect BarFor(string words)
    {
        double w = Width;
        if (GrowsWithText)
        {
            var (a, b) = Lines(words);
            double logo = Logo.Width is > 0 and var l ? l + Padding * 0.6 : 0;
            w = Math.Min(Width, Math.Max(Height * 1.5, Math.Max(Needs(a, Line1, 100000).Width, Needs(b, Line2, 100000).Width) + Padding * 2 + logo + AccentWide + 8));
        }
        w = Math.Max(1, w);
        double h = Math.Max(1, Height);
        return new(Position switch { "right" => CueScreens.Draw.W - Margin - w, "center" => (CueScreens.Draw.W - w) / 2, _ => Margin }, CueScreens.Draw.H - Bottom - h, w, h);
    }

    static double Ease(double p) => 1 - Math.Pow(1 - Math.Clamp(p, 0, 1), 3);
    static readonly Guid first = Guid.NewGuid(), second = Guid.NewGuid();

    /// With no `play` it is drawn finished and still.
    public void Draw(DrawingContext dc, string words, Playback? play = null)
    {
        double p = 1;
        if (play?.Start is { } start)
        {
            double t = (play.Now - start).TotalSeconds;
            p = Motion == "cut" ? 1 : Ease(t / Math.Max(0.01, Duration));
            play.Moving |= Motion != "cut" && t < Duration;
            play.Leaving = OutLength;
            if (play.End is { } end)
            {
                double gone = (play.Now - end).TotalSeconds;
                p = Math.Min(p, OutLength <= 0 ? 0 : 1 - Ease(gone / OutLength));
                play.Moving |= gone < OutLength;
            }
        }
        if (p <= 0.0001) return;
        var r = BarFor(words);
        double dx = 0, dy = 0, shows = 1;
        switch (Motion)
        {
            case "slide" when Position == "center": dy = (1 - p) * (r.Height + Bottom); break;
            case "slide": dx = (1 - p) * (r.Width + Margin) * (Position == "left" ? -1 : 1); break;
            case "wipe": shows = p; break;
            case "rise": dy = (1 - p) * 50; break;
        }
        dc.PushClip(new RectangleGeometry(new(0, 0, CueScreens.Draw.W, CueScreens.Draw.H)));
        dc.PushOpacity(Motion is "rise" or "fade" ? p : 1);
        dc.PushTransform(new TranslateTransform(dx, dy));
        dc.PushClip(new RectangleGeometry(new(Position == "right" ? r.Right - r.Width * shows : r.X, r.Y, r.Width * shows, r.Height)));
        dc.PushClip(new RectangleGeometry(r, Corner, Corner));
        Brush fill = BarGradient == null ? Bar.Brush : new LinearGradientBrush(Bar.Color, BarGradient.Color, 0);
        dc.DrawRectangle(fill, null, r);
        if (Accent != null)
            dc.DrawRectangle(Accent.Brush, null, AccentSide switch
            {
                "top" => new(r.X, r.Y, r.Width, Math.Max(0, AccentSize)),
                "bottom" => new(r.X, r.Bottom - AccentSize, r.Width, Math.Max(0, AccentSize)),
                _ => new(r.X, r.Y, Math.Max(0, AccentSize), r.Height),
            });
        Inner(dc, words, r, play);
        for (int i = 0; i < 5; i++) dc.Pop();
    }

    void Inner(DrawingContext dc, string words, Rect r, Playback? play)
    {
        double x = r.X + Padding + AccentWide, right = r.Right - Padding, room = r.Height - Padding * 0.7;
        if (Logo is { Width: > 0 } logo)
        {
            dc.DrawImage(CueScreens.Draw.Image(LogoPath), new(x, r.Y + (r.Height - logo.Height) / 2, logo.Width, logo.Height));
            x += logo.Width + Padding * 0.6;
        }
        if (right - x < 1 || room < 1) return;
        var (a, b) = Lines(words);
        double wide = right - x, ha = Needs(a, Line1, wide).Height, hb = Needs(b, Line2, wide).Height, gap = b == "" ? 0 : LineGap;
        double k = ha + hb > 0 ? Math.Min(1, Math.Max(0.1, (room - gap) / (ha + hb))) : 1;
        ha *= k; hb *= k;

        // The words start after the bar, and leave with it.
        Playback? then = null;
        if (play?.Start is { } start)
        {
            then = play.Inside ??= new();
            then.Start = start.AddSeconds(TextDelay);
            then.Frozen = play.Frozen;
            then.Moving = false;
        }
        double y = r.Y + (r.Height - ha - hb - gap) / 2;
        CueScreens.Draw.Words(dc, a, Line1, new(x, y, wide, ha), null, Line1.Animation ?? TextBuild, then, first);
        CueScreens.Draw.Words(dc, b, Line2, new(x, y + ha + gap, wide, hb), null, Line2.Animation ?? TextBuild, then, second);
        if (then != null) play!.Moving |= then.Moving;
    }
}

/// The lower thirds: each one on the left, the bar over a stand-in for the stream, and its settings on the right.
public class LowerThirdEditor : FieldPanel
{
    static Store Lib => Store.Shared;
    static readonly (string Title, string Words)[] Samples = [("A name", "Your Name\nWhat you do here"), ("A song", "Morning light on the hill\nEvening rest in the valley"), ("Scripture", "For God so loved the world\nJohn 3:16")];

    public Guid? Chosen { get; private set; }
    public SlideCanvas Canvas { get; } = new();
    readonly StackPanel list = new();
    readonly TextBlock none = Ui.Text("No lower thirds yet. Make one with New lower third.", 13, Ui.Subtle);
    int sample;
    bool second;
    string? backdrop;
    Playback? play;
    string built = "?";

    LowerThird? Design => Lib.Show.LowerThirds.FirstOrDefault(l => l.Id == Chosen);
    string Words => Samples[sample].Words;

    public LowerThirdEditor()
    {
        Background = Ui.Bg;
        Chosen = Lib.Show.LowerThirds.FirstOrDefault()?.Id;
        Canvas.Pressing += Flush;
        Canvas.Changed += Moved;
        Canvas.Paint = Paint;
        var add = Menu("New lower third", "Start from a ready-made one", () => LowerThird.Starters().Select(s => Ui.Item(s.Name, () => New(s))));
        add.Margin = new(10);
        var side = new DockPanel { Width = 190, Background = Ui.Surface };
        side.Children.Add(Ui.Dock(add, Dock.Bottom));
        side.Children.Add(Ui.Scroll(list));
        Children.Add(Ui.Dock(side, Dock.Left));
        Children.Add(Ui.Dock(new Border { Width = 300, Background = Ui.Surface, Child = Ui.Scroll(panel) }, Dock.Right));

        var words = new ComboBox { ItemsSource = Samples.Select(s => s.Title).ToList(), SelectedIndex = 0, Focusable = false, Width = 130, Margin = new(0, 0, 8, 0), ToolTip = "Words to try it with" };
        words.SelectionChanged += (_, _) => { sample = Math.Max(0, words.SelectedIndex); Refresh(); };
        var bar = new WrapPanel { Margin = new(14, 8, 14, 12) };
        foreach (var b in new UIElement[] { words, Ui.Button("Play in", () => Play(false), "Plays it here, not on the screens", true), Ui.Button("Play out", () => Play(true)), Ui.Button("Backdrop…", Backdrop, "A picture to see it over, such as a frame of your stream") }) bar.Children.Add(b);
        Children.Add(Ui.Dock(bar, Dock.Bottom));
        none.HorizontalAlignment = HorizontalAlignment.Center;
        var middle = new Grid();
        middle.Children.Add(Canvas); middle.Children.Add(none);
        Children.Add(middle);
        Loaded += (_, _) => Lib.Changed += Refresh;
        Unloaded += (_, _) => { Lib.Changed -= Refresh; play?.Stop(); };
        Refresh();
    }

    public static Window Window(Window? owner)
    {
        var e = new LowerThirdEditor();
        var w = new Window
        {
            Title = "Lower thirds", Owner = owner, Content = e, Width = 1240, Height = 700, MinWidth = 900, MinHeight = 450, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Bg, Foreground = Ui.Ink, FontFamily = Ui.Font, FontSize = 13,
        };
        w.Closing += (_, _) => e.Flush();
        w.PreviewKeyDown += (_, k) =>
        {
            if (k.Key == Key.F1) Live.Shared.Perform("clearAll");
            else if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox) return;
            else if (k.Key == Key.Z) Lib.Undo();
            else if (k.Key == Key.Y) Lib.Redo();
            else return;
            k.Handled = true;
        };
        return w;
    }

    // Changes

    void Edit(Action<LowerThird> a) { if (Design is { } d) Lib.EditShow(_ => a(d)); }
    void Restyle(Action<TextStyle> a) => Edit(d => a(second ? d.Line2 : d.Line1));
    TextStyle Look => Design is { } d ? second ? d.Line2 : d.Line1 : new();

    public void Choose(Guid id) { Flush(); Chosen = id; second = false; Refresh(); }
    public void New(LowerThird d)
    {
        Flush();
        Chosen = d.Id; second = false;
        Lib.EditShow(s => s.LowerThirds.Add(d));
    }
    void Copy()
    {
        Flush();
        if (Design is not { } d) return;
        var c = Json.Copy(d);
        c.Id = Guid.NewGuid(); c.Name += " copy";
        Chosen = c.Id;
        Lib.EditShow(s => s.LowerThirds.Insert(s.LowerThirds.IndexOf(d) + 1, c));
    }
    public void Delete()
    {
        Flush();
        if (Design is not { } d) return;
        var looks = Lib.Show.Looks.Where(l => l.Screens.Values.Any(s => s.LowerThirdID == d.Id)).ToList();
        if (App.Interactive && MessageBox.Show(System.Windows.Window.GetWindow(this)!, $"Delete \"{d.Name}\"?" + (looks.Count > 0 ? $" These looks will show the words in their theme again: {string.Join(", ", looks.Select(l => l.Name))}." : "")
            + " Ctrl+Z brings it back.", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        int at = Lib.Show.LowerThirds.IndexOf(d);
        Chosen = (Lib.Show.LowerThirds.ElementAtOrDefault(at + 1) ?? Lib.Show.LowerThirds.ElementAtOrDefault(at - 1))?.Id;
        Lib.EditShow(s =>
        {
            s.LowerThirds.Remove(d);
            foreach (var l in looks.SelectMany(l => l.Screens.Values)) if (l.LowerThirdID == d.Id) l.LowerThirdID = null;
        });
    }

    /// The bar was dragged or sized.
    void Moved()
    {
        if (Canvas.Slide.Elements.FirstOrDefault()?.Box is not { } b) return;
        Edit(d =>
        {
            var was = d.BarFor(Words);
            if (Math.Abs(b.W - was.Width) > 0.5) { d.Width = Math.Clamp(Math.Round(b.W), 100, Draw.W); d.GrowsWithText = false; }
            if (Math.Abs(b.H - was.Height) > 0.5) d.Height = Math.Clamp(Math.Round(b.H), 40, Draw.H);
            if (d.Position != "center") d.Margin = Math.Max(0, Math.Round(d.Position == "right" ? Draw.W - b.X - b.W : b.X));
            d.Bottom = Math.Max(0, Math.Round(Draw.H - b.Y - b.H));
        });
        Refresh();
    }

    /// Whether the current look shows the words this way on a screen.
    public void Use(Guid screen, bool on) => Edit(d =>
    {
        var look = Lib.CurrentLook;
        var mine = look.For(screen);
        mine.LowerThirdID = on ? d.Id : null;
        if (on && !mine.Layers.Contains("slide")) mine.Layers.Add("slide");
        look.Screens[screen] = mine;
    });

    // What shows

    void Play(bool leave)
    {
        Flush();
        play?.Stop();
        var now = DateTime.Now;
        var p = play = leave ? new() { Start = now.AddHours(-1), End = now } : new() { Start = now };
        Canvas.InvalidateVisual();
        if (leave) Back(p);
    }
    /// The bar comes back once it has been seen to leave.
    async void Back(Playback p)
    {
        await Task.Delay(TimeSpan.FromSeconds((Design?.OutLength ?? 0) + 0.8));
        if (play == p) { p.Stop(); play = null; Canvas.InvalidateVisual(); }
    }
    void Backdrop()
    {
        var d = new OpenFileDialog { Filter = MediaRef.FileFilter };
        if (d.ShowDialog(System.Windows.Window.GetWindow(this)) != true) return;
        backdrop = d.FileName;
        Canvas.InvalidateVisual();
    }

    void Paint(DrawingContext dc)
    {
        var all = new Rect(0, 0, Draw.W, Draw.H);
        if (Draw.Image(backdrop) is { } img) dc.DrawImage(img, Draw.Place(img.PixelWidth, img.PixelHeight, all.Size, null));
        else
        {
            // Someone speaking, more or less.
            dc.DrawRectangle(new LinearGradientBrush(System.Windows.Media.Color.FromRgb(82, 82, 82), System.Windows.Media.Color.FromRgb(31, 31, 31), 90), null, all);
            dc.DrawEllipse(new SolidColorBrush(System.Windows.Media.Color.FromRgb(102, 102, 102)), null, new(960, 420), 150, 150);
            dc.DrawRoundedRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(92, 92, 92)), null, new(650, 610, 620, 600), 120, 120);
        }
        if (Design is not { } d) return;
        if (play == null) d.Draw(dc, Words); else play.Draw(Canvas, () => d.Draw(dc, Words, play));
    }

    void Refresh()
    {
        if (Design == null) Chosen = Lib.Show.LowerThirds.FirstOrDefault()?.Id;
        list.Children.Clear();
        foreach (var d in Lib.Show.LowerThirds)
        {
            var row = new Border { Padding = new(12, 7, 8, 7), Cursor = Cursors.Hand, Background = d.Id == Chosen ? Ui.AccentSoft : Brushes.Transparent, Child = Ui.Text(d.Name, 13, d.Id == Chosen ? Ui.Accent : Ui.Ink) };
            row.MouseLeftButtonDown += (_, _) => Choose(d.Id);
            list.Children.Add(row);
        }
        Canvas.Visibility = Design == null ? Visibility.Collapsed : Visibility.Visible;
        none.Visibility = Design == null ? Visibility.Visible : Visibility.Collapsed;
        if (!Canvas.Busy)
        {
            var r = Design?.BarFor(Words) ?? default;
            Canvas.Show(new() { Elements = Design is { } d ? [new SlideElement { Id = d.Id, Kind = "shape", Box = new(r.X, r.Y, r.Width, r.Height) }] : [] }, Canvas.Theme);
            Canvas.Pick(Canvas.Slide.Elements.Select(e => e.Id));
        }
        Sync();
    }

    protected override void Sync()
    {
        var now = $"{Chosen} {second} {Design?.Split} {AnimationKey(Design?.TextBuild)} {Lib.CurrentLook.Id}";
        if (now != built) { built = now; BuildPanel(); }
        ShowNow();
        Canvas.InvalidateVisual();
    }

    ComboBox Pick((string Id, string Title)[] of, Func<LowerThird, string> get, Action<LowerThird, string> set, string tip)
    {
        var c = Choice(of.Select(x => x.Title), () => Array.FindIndex(of, x => x.Id == get(Design ?? new())), i => Edit(d => set(d, of[i].Id)), tip);
        c.Width = 196;
        return c;
    }

    void BuildPanel()
    {
        syncs.Clear();
        panel.Children.Clear();
        if (Design == null) return;
        LowerThird D() => Design ?? new();
        TextBox Num(Func<LowerThird, double> get, Action<LowerThird, double> set, double min, double max, string tip) => Number(() => get(D()), v => Edit(d => set(d, v)), min, max, tip);

        Head("Lower third");
        Row("Name", Wide(Field(() => D().Name, v => { if (v.Trim() != "") Edit(d => d.Name = v.Trim()); })));

        Head($"Show it in the \"{Lib.CurrentLook.Name}\" look on");
        foreach (var s in Lib.Show.Screens.Where(s => s.Role != "stage"))
        {
            var id = s.Id;
            Row("", Check(s.Name, () => Lib.CurrentLook.For(id).LowerThirdID == Chosen, v => Use(id, v), "The words on this screen show in this lower third"));
        }

        Head("Place");
        Row("Side", Pick([("left", "Left"), ("center", "Middle"), ("right", "Right")], d => d.Position, (d, v) => d.Position = v, "Where the bar sits. Drag it to move it."));
        Row("Size", Num(d => d.Width, (d, v) => d.Width = v, 100, 1920, "Width, or the widest it gets"), Num(d => d.Height, (d, v) => d.Height = v, 40, 1080, "Height"));
        Row("", Check("Fit the bar to the words", () => D().GrowsWithText, v => Edit(d => d.GrowsWithText = v)));
        Row("Edges", Num(d => d.Margin, (d, v) => d.Margin = v, 0, 1800, "From the side"), Num(d => d.Bottom, (d, v) => d.Bottom = v, 0, 1040, "From the bottom"), Num(d => d.Padding, (d, v) => d.Padding = v, 0, 120, "Space around the words"));

        Head("Bar");
        Row("Color", Color("Color of the bar", () => D().Bar, c => Edit(d => d.Bar = c)), Ui.Text("fades to ", 12, Ui.Muted), Color("A second color, across the bar", () => D().BarGradient, c => Edit(d => d.BarGradient = c), () => Edit(d => d.BarGradient = null)));
        Row("Corners", Num(d => d.Corner, (d, v) => d.Corner = v, 0, 90, "How rounded the corners are"));
        Row("Accent", Color("A stripe along one edge", () => D().Accent, c => Edit(d => d.Accent = c), () => Edit(d => d.Accent = null)), Num(d => d.AccentSize, (d, v) => d.AccentSize = v, 2, 40, "How thick the stripe is"));
        Row("", Pick([("left", "Left edge"), ("top", "Top edge"), ("bottom", "Bottom edge")], d => d.AccentSide, (d, v) => d.AccentSide = v, "Which edge the stripe is on"));
        var logo = Ui.Text("", 12, Ui.Muted);
        logo.MaxWidth = 190;
        syncs.Add(() => logo.Text = D().LogoPath is { } p ? Path.GetFileName(p) + (File.Exists(p) ? "" : " (not on this PC)") : "None");
        Row("Logo", logo);
        Row("", Ui.Button("Choose…", () =>
        {
            var o = new OpenFileDialog { Filter = MediaRef.FileFilter };
            if (o.ShowDialog(System.Windows.Window.GetWindow(this)) == true && MediaRef.From(o.FileName) is { Kind: "image" } m) Edit(d => d.LogoPath = m.Path);
        }, "A picture before the words"), Ui.Button("Remove", () => Edit(d => d.LogoPath = null)));

        Head("Words");
        Row("Lines", Pick([("firstLine", "First one big, the rest below"), ("none", "All the same")], d => d.Split, (d, v) => { d.Split = v; second = false; }, "Which words go on the second line"));
        if (D().Split == "firstLine")
        {
            Row("Gap", Num(d => d.LineGap, (d, v) => d.LineGap = v, -10, 60, "Space between the first line and the rest"));
            void To(bool b) { Flush(); second = b; Sync(); }
            Row("Change", Switch("First line", "The settings below are the first line's", () => !second, () => To(false)), Switch("The rest", "The settings below are the other lines'", () => second, () => To(true)));
        }
        var font = Choice(Families, () => Families.IndexOf(Look.Font), i => Restyle(s => s.Font = Families[i]), "Font");
        font.Width = 196; font.Margin = new(0, 0, 4, 0);
        Row("", font, Number(() => Look.Size, v => Restyle(s => s.Size = v), 8, 600, "Size"));
        Row("", Switch("B", "Bold", () => Look.Weight >= 600, () => Restyle(s => s.Weight = s.Weight >= 600 ? 400 : 700)), Switch("I", "Italic", () => Look.Italic, () => Restyle(s => s.Italic = !s.Italic)),
            Color("Color of the words", () => Look.Color, c => Restyle(s => s.Color = c)), Check("All caps", () => Look.Uppercase, v => Restyle(s => s.Uppercase = v)));
        Row("Across", [.. new[] { "Left", "Center", "Right" }.Select((t, i) => Switch(t, t, () => Look.HAlign == Across[i], () => Restyle(s => s.HAlign = Across[i])))]);
        Effects(() => Look, Restyle);

        Head("How the bar comes in");
        Row("", Pick([("slide", "Slide in"), ("wipe", "Wipe on"), ("rise", "Rise"), ("fade", "Fade"), ("cut", "Cut")], d => d.Motion, (d, v) => d.Motion = v, "It goes out the same way"));
        Row("Takes", Num(d => d.Duration, (d, v) => d.Duration = v, 0.1, 5, "Seconds"), Ui.Text("seconds", 12, Ui.Muted));
        Row("Words", Num(d => d.TextDelay, (d, v) => d.TextDelay = v, 0, 5, "Seconds after the bar starts"), Ui.Text("seconds later", 12, Ui.Muted));
        Animation(() => Design?.TextBuild, (a, show) => { Edit(d => d.TextBuild = a); if (show) Play(false); }, () => { Flush(); Play(false); });

        Head("This lower third");
        Row("", Ui.Button("Duplicate", Copy), Ui.Button("Delete", Delete));
    }
}
