using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace CueScreens;

/// Words formatted one by one, to and from a text box that shows them.
public static class RichWords
{
    static string Look(TextSpan s) { var c = Json.Copy(s); c.Text = ""; return Json.Write(c); }

    /// Runs of the same look, joined. Null when nothing is formatted.
    static List<TextSpan>? Join(IEnumerable<TextSpan> pieces)
    {
        var o = new List<TextSpan>();
        foreach (var p in pieces.Where(p => p.Text != ""))
            if (o.Count > 0 && Look(o[^1]) == Look(p)) o[^1].Text += p.Text; else o.Add(Json.Copy(p));
        var plain = Look(new());
        return o.All(s => Look(s) == plain) ? null : o;
    }

    /// Carries formatting across an edit made as plain text: what is kept keeps its look, and new words take the
    /// look of the letter before them.
    public static List<TextSpan>? Refit(List<TextSpan>? spans, string text)
    {
        if (spans == null) return null;
        var old = string.Concat(spans.Select(s => s.Text));
        if (old == text) return spans;
        var looks = spans.SelectMany(s => Enumerable.Repeat(s, s.Text.Length)).ToList();
        if (looks.Count == 0) return null;
        int most = Math.Min(old.Length, text.Length), a = 0, b = 0;
        while (a < most && old[a] == text[a]) a++;
        while (b < most - a && old[^(b + 1)] == text[^(b + 1)]) b++;
        return Join(text.Select((c, i) =>
        {
            var s = Json.Copy(looks[i < a ? i : i >= text.Length - b ? i - text.Length + old.Length : Math.Max(a - 1, 0)]);
            s.Text = c.ToString();
            return s;
        }));
    }

    /// `size` is the words' size on this screen, not on the slide.
    public static void Fill(RichTextBox box, SlideElement e, TextStyle st, double size)
    {
        box.FontFamily = Draw.Family(st.Font); box.FontSize = size; box.Foreground = box.CaretBrush = st.Color.Brush;
        box.FontWeight = FontWeight.FromOpenTypeWeight(Math.Clamp(st.Weight, 1, 999)); box.FontStyle = st.Italic ? FontStyles.Italic : FontStyles.Normal;
        var doc = new FlowDocument
        {
            PagePadding = new(0), FontFamily = box.FontFamily, FontSize = size, Foreground = box.Foreground, FontWeight = box.FontWeight, FontStyle = box.FontStyle,
            TextAlignment = st.HAlign switch { "leading" => TextAlignment.Left, "trailing" => TextAlignment.Right, _ => TextAlignment.Center },
            LineHeight = Math.Max(1, size * box.FontFamily.LineSpacing + st.LineSpacing * size / st.Size),
        };
        doc.Resources[typeof(Paragraph)] = new Style(typeof(Paragraph)) { Setters = { new Setter(Block.MarginProperty, new Thickness(0)) } };
        var pieces = e.Spans != null && e.Spans.Sum(s => s.Text.Length) == e.Text.Length ? e.Spans : [new() { Text = e.Text }];
        var para = new Paragraph();
        foreach (var s in pieces)
        {
            var lines = s.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) { doc.Blocks.Add(para); para = new(); }
                if (lines[i] == "") continue;
                var r = new Run(lines[i]);
                if (s.Bold is { } b) r.FontWeight = Draw.Weight(b, st);
                if (s.Italic is { } it) r.FontStyle = it ? FontStyles.Italic : FontStyles.Normal;
                if (s.Underline == true || s.Strike == true) r.TextDecorations = Draw.Lines(s);
                if (s.Color != null) r.Foreground = s.Color.Brush;
                if (s.Highlight != null) r.Background = s.Highlight.Brush;
                if (s.Scale is > 0 and var k) r.FontSize = size * k;
                if (s.Font != null) r.FontFamily = Draw.Family(s.Font);
                para.Inlines.Add(r);
            }
        }
        doc.Blocks.Add(para);
        box.Document = doc;
    }

    public static (string Text, List<TextSpan>? Spans) Read(RichTextBox box)
    {
        var doc = box.Document;
        var o = new List<TextSpan>();
        void Newline() { if (o.Count > 0) o[^1].Text += "\n"; else o.Add(new() { Text = "\n" }); }
        void Walk(InlineCollection inlines, TextDecorationCollection above, Brush? behind)
        {
            foreach (var i in inlines)
            {
                var lines = new TextDecorationCollection(above.Concat(i.TextDecorations ?? []));
                var back = i.Background ?? behind;
                if (i is LineBreak) Newline();
                else if (i is Span sp) Walk(sp.Inlines, lines, back);
                else if (i is Run { Text: not "" } r)
                {
                    int weight = r.FontWeight.ToOpenTypeWeight(), usual = doc.FontWeight.ToOpenTypeWeight();
                    double k = r.FontSize / doc.FontSize;
                    bool Has(TextDecorationLocation at) => lines.Any(l => l.Location == at);
                    o.Add(new()
                    {
                        Text = r.Text, Bold = weight == usual ? null : weight > usual, Italic = r.FontStyle == doc.FontStyle ? null : r.FontStyle != FontStyles.Normal,
                        Underline = Has(TextDecorationLocation.Underline) ? true : null, Strike = Has(TextDecorationLocation.Strikethrough) ? true : null,
                        Color = r.Foreground is SolidColorBrush c && c.Color != ((SolidColorBrush)doc.Foreground).Color ? RGBA.From(c.Color) : null,
                        Highlight = back is SolidColorBrush { Color.A: > 0 } h ? RGBA.From(h.Color) : null,
                        Scale = Math.Abs(k - 1) > 0.01 ? Math.Round(k, 3) : null,
                        Font = r.FontFamily.Source == doc.FontFamily.Source ? null : r.FontFamily.Source.Split(',')[0],
                    });
                }
            }
        }
        bool first = true;
        foreach (var p in doc.Blocks.OfType<Paragraph>())
        {
            if (!first) Newline();
            first = false;
            Walk(p.Inlines, [], null);
        }
        return (string.Concat(o.Select(s => s.Text)), Join(o));
    }
}

