using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace CueScreens;

/// The settings beside something being edited. Each field knows how to show the value as it is now.
public abstract class FieldPanel : DockPanel
{
    protected readonly StackPanel panel = new() { Margin = new(14) };
    /// What each field does to show its value.
    protected readonly List<Action> syncs = [];
    bool syncing;
    /// A field typed in and not applied yet.
    (TextBox Box, Action Apply)? pending;

    protected abstract void Sync();
    protected void ShowNow()
    {
        syncing = true;
        foreach (var s in syncs) s();
        syncing = false;
    }
    protected void Flush()
    {
        if (pending is not { } p) return;
        pending = null;
        p.Apply();
        Sync();
    }

    protected static readonly List<string> Families = [.. Fonts.SystemFontFamilies.Select(f => f.Source).Append("Figtree").Distinct().Order()];
    protected static readonly string[] Across = ["leading", "center", "trailing"], Down = ["top", "middle", "bottom"];

    protected static Button Menu(string title, string tip, Func<IEnumerable<Control>> items)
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

    protected static CheckBox Box(string title, string? tip, Action<bool> set)
    {
        var c = new CheckBox { Content = title, ToolTip = tip, Foreground = Ui.Ink, Focusable = false, MinWidth = 0, Margin = new(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }
    protected CheckBox Check(string title, Func<bool> get, Action<bool> set, string? tip = null)
    {
        var c = Box(title, tip, set);
        syncs.Add(() => c.IsChecked = get());
        return c;
    }

    protected Button Switch(string title, string tip, Func<bool> on, Action click)
    {
        var b = Ui.Button(title, click, tip);
        syncs.Add(() => { b.Background = on() ? Ui.AccentSoft : Ui.Raised; b.Foreground = on() ? Ui.Accent : Ui.Ink; });
        return b;
    }

    protected TextBox Field(Func<string> get, Action<string> set, double height = 0, string? tip = null)
    {
        var t = new TextBox { ToolTip = tip, MinWidth = 0, Margin = new(0, 0, 4, 0) };
        if (height > 0) { t.Height = height; t.AcceptsReturn = true; t.TextWrapping = TextWrapping.Wrap; t.VerticalContentAlignment = VerticalAlignment.Top; t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
        t.TextChanged += (_, _) => { if (!syncing) pending = (t, () => set(t.Text.ReplaceLineEndings("\n"))); };
        t.LostKeyboardFocus += (_, _) => Flush();
        t.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && height == 0) { Flush(); e.Handled = true; } };
        syncs.Add(() => { if (pending?.Box != t && t.Text.ReplaceLineEndings("\n") != get()) t.Text = get(); });
        return t;
    }
    protected TextBox Number(Func<double> get, Action<double> set, double min, double max, string tip)
    {
        var t = Field(() => Math.Round(get(), 1).ToString(CultureInfo.CurrentCulture),
            s => { if (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) && double.IsFinite(v)) set(Math.Clamp(v, min, max)); }, 0, tip);
        t.Width = 62;
        return t;
    }

    protected ComboBox Choice(IEnumerable<string> items, Func<int> get, Action<int> set, string tip)
    {
        var c = new ComboBox { ItemsSource = items.ToList(), Focusable = false, ToolTip = tip, MinWidth = 0 };
        c.SelectionChanged += (_, _) => { if (!syncing && c.SelectedIndex >= 0) set(c.SelectedIndex); };
        syncs.Add(() => c.SelectedIndex = get());
        return c;
    }

    static readonly string[] Palette = ["#FFFFFF", "#E6E7E8", "#ABABAB", "#5C6670", "#2E2E2E", "#000000", "#CAE7F9", "#4FA3E0", "#27415A", "#4FD8C4",
        "#91A98C", "#3C7A4B", "#F2E6B8", "#F2B84B", "#E07B39", "#EF4136", "#8E2A2A", "#B68E8C", "#9D90B3", "#5B3F8C"];

    /// A color, with how solid it is. `none` takes it off.
    protected Button Color(string tip, Func<RGBA?> get, Action<RGBA> set, Action? none = null)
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

