using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace CueScreens;

/// The slide editor, in the operator window in place of the slide grid: the slide, every slide in a strip below it,
/// and on the right the selected object's settings, the objects and the slide's own settings.
public class SlideEditor : DockPanel
{
    static Store Lib => Store.Shared;
    const string SlideData = "HCOGPresenter.Slide", ObjectData = "HCOGPresenter.Objects";

    readonly Guid pid;
    Guid sid;
    readonly Action done;
    public SlideCanvas Canvas { get; } = new();
    readonly StackPanel panel = new() { Margin = new(14) }, objects = new();
    readonly StackPanel strip = new() { Orientation = Orientation.Horizontal, Margin = new(12, 8, 12, 8) };
    readonly TextBlock live = Ui.Text("ON SCREEN NOW", 11, Ui.Program, FontWeights.Bold);

    /// What each field does to show the slide as it is now.
    readonly List<Action> syncs = [];
    string built = "";
    bool syncing;
    /// A field typed in and not applied yet.
    (TextBox Box, Action Apply)? pending;

    public SlideEditor(Guid presentation, Guid slide, Action done)
    {
        pid = presentation; sid = slide; this.done = done;
        Background = Ui.Bg;
        Canvas.Pressing += Flush;
        Canvas.PickedChanged += Sync;
        Canvas.Changed += Save;
        Canvas.Menu = ObjectMenu;

        Children.Add(Ui.Dock(Header(), Dock.Top));
        var side = new Border { Width = 300, Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new(1, 1, 0, 0), Child = Ui.Scroll(panel) };
        Children.Add(Ui.Dock(side, Dock.Right));
        var rail = new ScrollViewer { Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        Children.Add(Ui.Dock(new DockPanel { Background = Ui.Surface, Height = 136, Children = { Ui.Dock(AddSlides(), Dock.Right), rail } }, Dock.Bottom));
        Children.Add(Canvas);
        Refresh();
    }

    // The slide in the library

    (Presentation P, SlideGroup G, int I)? Find()
    {
        if (Lib.Presentation(pid) is not { } p) return null;
        foreach (var g in p.Groups) if (g.Slides.FindIndex(s => s.Id == sid) is >= 0 and var i) return (p, g, i);
        return null;
    }

    /// Follows the library after any change. False when the presentation is gone.
    public bool Refresh()
    {
        if (Lib.Presentation(pid) is not { } p) return false;
        if (Find() == null) sid = p.Groups.SelectMany(g => g.Slides).FirstOrDefault()?.Id ?? Guid.Empty;
        if (!Canvas.Busy)
        {
            var now = Find() is { } f ? f.G.Slides[f.I] : new Slide { Id = Guid.Empty };
            var theme = Lib.ThemeFor(p);
            if (theme != Canvas.Theme || Json.Write(now) != Json.Write(Canvas.Slide)) Canvas.Show(Json.Copy(now), theme);
            else Canvas.InvalidateVisual();                     // the theme may have been edited
        }
        BuildStrip(p);
        Sync();
        return true;
    }

    public void ShowLive() =>
        live.Visibility = new[] { Live.Shared.Slide, Live.Shared.Announcement }.Any(c => Live.Shared.PlaySlide(c)?.Slide.Id == sid) ? Visibility.Visible : Visibility.Collapsed;

    void Save()
    {
        if (Find() is { } f && Json.Write(f.G.Slides[f.I]) != Json.Write(Canvas.Slide))
        {
            var copy = Json.Copy(Canvas.Slide);
            Lib.Edit(f.P, () => f.G.Slides[f.I] = copy);
        }
        Canvas.InvalidateVisual();
        Sync();
    }

    void Change(Action a) { Finish(); a(); Save(); }

    /// Applies whatever is still being typed.
    public void Finish() { Flush(); Canvas.EndTyping(); }
    void Flush()
    {
        if (pending is not { } p) return;
        pending = null;
        p.Apply();
        Sync();
    }

    public void Open(Guid slide)
    {
        Finish();
        Canvas.Pick([]);
        sid = slide;
        Refresh();
        ShowLive();
    }

    // Changes to what is selected

    /// The selected text boxes, or every text box when nothing is selected.
    List<SlideElement> Texts => (Canvas.Selected is { Count: > 0 } s ? s : Canvas.Slide.Elements).Where(e => e.Kind == "text").ToList();
    TextStyle Look => Texts.FirstOrDefault()?.Style ?? Canvas.Theme.Text;
    SlideElement? First => Canvas.Selected.FirstOrDefault();

    void Each(Action<SlideElement> a) => Change(() => { foreach (var e in Canvas.Selected) a(e); });
    void EachText(Action<SlideElement> a) => Change(() => { foreach (var e in Texts) a(e); });
    void Restyle(Action<TextStyle> a) => EachText(e => a(e.Style ??= Json.Copy(Canvas.Theme.Text)));

    /// The words selected while typing, else the whole text box.
    void Words(DependencyProperty p, Func<object> value, Action<TextStyle> whole)
    {
        if (Canvas.SelectedWords is { } w) w.ApplyPropertyValue(p, value()); else Restyle(whole);
    }
    void Toggle(RoutedUICommand command, Action whole)
    {
        if (Canvas.SelectedWords != null) command.Execute(null, Canvas.WordsBox); else whole();
    }
    void UnderlineAll()
    {
        bool on = !Underlined;
        EachText(e =>
        {
            if (e.Spans == null || e.Spans.Sum(s => s.Text.Length) != e.Text.Length) e.Spans = [new() { Text = e.Text }];
            foreach (var s in e.Spans) s.Underline = on ? true : null;
        });
    }
    bool Underlined => Texts.FirstOrDefault()?.Spans is { Count: > 0 } s && s.All(x => x.Underline == true);

    public void Add(SlideElement e)
    {
        if (Find() == null) return;
        Change(() => { Canvas.Slide.Elements.Add(e); Canvas.Pick([e.Id]); });
    }
    void AddShape(string kind, bool pill = false) => Add(new()
    {
        Kind = "shape", Shape = kind, Name = pill ? "Pill" : "", CornerRadius = pill ? 999 : 0,
        Box = kind == "line" ? new(460, 520, 1000, 40) : pill ? new(1440, 80, 400, 120) : new(660, 290, 600, 500),
        Fill = kind == "line" ? null : RGBA.Refresh, Stroke = kind == "line" ? RGBA.White : null, StrokeWidth = kind == "line" ? 6 : 0,
    });
    /// A box of the file's shape in the middle, at most two thirds of the slide.
    void AddMedia(MediaRef m)
    {
        if (m.Kind is not ("image" or "video")) return;
        m = Json.Copy(m);
        m.Id = Guid.NewGuid();
        m.Muted = m.Kind == "video";
        double aspect = m.Kind == "image" && Draw.Image(m.Path) is { } img ? (double)img.PixelWidth / img.PixelHeight : 16 / 9.0;
        double w = Math.Min(Draw.W * 0.6, Draw.H * 0.66 * aspect), h = w / aspect;
        Add(new() { Kind = "media", Media = m, Box = new(Math.Round((Draw.W - w) / 2), Math.Round((Draw.H - h) / 2), Math.Round(w), Math.Round(h)) });
    }
    MediaRef? ChooseFile()
    {
        var d = new OpenFileDialog { Filter = MediaRef.FileFilter };
        return d.ShowDialog(Window.GetWindow(this)) == true && MediaRef.From(d.FileName) is { Kind: not "audio" } m ? m : null;
    }

    void Delete() => Change(() => Canvas.Slide.Elements.RemoveAll(e => Canvas.Picked.Contains(e.Id) && !e.Locked));
    void AddCopies(IEnumerable<SlideElement> es) => Change(() =>
    {
        var copies = es.Select(Json.Copy).ToList();
        foreach (var c in copies) { c.Id = Guid.NewGuid(); var b = Canvas.BoxOf(c); c.Box = new(b.X + 30, b.Y + 30, b.W, b.H); }
        Canvas.Slide.Elements.AddRange(copies);
        Canvas.Pick(copies.Select(c => c.Id));
    });
    public void Duplicate() { Finish(); if (First != null) AddCopies(Canvas.Selected); }
    void Copy()
    {
        Finish();
        var d = new DataObject(ObjectData, Json.Write(Canvas.Selected));
        var words = string.Join("\n", Canvas.Selected.Where(e => e.Kind == "text").Select(e => e.Text));
        if (words != "") d.SetText(words);
        try { Clipboard.SetDataObject(d, true); } catch (COMException) { }          // another app is holding the clipboard
    }
    void Paste()
    {
        if (Find() == null) return;
        try
        {
            if (Clipboard.GetData(ObjectData) is string s) AddCopies(Json.Read<List<SlideElement>>(s));
            else if (Clipboard.GetText().ReplaceLineEndings("\n").Trim() is not "" and var t) Add(new() { Text = t, Box = new(260, 340, 1400, 400) });
        }
        catch (Exception e) when (e is COMException or System.Text.Json.JsonException) { }
    }
    void Order(string to) => Change(() => Arranger.Order(Canvas.Slide.Elements, Canvas.Picked, to));

    /// True when the key was the editor's. Keys that move the live slide do nothing here, so an edit can't change the screens.
    public bool Key(KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (Canvas.Typing && e.Key == System.Windows.Input.Key.Escape) { Finish(); return true; }
        if (Keyboard.FocusedElement is TextBoxBase) return false;
        void Nudge(double x, double y)
        {
            if (First != null) Each(o => { if (o.Locked) return; var b = Canvas.BoxOf(o); o.Box = new(b.X + x * (shift ? 10 : 1), b.Y + y * (shift ? 10 : 1), b.W, b.H); });
        }
        switch (e.Key, ctrl)
        {
            case (System.Windows.Input.Key.Left, false): Nudge(-1, 0); return true;
            case (System.Windows.Input.Key.Right, false): Nudge(1, 0); return true;
            case (System.Windows.Input.Key.Up, false): Nudge(0, -1); return true;
            case (System.Windows.Input.Key.Down, false): Nudge(0, 1); return true;
            case (System.Windows.Input.Key.Space or System.Windows.Input.Key.PageUp or System.Windows.Input.Key.PageDown, false): return true;
            case (System.Windows.Input.Key.Delete or System.Windows.Input.Key.Back, false): Delete(); return true;
            case (System.Windows.Input.Key.Escape, false): Canvas.Pick([]); return true;
            case (System.Windows.Input.Key.Enter, false): Canvas.StartTyping(); return true;
            case (System.Windows.Input.Key.A, true): Canvas.Pick(Canvas.Slide.Elements.Where(x => x.Opacity > 0.001).Select(x => x.Id)); return true;
            case (System.Windows.Input.Key.C, true): if (First != null) Copy(); return true;
            case (System.Windows.Input.Key.X, true): if (First != null) { Copy(); Delete(); } return true;
            case (System.Windows.Input.Key.V, true): Paste(); return true;
            case (System.Windows.Input.Key.D, true): Duplicate(); return true;
            default: return false;
        }
    }

    // Controls

    static Button Menu(string title, string tip, Func<IEnumerable<Control>> items)
    {
        Button b = null!;
        b = Ui.Button(title + "  ▾", () =>
        {
            var m = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
            foreach (var i in items()) m.Items.Add(i);
            m.IsOpen = true;
        }, tip);
        return b;
    }

    static CheckBox Box(string title, string? tip, Action<bool> set)
    {
        var c = new CheckBox { Content = title, ToolTip = tip, Foreground = Ui.Ink, Focusable = false, MinWidth = 0, Margin = new(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }
    CheckBox Check(string title, Func<bool> get, Action<bool> set, string? tip = null)
    {
        var c = Box(title, tip, set);
        syncs.Add(() => c.IsChecked = get());
        return c;
    }

    Button Switch(string title, string tip, Func<bool> on, Action click)
    {
        var b = Ui.Button(title, click, tip);
        syncs.Add(() => { b.Background = on() ? Ui.AccentSoft : Ui.Raised; b.Foreground = on() ? Ui.Accent : Ui.Ink; });
        return b;
    }

    TextBox Field(Func<string> get, Action<string> set, double height = 0, string? tip = null)
    {
        var t = new TextBox { ToolTip = tip, MinWidth = 0, Margin = new(0, 0, 4, 0) };
        if (height > 0) { t.Height = height; t.AcceptsReturn = true; t.TextWrapping = TextWrapping.Wrap; t.VerticalContentAlignment = VerticalAlignment.Top; t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
        t.TextChanged += (_, _) => { if (!syncing) pending = (t, () => set(t.Text.ReplaceLineEndings("\n"))); };
        t.LostKeyboardFocus += (_, _) => Flush();
        t.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && height == 0) { Flush(); e.Handled = true; } };
        syncs.Add(() => { if (pending?.Box != t && t.Text.ReplaceLineEndings("\n") != get()) t.Text = get(); });
        return t;
    }
    TextBox Number(Func<double> get, Action<double> set, double min, double max, string tip)
    {
        var t = Field(() => Math.Round(get(), 1).ToString(CultureInfo.CurrentCulture),
            s => { if (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) && double.IsFinite(v)) set(Math.Clamp(v, min, max)); }, 0, tip);
        t.Width = 62;
        return t;
    }

    ComboBox Choice(IEnumerable<string> items, Func<int> get, Action<int> set, string tip)
    {
        var c = new ComboBox { ItemsSource = items.ToList(), Focusable = false, ToolTip = tip, MinWidth = 0 };
        c.SelectionChanged += (_, _) => { if (!syncing && c.SelectedIndex >= 0) set(c.SelectedIndex); };
        syncs.Add(() => c.SelectedIndex = get());
        return c;
    }

    static readonly string[] Palette = ["#FFFFFF", "#E6E7E8", "#ABABAB", "#5C6670", "#2E2E2E", "#000000", "#CAE7F9", "#4FA3E0", "#27415A", "#4FD8C4",
        "#91A98C", "#3C7A4B", "#F2E6B8", "#F2B84B", "#E07B39", "#EF4136", "#8E2A2A", "#B68E8C", "#9D90B3", "#5B3F8C"];

    /// A color, with how solid it is. `none` takes it off.
    Button Color(string tip, Func<RGBA?> get, Action<RGBA> set, Action? none = null)
    {
        var patch = new Border { Width = 18, Height = 18, CornerRadius = new(3), BorderBrush = Ui.Subtle, BorderThickness = new(1) };
        var b = Ui.Button("", () => { }, tip);
        b.Content = patch; b.Padding = new(5, 3, 5, 3);
        syncs.Add(() => patch.Background = get()?.Brush ?? Brushes.Transparent);
        b.Click += (_, _) =>
        {
            var now = get();
            double solid = now?.A is > 0 and var a ? a : 1;
            var pop = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
            void Use(RGBA c) { pop.IsOpen = false; set(c); }
            var grid = new UniformGrid { Columns = 10 };
            foreach (var hex in Palette)
            {
                var p = new Border { Width = 22, Height = 22, Margin = new(1), CornerRadius = new(3), Background = Ui.B(hex), Cursor = Cursors.Hand };
                p.MouseLeftButtonUp += (_, _) => { var c = RGBA.Hex(hex)!; Use(new(c.R, c.G, c.B, solid)); };
                grid.Children.Add(p);
            }
            var code = new TextBox { Text = now?.HexString ?? "#FFFFFF", Width = 96, Margin = new(0, 0, 6, 0), ToolTip = "Any color, like #27415A" };
            var percent = new TextBox { Text = Math.Round(solid * 100).ToString(CultureInfo.CurrentCulture), Width = 56, MinWidth = 0, Margin = new(0, 0, 6, 0), ToolTip = "How solid, in percent" };
            void Typed()
            {
                if (RGBA.Hex(code.Text) is not { } c || !double.TryParse(percent.Text, out var s) || !double.IsFinite(s)) return;
                Use(new(c.R, c.G, c.B, Math.Clamp(s / 100, 0, 1)));
            }
            foreach (var t in new[] { code, percent }) t.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { Typed(); e.Handled = true; } };
            var row = Ui.Row(code, percent, Ui.Text("%   ", 12, Ui.Muted), Ui.Button("Use", Typed, null, true));
            if (none != null) row.Children.Add(Ui.Button("None", () => { pop.IsOpen = false; none(); }));
            row.Margin = new(1, 8, 0, 0);
            pop.Child = new Border { Background = Ui.Header, BorderBrush = Ui.Line, BorderThickness = new(1), CornerRadius = new(6), Padding = new(8), Child = Ui.Column(grid, row) };
            pop.IsOpen = true;
        };
        return b;
    }