/// Moves for a set of objects: line up, space out, put in front or behind.
public static class Arranger
{
    public static void Align(List<SlideElement> es, Func<SlideElement, Box> at, string edge)
    {
        if (es.Count == 0) return;
        // To each other, or to the slide when there is only one.
        var all = new Rect(0, 0, Draw.W, Draw.H);
        if (es.Count > 1) { all = at(es[0]).Rect; foreach (var e in es) all.Union(at(e).Rect); }
        foreach (var e in es.Where(e => !e.Locked))
        {
            var b = at(e);
            e.Box = new(Math.Round(edge switch { "left" => all.X, "center" => all.X + (all.Width - b.W) / 2, "right" => all.Right - b.W, _ => b.X }),
                Math.Round(edge switch { "top" => all.Y, "middle" => all.Y + (all.Height - b.H) / 2, "bottom" => all.Bottom - b.H, _ => b.Y }), b.W, b.H);
        }
    }

    /// Even gaps between three or more objects.
    public static void Distribute(List<SlideElement> es, Func<SlideElement, Box> at, bool across)
    {
        if (es.Count < 3) return;
        double Start(SlideElement e) => across ? at(e).X : at(e).Y;
        double Size(SlideElement e) => across ? at(e).W : at(e).H;
        es = [.. es.OrderBy(Start)];
        double next = Start(es[0]), gap = (Start(es[^1]) + Size(es[^1]) - next - es.Sum(Size)) / (es.Count - 1);
        foreach (var e in es)
        {
            var b = at(e);
            if (!e.Locked) e.Box = across ? new(Math.Round(next), b.Y, b.W, b.H) : new(b.X, Math.Round(next), b.W, b.H);
            next += Size(e) + gap;
        }
    }

    public static void Order(List<SlideElement> all, ISet<Guid> ids, string to)
    {
        var moving = all.Where(e => ids.Contains(e.Id)).ToList();
        void Swap(int i, int j) { if (ids.Contains(all[i].Id) && !ids.Contains(all[j].Id)) (all[i], all[j]) = (all[j], all[i]); }
        switch (to)
        {
            case "front": all.RemoveAll(moving.Contains); all.AddRange(moving); break;
            case "back": all.RemoveAll(moving.Contains); all.InsertRange(0, moving); break;
            case "forward": for (int i = all.Count - 2; i >= 0; i--) Swap(i, i + 1); break;
            case "backward": for (int i = 1; i < all.Count; i++) Swap(i, i - 1); break;
        }
    }
}

/// The slide being edited: click to select, drag to move, handles to size, click selected words again to type.
/// It changes its own copy of the slide and says so when a drag or a run of typing is finished.
public class SlideCanvas : Canvas
{
    enum Mode { None, Move, Size, Marquee }
    const double Pad = 14;