    /// Letter spacing, capitals, lists, shadow, glow, gradient, boxes behind lines and scrolling.
    protected void Effects(Func<TextStyle> look, Action<Action<TextStyle>> edit)
    {
        ComboBox Pick(string[] ids, string[] titles, Func<TextStyle, string> get, Action<TextStyle, string> set, string tip)
        {
            var c = Choice(titles, () => Array.IndexOf(ids, get(look())), i => edit(s => set(s, ids[i])), tip);
            c.Width = 124; c.Margin = new(0, 0, 4, 0);
            return c;
        }
        Head("Text effects");
        Row("Capitals", Pick(["asTyped", "title", "sentence", "lower"], ["As typed", "Title Case", "Sentence case", "lowercase"], s => s.Capitalization, (s, v) => s.Capitalization = v, "All caps comes before this"));
        Row("List", Pick(["none", "bullet", "dash", "number", "letter"], ["None", "\u2022 Bullets", "\u2013 Dashes", "1. Numbers", "a. Letters"], s => s.List, (s, v) => s.List = v, "A bullet or number before each paragraph"));
        Row("Letters", Number(() => look().Tracking, v => edit(s => s.Tracking = v), -10, 40, "Space between letters; 0 is the font's own"));
        TextShadow Shade(TextStyle s) { s.Shadow = true; return s.ShadowStyle ??= new(); }
        TextShadow Sh() => look().ShadowStyle ?? new();
        TextBox Short(TextBox t) { t.Width = 46; return t; }
        Row("Shadow", Color("Shadow color", () => look().Shadow ? Sh().Color : null, c => edit(s => Shade(s).Color = c), () => edit(s => s.Shadow = false)),
            Short(Number(() => Sh().Blur, v => edit(s => Shade(s).Blur = v), 0, 60, "How soft the shadow is")), Short(Number(() => Sh().X, v => edit(s => Shade(s).X = v), -40, 40, "How far to the right")),
            Short(Number(() => Sh().Y, v => edit(s => Shade(s).Y = v), -40, 40, "How far down")));
        Row("Glow", Color("Light around the letters", () => look().Glow?.Color, c => edit(s => (s.Glow ??= new()).Color = c), () => edit(s => s.Glow = null)),
            Number(() => look().Glow?.Radius ?? 0, v => edit(s => (s.Glow ??= new()).Radius = v), 2, 60, "How far the glow reaches"));
        Row("Fades to", Color("A second color the words fade to", () => look().Gradient?.Color, c => edit(s => (s.Gradient ??= new()).Color = c), () => edit(s => s.Gradient = null)),
            Number(() => look().Gradient?.Angle ?? 0, v => edit(s => (s.Gradient ??= new()).Angle = v), 0, 360, "Which way, in degrees: 90 is top to bottom, 0 left to right"));
        Row("Line box", Color("A box behind each line of words", () => look().LineBox?.Color, c => edit(s => (s.LineBox ??= new()).Color = c), () => edit(s => s.LineBox = null)),
            Number(() => look().LineBox?.Padding ?? 0, v => edit(s => (s.LineBox ??= new()).Padding = v), 0, 60, "Space around the words"),
            Number(() => look().LineBox?.Radius ?? 0, v => edit(s => (s.LineBox ??= new()).Radius = v), 0, 40, "How rounded the corners are"));
        Row("Scroll", Pick(["", "left", "up"], ["Still", "Right to left", "Bottom to top"], s => s.Scroll?.Direction ?? "", (s, v) => { if (v == "") s.Scroll = null; else (s.Scroll ??= new()).Direction = v; }, "Words that run through their box on the screens"));
        Row("", Ui.Text("Speed ", 12, Ui.Muted), Number(() => look().Scroll?.Speed ?? 0, v => edit(s => (s.Scroll ??= new()).Speed = v), 20, 600, "Points a second; the slide is 1920 wide"),
            Ui.Text("Gap ", 12, Ui.Muted), Number(() => look().Scroll?.Gap ?? 0, v => edit(s => (s.Scroll ??= new()).Gap = v), 0, 1200, "Space before the words come around again"));
    }

    protected void Head(string s) { var h = Ui.Caps(s); h.Margin = new(0, panel.Children.Count == 0 ? 0 : 18, 0, 6); panel.Children.Add(h); }
    protected void Row(string label, params UIElement[] items)
    {
        var w = new WrapPanel { Margin = new(0, 2, 0, 4) };
        if (label != "") { var t = Ui.Text(label, 12, Ui.Muted); t.Width = 66; w.Children.Add(t); }
        foreach (var i in items) w.Children.Add(i);
        panel.Children.Add(w);
    }
    protected static T Wide<T>(T e) where T : FrameworkElement { e.Width = 196; return e; }
    protected static T Full<T>(T e) where T : FrameworkElement { e.Width = 262; return e; }
}