    void Head(string s) { var h = Ui.Caps(s); h.Margin = new(0, panel.Children.Count == 0 ? 0 : 18, 0, 6); panel.Children.Add(h); }
    void Row(string label, params UIElement[] items)
    {
        var w = new WrapPanel { Margin = new(0, 2, 0, 4) };
        if (label != "") { var t = Ui.Text(label, 12, Ui.Muted); t.Width = 66; w.Children.Add(t); }
        foreach (var i in items) w.Children.Add(i);
        panel.Children.Add(w);
    }

    // The top bar

    WrapPanel Header()
    {
        var w = new WrapPanel { Background = Ui.Surface };
        void Put(params UIElement[] es) { var r = Ui.Row(es); r.Margin = new(10, 6, 6, 6); w.Children.Add(r); }
        Put(Ui.Button("Done", done, "Back to the slides", true), live);
        IEnumerable<Control> Media()
        {
            yield return Ui.Item("Choose a file…", () => { if (ChooseFile() is { } m) AddMedia(m); });
            foreach (var m in Lib.Show.Media.Where(m => m.Kind is "image" or "video")) yield return Ui.Item(m.Name.Replace("_", "__"), () => AddMedia(m));
        }
        Put(Ui.Button("+ Text", () => Add(new() { Text = "Text", Box = new(460, 390, 1000, 300) }), "Add a text box"),
            Menu("+ Shape", "Add a shape", () => [Ui.Item("Rectangle", () => AddShape("rectangle")), Ui.Item("Ellipse", () => AddShape("ellipse")), Ui.Item("Line", () => AddShape("line")),
                Ui.Item("Triangle", () => AddShape("triangle")), Ui.Item("Pill", () => AddShape("rectangle", true))]),
            Menu("+ Picture", "Add a picture or video", Media));
        void Align(string to) => Change(() => Arranger.Align(Canvas.Selected, Canvas.BoxOf, to));
        void Space(bool across) => Change(() => Arranger.Distribute(Canvas.Selected, Canvas.BoxOf, across));
        Put(Menu("Align", "Line up what is selected: to the slide, or to each other when there are several", () => [
                Ui.Item("Left", () => Align("left")), Ui.Item("Center", () => Align("center")), Ui.Item("Right", () => Align("right")), new Separator(),
                Ui.Item("Top", () => Align("top")), Ui.Item("Middle", () => Align("middle")), Ui.Item("Bottom", () => Align("bottom")), new Separator(),
                Ui.Item("Space evenly across", () => Space(true)), Ui.Item("Space evenly down", () => Space(false))]),
            Menu("Arrange", "Put what is selected in front of or behind the rest", OrderItems));
        var snap = Box("Snap", "Snap to the middle, the edges, the safe area and other objects. Hold Ctrl to move freely.", v => Canvas.Snap = v);
        snap.IsChecked = true;
        Put(snap, Box("Guides", "A grid, the middle and the safe area", v => { Canvas.Guides = v; Canvas.InvalidateVisual(); }));
        Put(Ui.Button("↶", () => { Finish(); Lib.Undo(); }, "Undo (Ctrl+Z)"), Ui.Button("↷", () => { Finish(); Lib.Redo(); }, "Redo (Ctrl+Y)"),
            Ui.Button("Edit as text…", () => { Finish(); if (Lib.Presentation(pid) is { } p) Dialogs.EditAsText(Window.GetWindow(this)!, p); }, "Edit all the words at once"));
        return w;
    }