    public Slide Slide { get; private set; } = new();
    public Theme Theme { get; private set; } = new();
    public HashSet<Guid> Picked { get; private set; } = [];
    public bool Snap = true, Guides;
    /// Before a press changes what is selected; after the slide changed; after the selection did.
    public event Action? Pressing, Changed, PickedChanged;
    public Func<ContextMenu?>? Menu;
    /// Draws something other than a slide, with the objects as its parts.
    public Action<DrawingContext>? Paint;

    Mode mode;
    Point from;
    (int X, int Y) handle;
    bool moved, wasPicked;
    Rect marquee;
    readonly Dictionary<Guid, Box> start = [];
    readonly List<double> guideX = [], guideY = [];

    RichTextBox? words;
    FrameworkElement? wordsHost;
    Guid typing;
    Slide? behindWords;
    (string Text, string Spans) typedFrom;

    public SlideCanvas()
    {
        Focusable = true; FocusVisualStyle = null; ClipToBounds = true; Background = Ui.Bg;
        SizeChanged += (_, _) => { EndTyping(); InvalidateVisual(); };
    }

    public bool Typing => words != null;
    public bool Busy => mode != Mode.None || Typing;
    public List<SlideElement> Selected => Slide.Elements.Where(e => Picked.Contains(e.Id)).ToList();
    public Box BoxOf(SlideElement e) => Draw.BoxOf(e, Theme);

    Playback? play;
    /// Plays the words' animation once, with a Next every half second where it waits for one.
    public void Play()
    {
        EndTyping();
        play?.Stop();
        var now = DateTime.Now;
        play = new() { Start = now, Clicks = [.. Enumerable.Range(1, Live.Steps(Slide, Theme)).Select(i => now.AddSeconds(i * 0.5))] };
        InvalidateVisual();
    }

    public void Show(Slide s, Theme t)
    {
        EndTyping();
        play?.Stop(); play = null;
        Slide = s; Theme = t;
        Picked.IntersectWith(s.Elements.Select(e => e.Id));
        InvalidateVisual();
    }
    public void Pick(IEnumerable<Guid> ids)
    {
        var now = ids.ToHashSet();
        if (Typing && !now.SetEquals([typing])) EndTyping();
        bool same = now.SetEquals(Picked);
        Picked = now;
        InvalidateVisual();
        if (!same) PickedChanged?.Invoke();
    }

    // Where things are

    public double Scale => Math.Max(0.01, Math.Min((ActualWidth - Pad * 2) / Draw.W, (ActualHeight - Pad * 2) / Draw.H));
    Point Origin => new((ActualWidth - Draw.W * Scale) / 2, (ActualHeight - Draw.H * Scale) / 2);
    Point OnSlide(Point p) => new((p.X - Origin.X) / Scale, (p.Y - Origin.Y) / Scale);

    static Point Center(Box b) => new(b.X + b.W / 2, b.Y + b.H / 2);
    static Point Turn(Point p, Point about, double degrees) => new RotateTransform(degrees, about.X, about.Y).Transform(p);

    static readonly (int X, int Y)[] Handles = [(-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0)];
    static Point HandleAt(Box b, double turned, (int X, int Y) h) => Turn(new(b.X + b.W * (h.X + 1) / 2, b.Y + b.H * (h.Y + 1) / 2), Center(b), turned);

    SlideElement? Sizable => Selected is [{ Locked: false } e] && !Typing ? e : null;

    (int X, int Y)? HandleUnder(Point p)
    {
        if (Sizable is not { } e) return null;
        foreach (var h in Handles)
        {
            var d = HandleAt(BoxOf(e), e.Rotation, h) - p;
            if (Math.Max(Math.Abs(d.X), Math.Abs(d.Y)) * Scale <= 8) return h;
        }
        return null;
    }

    SlideElement? Under(Point p) => Slide.Elements.LastOrDefault(e =>
    {
        if (e.Opacity <= 0.001) return false;
        var r = BoxOf(e).Rect;
        double grow = 8 / Scale;                                        // a thin line can still be clicked
        r.Inflate(Math.Max(0, (grow - r.Width) / 2), Math.Max(0, (grow - r.Height) / 2));
        return r.Contains(Turn(p, Center(BoxOf(e)), -e.Rotation));
    });

    // The mouse, in slide points

    public void Press(Point p, bool shift = false, int clicks = 1)
    {
        Pressing?.Invoke();
        EndTyping();
        play?.Stop(); play = null;
        from = p; moved = false; wasPicked = false;
        start.Clear();
        if (HandleUnder(p) is { } h) { handle = h; mode = Mode.Size; start[Sizable!.Id] = BoxOf(Sizable); return; }
        if (Under(p) is not { } e) { mode = Mode.Marquee; marquee = Rect.Empty; if (!shift) Pick([]); return; }
        wasPicked = !shift && (Picked.SetEquals([e.Id]) || clicks > 1);
        if (shift) Pick(Picked.Contains(e.Id) ? Picked.Except([e.Id]) : Picked.Append(e.Id));
        else if (!Picked.Contains(e.Id)) Pick([e.Id]);
        mode = Mode.Move;
        if (Picked.Contains(e.Id)) foreach (var s in Selected.Where(s => !s.Locked)) start[s.Id] = BoxOf(s);
    }

    public void Drag(Point p, bool shift = false, bool free = false)
    {
        if (mode == Mode.None) return;
        var d = p - from;
        if (!moved && d.Length * Scale < 3) return;
        moved = true;
        guideX.Clear(); guideY.Clear();
        switch (mode)
        {
            case Mode.Marquee: marquee = new(from, p); break;
            case Mode.Move when start.Count > 0:
                var all = start.Values.First().Rect;
                foreach (var b in start.Values) all.Union(b.Rect);
                all.Offset(d);
                if (Snap && !free)
                {
                    d.X += Nearest([all.Left, all.Left + all.Width / 2, all.Right], true);
                    d.Y += Nearest([all.Top, all.Top + all.Height / 2, all.Bottom], false);
                }
                foreach (var e in Slide.Elements)
                    if (start.TryGetValue(e.Id, out var s)) e.Box = new(Math.Round(s.X + d.X), Math.Round(s.Y + d.Y), s.W, s.H);
                break;
            case Mode.Size when Selected is [var one]: SizeTo(one, start[one.Id], d, shift, free); break;
        }
        InvalidateVisual();
    }

    void SizeTo(SlideElement e, Box o, Vector d, bool shift, bool free)
    {
        // A turned object is sized along its own sides.
        d = (Vector)Turn((Point)d, default, -e.Rotation);
        double w = Math.Max(20, o.W + handle.X * d.X), h = Math.Max(20, o.H + handle.Y * d.Y);
        if (handle.X != 0 && handle.Y != 0 && o.W > 0 && o.H > 0 && (shift || e.KeepsShape || e.Kind == "media"))
        {
            double k = Math.Abs(w / o.W - 1) > Math.Abs(h / o.H - 1) ? w / o.W : h / o.H;
            (w, h) = (o.W * k, o.H * k);
        }
        else if (Snap && !free && e.Rotation == 0)
        {
            if (handle.X != 0) w = Math.Max(20, w + handle.X * Nearest([handle.X > 0 ? o.X + w : o.X + o.W - w], true));
            if (handle.Y != 0) h = Math.Max(20, h + handle.Y * Nearest([handle.Y > 0 ? o.Y + h : o.Y + o.H - h], false));
        }
        // The side opposite the handle stays where it is.
        var middle = Turn(new(o.X + o.W / 2 + handle.X * (w - o.W) / 2, o.Y + o.H / 2 + handle.Y * (h - o.H) / 2), Center(o), e.Rotation);
        e.Box = new(Math.Round(middle.X - w / 2), Math.Round(middle.Y - h / 2), Math.Round(w), Math.Round(h));
    }

    /// The nudge that lands one of `edges` on the slide's middle, edges or safe area, or another object's.
    double Nearest(double[] edges, bool across)
    {
        double size = across ? Draw.W : Draw.H, safe = across ? Box.Safe.X : Box.Safe.Y;
        var to = new List<double> { 0, size / 2, size, safe, size - safe };
        foreach (var e in Slide.Elements.Where(e => !Picked.Contains(e.Id)))
        {
            var b = BoxOf(e);
            double a = across ? b.X : b.Y, n = across ? b.W : b.H;
            to.AddRange([a, a + n / 2, a + n]);
        }
        var (by, at) = edges.SelectMany(e => to.Select(t => (t - e, t))).MinBy(x => Math.Abs(x.Item1));
        if (Math.Abs(by) * Scale > 7) return 0;
        (across ? guideX : guideY).Add(at);
        return by;
    }