    IEnumerable<Control> OrderItems() => [Ui.Item("Bring to front", () => Order("front")), Ui.Item("Bring forward", () => Order("forward")),
        Ui.Item("Send backward", () => Order("backward")), Ui.Item("Send to back", () => Order("back"))];

    ContextMenu ObjectMenu()
    {
        var m = new ContextMenu();
        if (First != null)
        {
            m.Items.Add(Ui.Item("Copy", Copy));
            m.Items.Add(Ui.Item("Duplicate", Duplicate));
            m.Items.Add(new Separator());
            foreach (var i in OrderItems()) m.Items.Add(i);
            m.Items.Add(new Separator());
            bool locked = Canvas.Selected.All(e => e.Locked);
            m.Items.Add(Ui.Item(locked ? "Unlock" : "Lock", () => Each(e => e.Locked = !locked)));
            m.Items.Add(Ui.Item("Delete", Delete));
        }
        else m.Items.Add(Ui.Item("Paste", Paste));
        return m;
    }

    // The right side

    void Sync()
    {
        var kinds = string.Join(",", Canvas.Selected.Select(e => e.Kind)) + Texts.Any() + (First is { Kind: "text", Box.IsSafe: true });
        if (kinds != built) { built = kinds; BuildPanel(); }
        syncing = true;
        foreach (var s in syncs) s();
        syncing = false;
        BuildObjects();
    }

    static readonly List<string> Families = [.. Fonts.SystemFontFamilies.Select(f => f.Source).Append("Figtree").Distinct().Order()];
    static readonly string[] Across = ["leading", "center", "trailing"], Down = ["top", "middle", "bottom"];
    static readonly string[] Kinds = ["", "cut", "dissolve", "dip", "push", "cover", "wipe", "zoom"];

    void BuildPanel()
    {
        syncs.Clear();
        panel.Children.Clear();
        if (Texts.Any()) TextPanel();
        if (First != null) ObjectPanel();
        Head("Objects");
        (objects.Parent as Panel)?.Children.Remove(objects);
        panel.Children.Add(objects);
        SlidePanel();
    }

    void TextPanel()
    {
        Head(First == null ? "All the words on this slide" : "Words");
        var font = Choice(Families, () => Families.IndexOf(Look.Font), i => Words(TextElement.FontFamilyProperty, () => Draw.Family(Families[i]), s => s.Font = Families[i]), "Font");
        font.Width = 196; font.Margin = new(0, 0, 4, 0);
        Row("", font, Number(() => Look.Size, v => Words(TextElement.FontSizeProperty, () => Canvas.WordsBox!.Document.FontSize * v / Look.Size, s => s.Size = v), 8, 600, "Size"));
        Row("", Switch("B", "Bold (Ctrl+B while typing)", () => Look.Weight >= 600, () => Toggle(EditingCommands.ToggleBold, () => { int w = Look.Weight >= 600 ? 400 : 700; Restyle(s => s.Weight = w); })),
            Switch("I", "Italic (Ctrl+I while typing)", () => Look.Italic, () => Toggle(EditingCommands.ToggleItalic, () => { bool on = !Look.Italic; Restyle(s => s.Italic = on); })),
            Switch("U", "Underline (Ctrl+U while typing)", () => Underlined, () => Toggle(EditingCommands.ToggleUnderline, UnderlineAll)),
            Color("Color of the words", () => Look.Color, c => Words(TextElement.ForegroundProperty, () => c.Brush, s => s.Color = c)),
            Color("Highlight the words selected while typing", () => null, c => Canvas.SelectedWords?.ApplyPropertyValue(TextElement.BackgroundProperty, c.Brush),
                () => Canvas.SelectedWords?.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Transparent)));
        Row("Across", [.. new[] { "Left", "Center", "Right" }.Select((t, i) => Switch(t, t, () => Look.HAlign == Across[i], () => Restyle(s => s.HAlign = Across[i])))]);
        Row("Down", [.. new[] { "Top", "Middle", "Bottom" }.Select((t, i) => Switch(t, t, () => Look.VAlign == Down[i], () => Restyle(s => s.VAlign = Down[i])))]);
        Row("Lines", Number(() => Look.LineSpacing, v => Restyle(s => s.LineSpacing = v), -100, 300, "Space between lines"),
            Check("All caps", () => Look.Uppercase, v => Restyle(s => s.Uppercase = v)));
        Row("Outline", Number(() => Look.Outline, v => Restyle(s => s.Outline = v), 0, 40, "Outline around the letters; 0 is none"),
            Color("Outline color", () => Look.OutlineColor, c => Restyle(s => s.OutlineColor = c)));
        Row("", Check("Shadow", () => Look.Shadow, v => Restyle(s => s.Shadow = v)), Check("Shrink to fit", () => Look.ShrinkToFit, v => Restyle(s => s.ShrinkToFit = v)));
        IEnumerable<Control> LiveWords()
        {
            foreach (var t in new[] { "{time}", "{time:seconds}", "{date}", "{day}" }.Concat(Lib.Show.Timers.Select(t => $"{{timer:{t.Name}}}")))
                yield return Ui.Item(t.Replace("_", "__"), () => EachText(e => { var now = e.Text + t; e.Spans = RichWords.Refit(e.Spans, now); e.Text = now; }));
        }
        Row("", Ui.Button("Use the theme's look", () => EachText(e => e.Style = null), "Take off this slide's own font, size and color"),
            Menu("Live words", "Words that keep themselves current on every screen", LiveWords));
    }

    void ObjectPanel()
    {
        bool one = Canvas.Selected.Count == 1;
        Head(one ? "Object" : $"{Canvas.Selected.Count} objects");
        if (one) Row("Name", Wide(Field(() => First?.Name ?? "", v => Each(e => e.Name = v.Trim()), 0, "Shown in the list of objects")));
        if (First!.Kind != "media") Row("Fill", Color("Fill", () => First?.Fill, c => Each(e => e.Fill = c), () => Each(e => e.Fill = null)));
        Row("Border", Color("Border color", () => First?.Stroke, c => Each(e => { e.Stroke = c; if (e.StrokeWidth == 0) e.StrokeWidth = 4; }), () => Each(e => { e.Stroke = null; e.StrokeWidth = 0; })),
            Number(() => First?.StrokeWidth ?? 0, v => Each(e => { e.StrokeWidth = v; e.Stroke ??= RGBA.White; }), 0, 100, "Border width"));
        Row("Corners", Number(() => First?.CornerRadius ?? 0, v => Each(e => e.CornerRadius = v), 0, 999, "How rounded the corners are"));
        if (one && First is { Kind: "text", Box.IsSafe: true }) { var t = Ui.Text("In the theme's text box. Drag it to place it yourself.", 11, Ui.Subtle); t.TextWrapping = TextWrapping.Wrap; panel.Children.Add(t); }
        else if (one)
        {
            TextBox Side(string tip, Func<Box, double> get, Action<Box, double> set, double min) => Number(() => First is { } e ? get(Canvas.BoxOf(e)) : 0,
                v => Each(e => { var b = Canvas.BoxOf(e); b = new(b.X, b.Y, b.W, b.H); set(b, v); e.Box = b; }), min, 10000, tip);
            Row("Place", Side("From the left", b => b.X, (b, v) => b.X = v, -10000), Side("From the top", b => b.Y, (b, v) => b.Y = v, -10000));
            Row("Size", Side("Width", b => b.W, (b, v) => b.W = v, 1), Side("Height", b => b.H, (b, v) => b.H = v, 1));
            if (First.Kind == "text") Row("", Ui.Button("Back to the theme's text box", () => Each(e => e.Box = CueScreens.Box.Safe)));
        }
        if (First.Kind == "media") Row("", Ui.Button("Fill the slide", () => Each(e => e.Box = new(0, 0, Draw.W, Draw.H))));
        Row("Turn", Number(() => First?.Rotation ?? 0, v => Each(e => e.Rotation = v), -360, 360, "Degrees"),
            Check("Flip", () => First?.FlipX == true, v => Each(e => e.FlipX = v), "Left to right"), Check("Upside down", () => First?.FlipY == true, v => Each(e => e.FlipY = v)));
        Row("Solid", Number(() => (First?.Opacity ?? 1) * 100, v => Each(e => e.Opacity = v / 100), 0, 100, "Percent; lower lets what is behind show through"),
            Check("Lock", () => First?.Locked == true, v => Each(e => e.Locked = v), "It can't be moved or sized on the slide"),
            Check("Keep shape", () => First?.KeepsShape == true, v => Each(e => e.KeepsShape = v), "Width and height change together"));
    }

    static T Wide<T>(T e) where T : FrameworkElement { e.Width = 196; return e; }
    static T Full<T>(T e) where T : FrameworkElement { e.Width = 262; return e; }

    void SlidePanel()
    {
        Slide S() => Canvas.Slide;
        Head("This slide");
        Row("Label", Wide(Field(() => S().Label, v => Change(() => S().Label = v.Trim()))));
        panel.Children.Add(Ui.Text("Notes for the stage display", 12, Ui.Muted));
        Row("", Full(Field(() => S().Notes, v => Change(() => S().Notes = v), 64)));
        panel.Children.Add(Ui.Text("Chords", 12, Ui.Muted));
        Row("", Full(Field(() => S().Chords ?? "", v => Change(() => S().Chords = v.Trim() == "" ? null : v), 64,
            "The words with each chord in brackets before its syllable: [G]Amazing [D]grace")));
        Row("", Check("Skip this slide", () => !S().Enabled, v => Change(() => S().Enabled = !v)));
        Row("Move on", Number(() => S().AutoAdvance ?? 0, v => Change(() => S().AutoAdvance = v < 0.5 ? null : v), 0, 86400, "Seconds until the next slide comes by itself; 0 is never"), Ui.Text("seconds (0: never)", 12, Ui.Muted));
        Row("Color", Color("A color behind the words, over the theme's background", () => S().Background, c => Change(() => S().Background = c), () => Change(() => S().Background = null)));
        var media = Ui.Text("", 12, Ui.Muted);
        media.MaxWidth = 190;
        syncs.Add(() => media.Text = S().Media?.Name ?? "None");
        Row("Behind", media);
        Row("", Ui.Button("Choose…", () => { if (ChooseFile() is { } m) Change(() => S().Media = m); }, "A picture or video that comes in with this slide"), Ui.Button("Remove", () => Change(() => S().Media = null)));
        var how = Choice(["The presentation's", "Cut", "Dissolve", "Dip", "Push", "Cover", "Wipe", "Zoom"], () => S().Transition is { } t ? Array.IndexOf(Kinds, t.Kind) : 0,
            i => Change(() => { if (i == 0) S().Transition = null; else (S().Transition ??= new()).Kind = Kinds[i]; }), "How the words come in");
        how.Width = 130; how.Margin = new(0, 0, 4, 0);
        Row("Comes in", how, Number(() => S().Transition?.Duration ?? 0, v => Change(() => { if (S().Transition is { } t) t.Duration = v; }), 0, 30, "Seconds"));
        Head("When it goes live");
        var steps = new StepList(() => S().Actions, l => Change(() => { S().Actions = l; S().ByOperator(); }), "Nothing extra happens. A step can change the look, start a timer or run a macro.");
        syncs.Add(steps.Refresh);
        panel.Children.Add(steps);
    }

    /// Every object, the front one first.
    void BuildObjects()
    {
        objects.Children.Clear();
        if (Canvas.Slide.Elements.Count == 0) objects.Children.Add(Ui.Text("Nothing on this slide yet.", 12, Ui.Subtle));
        foreach (var e in Canvas.Slide.Elements.AsEnumerable().Reverse())
        {
            var b = new Border
            {
                Background = Canvas.Picked.Contains(e.Id) ? Ui.AccentSoft : Brushes.Transparent, CornerRadius = new(4), Padding = new(8, 5, 8, 5), Cursor = Cursors.Hand,
                Child = Ui.Text((e.Kind switch { "text" => "T   ", "shape" => "◆   ", _ => "▣   " }) + e.Title + (e.Locked ? "   (locked)" : "")),
            };
            b.MouseLeftButtonUp += (_, _) =>
            {
                Finish();
                bool more = (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0;
                Canvas.Pick(!more ? [e.Id] : Canvas.Picked.Contains(e.Id) ? Canvas.Picked.Except([e.Id]) : Canvas.Picked.Append(e.Id));
                Canvas.Focus();
            };
            objects.Children.Add(b);
        }
    }

    // Every slide

    void BuildStrip(Presentation p)
    {
        strip.Children.Clear();
        var theme = Lib.ThemeFor(p);
        void Edit(Action a) { Finish(); Lib.Edit(p = Lib.Presentation(pid)!, a); }
        SlideGroup? Group(Guid id) => p.Groups.FirstOrDefault(g => g.Id == id);
        foreach (var g in p.Groups)
        {
            Guid gid = g.Id;
            var head = Ui.Row(new Border { Width = 9, Height = 9, CornerRadius = new(2), Background = g.Color.Brush, Margin = new(0, 0, 6, 0) }, Ui.Caps(g.Name, Ui.Muted));
            head.Background = Brushes.Transparent; head.Margin = new(0, 0, 0, 5); head.ToolTip = "Right-click to add, rename, recolor, move or delete";
            void Move(int by) => Edit(() =>
            {
                int i = p.Groups.FindIndex(x => x.Id == gid);
                if (i < 0 || i + by < 0 || i + by >= p.Groups.Count) return;
                (p.Groups[i], p.Groups[i + by]) = (p.Groups[i + by], p.Groups[i]);
            });
            head.ContextMenu = new()
            {
                Items = {
                    Ui.Item("Add a slide", () => NewSlide(gid)),
                    Ui.Item("Rename…", () => { if (Dialogs.Ask(Window.GetWindow(this)!, "Rename section", "Name", g.Name) is { } n) Edit(() => { if (Group(gid) is { } x) { x.Name = n; x.Color = SlideGroup.DefaultColor(n); } }); }),
                    Ui.Item("Move earlier", () => Move(-1)), Ui.Item("Move later", () => Move(1)),
                    Ui.Item("Delete section", () => Edit(() => p.Groups.RemoveAll(x => x.Id == gid))) },
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var s in g.Slides) row.Children.Add(Thumb(s, theme));
            var col = Ui.Column(head, row);
            col.Margin = new(0, 0, 14, 0);
            strip.Children.Add(col);
        }
    }

    /// Beside the strip, so they stay in view however many slides there are.
    StackPanel AddSlides()
    {
        var slide = Ui.Button("+ Slide", () => NewSlide(Find()?.G.Id ?? Lib.Presentation(pid)?.Groups.LastOrDefault()?.Id), "Add a slide after this one");
        var section = Menu("+ Section", "Add a section, such as a verse or chorus", () => new[] { "Verse", "Pre-Chorus", "Chorus", "Bridge", "Tag", "Intro", "Ending", "Title", "Point" }.Select(n => Ui.Item(n, () =>
        {
            Finish();
            if (Lib.Presentation(pid) is not { } p) return;
            int had = p.Groups.Count(g => g.Name.StartsWith(n));
            var g = SlideGroup.Of(had == 0 && n is not ("Verse" or "Point") ? n : $"{n} {had + 1}", n, Slide.Of(""));
            Lib.Edit(p, () => p.Groups.Add(g));
            Open(g.Slides[0].Id);
        })));
        section.Margin = new(0, 8, 0, 0);
        var c = Ui.Column(slide, section);
        c.Margin = new(6, 0, 8, 0); c.VerticalAlignment = VerticalAlignment.Center;
        return c;
    }

    public void NewSlide(Guid? group)
    {
        Finish();
        if (Lib.Presentation(pid) is not { } p || p.Groups.FirstOrDefault(g => g.Id == group) is not { } g) return;
        var s = Slide.Of("");
        int after = g.Slides.FindIndex(x => x.Id == sid);
        Lib.Edit(p, () => g.Slides.Insert(after < 0 ? g.Slides.Count : after + 1, s));
        Open(s.Id);
    }

    Border Thumb(Slide s, Theme theme)
    {
        Guid id = s.Id;
        var b = new Border
        {
            Width = 136, Height = 78, BorderThickness = new(2), BorderBrush = id == sid ? Ui.Accent : Ui.Line, Margin = new(0, 0, 6, 0), Background = Brushes.Black, Opacity = s.Enabled ? 1 : 0.35,
            Child = CanvasView.Of(s, theme, true, true), Cursor = Cursors.Hand, AllowDrop = true, ToolTip = "Click to edit. Drag to move.",
        };
        Point? press = null;
        b.MouseLeftButtonDown += (_, e) => press = e.GetPosition(this);
        b.MouseLeftButtonUp += (_, _) => { if (press != null) { press = null; Open(id); Canvas.Focus(); } };
        b.MouseLeave += (_, _) => press = null;
        b.MouseMove += (_, e) =>
        {
            if (press is not { } from || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - from).Length < 6) return;
            press = null;
            Finish();
            DragDrop.DoDragDrop(b, new DataObject(SlideData, id.ToString()), DragDropEffects.Move);
        };
        b.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(SlideData) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        b.Drop += (_, e) => { if (Guid.TryParse(e.Data.GetData(SlideData) as string, out var moving)) MoveSlide(moving, id, e.GetPosition(b).X > b.ActualWidth / 2); };
        b.ContextMenu = new()
        {
            Items = {
                Ui.Item("Duplicate", () =>
                {
                    Finish();
                    if (Place(id) is not { } at) return;
                    var c = Json.Copy(at.G.Slides[at.I]);
                    c.Id = Guid.NewGuid();
                    foreach (var e in c.Elements) e.Id = Guid.NewGuid();
                    Lib.Edit(at.P, () => at.G.Slides.Insert(at.I + 1, c));
                    Open(c.Id);
                }),
                Ui.Item("Delete", () =>
                {
                    Finish();
                    if (Place(id) is not { } at) return;
                    var all = at.P.Groups.SelectMany(g => g.Slides).ToList();
                    int i = all.FindIndex(x => x.Id == id);
                    var near = all.ElementAtOrDefault(i + 1) ?? all.ElementAtOrDefault(i - 1);
                    Lib.Edit(at.P, () => at.G.Slides.RemoveAt(at.I));
                    Open(id == sid ? near?.Id ?? Guid.Empty : sid);
                }) },
        };
        if (id == sid) b.Loaded += (_, _) => b.BringIntoView();
        return b;
    }

    (Presentation P, SlideGroup G, int I)? Place(Guid slide)
    {
        if (Lib.Presentation(pid) is not { } p || p.Groups.FirstOrDefault(g => g.Slides.Any(s => s.Id == slide)) is not { } g) return null;
        return (p, g, g.Slides.FindIndex(s => s.Id == slide));
    }

    public void MoveSlide(Guid moving, Guid target, bool after)
    {
        if (moving == target || Place(moving) is not { } from || Place(target) == null) return;
        Lib.Edit(from.P, () =>
        {
            var s = from.G.Slides[from.I];
            from.G.Slides.RemoveAt(from.I);
            var to = Place(target)!.Value;
            to.G.Slides.Insert(to.I + (after ? 1 : 0), s);
        });
    }
}