    public void Release(bool shift = false)
    {
        var was = mode;
        mode = Mode.None;
        guideX.Clear(); guideY.Clear();
        if (was == Mode.Marquee && moved)
        {
            var hit = Slide.Elements.Where(e => e.Opacity > 0.001 && BoxOf(e).Rect.IntersectsWith(marquee)).Select(e => e.Id);
            Pick(shift ? Picked.Union(hit) : hit);
        }
        else if (was is Mode.Move or Mode.Size && moved && start.Count > 0) Changed?.Invoke();
        else if (was == Mode.Move && wasPicked && !moved) StartTyping();
        InvalidateVisual();
    }

    static bool Down(ModifierKeys k) => Keyboard.Modifiers.HasFlag(k);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        CaptureMouse();
        Press(OnSlide(e.GetPosition(this)), Down(ModifierKeys.Shift), e.ClickCount);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = OnSlide(e.GetPosition(this));
        if (mode != Mode.None) { Drag(p, Down(ModifierKeys.Shift), Down(ModifierKeys.Control)); return; }
        Cursor = HandleUnder(p) switch
        {
            { X: 0 } => Cursors.SizeNS, { Y: 0 } => Cursors.SizeWE, { } h => h.X == h.Y ? Cursors.SizeNWSE : Cursors.SizeNESW,
            _ => Under(p) is { Locked: false } ? Cursors.SizeAll : Cursors.Arrow,
        };
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    /// Also when another window takes the mouse in the middle of a drag.
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (e.OriginalSource == this && mode != Mode.None) Release(Down(ModifierKeys.Shift)); }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        if (words?.IsMouseOver == true) return;                          // the words have their own menu
        Focus();
        Pressing?.Invoke();
        var hit = Under(OnSlide(e.GetPosition(this)));
        if (hit == null) Pick([]); else if (!Picked.Contains(hit.Id)) Pick([hit.Id]);
        ContextMenu = Menu?.Invoke();
    }

    // Typing on the slide

    public void StartTyping()
    {
        if (Selected is not [{ Kind: "text", Locked: false } e]) return;
        var st = e.Style ?? Theme.Text;
        var r = Draw.Inside(e, BoxOf(e).Rect);
        if (r.Width < 1 || r.Height < 1 || st.Size <= 0) return;
        words = new RichTextBox
        {
            Background = Brushes.Transparent, BorderThickness = new(0), Padding = new(0), MinHeight = 0, MinWidth = 0, AcceptsTab = false, IsInactiveSelectionHighlightEnabled = true,
            Template = (ControlTemplate)XamlReader.Parse("""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="RichTextBox">
                  <ScrollViewer x:Name="PART_ContentHost" Background="Transparent" HorizontalScrollBarVisibility="Disabled" VerticalScrollBarVisibility="Hidden"/>
                </ControlTemplate>
                """),
            VerticalAlignment = st.VAlign switch { "top" => VerticalAlignment.Top, "bottom" => VerticalAlignment.Bottom, _ => VerticalAlignment.Center },
        };
        // Only what a slide can keep: no lists, indents or lined-up paragraphs, and pasted words come in plain.
        foreach (var c in new[] { EditingCommands.ToggleBullets, EditingCommands.ToggleNumbering, EditingCommands.IncreaseIndentation, EditingCommands.DecreaseIndentation,
                     EditingCommands.AlignLeft, EditingCommands.AlignCenter, EditingCommands.AlignRight, EditingCommands.AlignJustify, EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript })
            words.CommandBindings.Add(new(c, (_, a) => a.Handled = true, (_, a) => { a.CanExecute = false; a.Handled = true; }));
        DataObject.AddPastingHandler(words, (_, a) => { if (a.DataObject.GetDataPresent(DataFormats.UnicodeText)) a.DataObject = new DataObject(DataFormats.UnicodeText, a.DataObject.GetData(DataFormats.UnicodeText)!); else a.CancelCommand(); });

        RichWords.Fill(words, e, st, st.Size * Draw.Shrink(st.Cased(Tokens.Fill(e.Text)), st, r, e.Spans) * Scale);
        var (text, spans) = RichWords.Read(words);
        typedFrom = (text, Json.Write(spans));
        typing = e.Id;
        // The slide behind, without these words.
        behindWords = Json.Copy(Slide);
        behindWords.Elements.First(x => x.Id == e.Id).Text = "";

        wordsHost = new Grid { Width = r.Width * Scale, Height = r.Height * Scale, Children = { words } };
        SetLeft(wordsHost, Origin.X + r.X * Scale);
        SetTop(wordsHost, Origin.Y + r.Y * Scale);
        Children.Add(wordsHost);
        UpdateLayout();
        words.Focus();
        if (e.Text == "Text") words.SelectAll(); else words.CaretPosition = words.Document.ContentEnd;
        InvalidateVisual();
    }

    public void EndTyping()
    {
        if (words == null) return;
        var box = words;
        bool focused = box.IsKeyboardFocusWithin;
        var (text, spans) = RichWords.Read(box);
        words = null;
        behindWords = null;
        Children.Remove(wordsHost);
        if (focused) Focus();
        InvalidateVisual();
        if ((text, Json.Write(spans)) == typedFrom || Slide.Elements.FirstOrDefault(e => e.Id == typing) is not { } e) return;
        e.Text = text; e.Spans = spans;
        Changed?.Invoke();
    }

    /// The words being typed, when some of them are selected.
    public TextSelection? SelectedWords => words is { Selection.IsEmpty: false } w ? w.Selection : null;
    public RichTextBox? WordsBox => words;

    // Drawing

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double s = Scale;
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, Origin.X, Origin.Y));
        var all = new Rect(0, 0, Draw.W, Draw.H);
        dc.DrawRectangle(Brushes.Black, null, all);
        dc.PushClip(new RectangleGeometry(all));
        if (Paint != null) Paint(dc);
        else if (play == null) Draw.Slide(dc, behindWords ?? Slide, Theme, true, true);
        else
        {
            play.Draw(this, () => Draw.Slide(dc, Slide, Theme, true, true, play));
            // Words that never stop moving are shown for a while.
            if (!play.Moving || DateTime.Now > play.Start!.Value.AddSeconds(12 + play.Clicks!.Count * 0.5)) { play.Stop(); play = null; Dispatcher.BeginInvoke(InvalidateVisual); }
        }
        dc.Pop();

        Pen Pen(Brush b, double w, bool dashed = false) => new(b, w / s) { DashStyle = dashed ? new([4, 3], 0) : DashStyles.Solid };
        if (Guides)
        {
            var grid = Pen(Ui.B("#FFFFFF1F"), 0.5);
            for (double x = 120; x < Draw.W; x += 120) dc.DrawLine(grid, new(x, 0), new(x, Draw.H));
            for (double y = 120; y < Draw.H; y += 120) dc.DrawLine(grid, new(0, y), new(Draw.W, y));
            var mid = Pen(Ui.B("#00FFFF73"), 1);
            dc.DrawLine(mid, new(Draw.W / 2, 0), new(Draw.W / 2, Draw.H));
            dc.DrawLine(mid, new(0, Draw.H / 2), new(Draw.W, Draw.H / 2));
            dc.DrawRectangle(null, Pen(Ui.B("#4CD96480"), 1, true), Rect.Inflate(all, -Draw.W * 0.05, -Draw.H * 0.05));
        }
        foreach (var e in Selected)
        {
            var b = BoxOf(e);
            dc.PushTransform(new RotateTransform(e.Rotation, Center(b).X, Center(b).Y));
            // A dark line under the light one shows on any background.
            dc.DrawRectangle(null, Pen(Ui.B("#00000099"), 3.5), b.Rect);
            dc.DrawRectangle(null, Pen(e.Locked ? Ui.Warning : Ui.Accent, 1.5, e.Locked), b.Rect);
            dc.Pop();
        }
        if (Sizable is { } one)
            foreach (var h in Handles)
            {
                var p = HandleAt(BoxOf(one), one.Rotation, h);
                dc.DrawRectangle(Brushes.White, Pen(Ui.OnAction, 1), new(p.X - 4.5 / s, p.Y - 4.5 / s, 9 / s, 9 / s));
            }
        var line = Pen(Brushes.HotPink, 1);
        foreach (var x in guideX) dc.DrawLine(line, new(x, 0), new(x, Draw.H));
        foreach (var y in guideY) dc.DrawLine(line, new(0, y), new(Draw.W, y));
        if (mode == Mode.Marquee && moved) dc.DrawRectangle(Ui.B("#CAE7F91F"), Pen(Ui.Accent, 1), marquee);
        dc.Pop();
    }
}
