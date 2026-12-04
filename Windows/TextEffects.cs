using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;

namespace CueScreens;

// Text effects and word animations, named and shaped as in Sources/CueScreens/Model/TextEffects.swift.

public class TextGlow : Rec
{
    public RGBA Color { get; set; } = new(202 / 255.0, 231 / 255.0, 249 / 255.0, 0.9);
    public double Radius { get; set; } = 18;
}

/// The words' color fading to a second one. 90 degrees is top to bottom, 0 left to right.
public class TextGradient : Rec
{
    public RGBA Color { get; set; } = RGBA.Refresh;
    public double Angle { get; set; } = 90;
}

/// A box behind each line of words. Top and bottom take half the padding.
public class LineBox : Rec
{
    public RGBA Color { get; set; } = new(0, 0, 0, 0.7);
    public double Padding { get; set; } = 18;
    public double Radius { get; set; } = 8;
}

/// Words that run through their box: "left" along one line, or "up" like credits. Speed is in points a second.
public class TextScroll : Rec
{
    public string Direction { get; set; } = "left";
    public double Speed { get; set; } = 120;
    public double Gap { get; set; } = 200;
}

/// How words arrive when their slide goes live, and how they keep moving after.
public class TextAnimation : Rec
{
    public string Start { get; set; } = "withSlide";
    public bool BuildOut { get; set; }
    public string Unit { get; set; } = "word";
    public string Effect { get; set; } = "rise";
    public string Order { get; set; } = "forward";
    public double Duration { get; set; } = 0.6;
    public double Stagger { get; set; } = 0.06;
    public double Delay { get; set; }
    public string Motion { get; set; } = "none";
    public double MotionStrength { get; set; } = 1;
    public double MotionSpeed { get; set; } = 1;

    public static readonly (string Id, string Title)[] Starts = [("withSlide", "With the slide"), ("onClick", "Each Next")],
        Units = [("character", "By letter"), ("word", "By word"), ("line", "By line"), ("all", "All at once")],
        Effects = [("fade", "Fade"), ("rise", "Rise"), ("drop", "Drop"), ("slideLeft", "Slide left"), ("slideRight", "Slide right"), ("zoom", "Zoom"), ("pop", "Pop"),
            ("blur", "Focus"), ("typewriter", "Typewriter"), ("maskReveal", "Wipe on"), ("zoomBlur", "Zoom and focus")],
        Orders = [("forward", "First to last"), ("reverse", "Last to first"), ("center", "From the middle"), ("random", "Random")],
        Motions = [("none", "None"), ("float", "Float"), ("wave", "Wave"), ("pulse", "Pulse"), ("shimmer", "Shimmer"), ("drift", "Grow"), ("shrink", "Shrink"), ("up", "Up"), ("down", "Down")];

    static TextAnimation Of(string unit, string effect, double duration = 0.6, double stagger = 0.06, string order = "forward", string motion = "none", string start = "withSlide") =>
        new() { Unit = unit, Effect = effect, Duration = duration, Stagger = stagger, Order = order, Motion = motion, Start = start };
    public static readonly (string Title, TextAnimation Look)[] Presets =
    [
        ("Words rise", Of("word", "rise")), ("Words fade", Of("word", "fade", stagger: 0.08)), ("Lines rise", Of("line", "rise", 0.7, 0.25)),
        ("Lines slide in", Of("line", "slideLeft", 0.7, 0.2)), ("Letters pop", Of("character", "pop", 0.35, 0.025)), ("Typewriter", Of("character", "typewriter", 0.01, 0.045)),
        ("Focus in", Of("word", "blur", 0.8, 0.05)), ("Zoom from the middle", Of("word", "zoom", 0.6, 0.07, "center")), ("Gentle float", Of("all", "fade", 0.8, 0, motion: "float")),
        ("Wave", Of("character", "rise", 0.5, 0.02, motion: "wave")), ("Lines rise, then grow", Of("line", "rise", 0.7, 0.25, motion: "drift")), ("Wipe on", Of("word", "maskReveal", 0.5, 0.08)),
        ("Zoom and focus", Of("word", "zoomBlur", 0.7, 0.06)), ("A line each Next", Of("line", "rise", 0.6, 0, start: "onClick")),
    ];

    // Timing

    /// Which letter, word or paragraph each character is in. Spaces and blank lines aren't counted, so every Next shows something.
    public static int[] Numbered(string text, string unit)
    {
        var o = new int[text.Length];
        int n = -1;
        bool inside = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool space = char.IsWhiteSpace(c);
            if (c == '\n' || unit == "word" && space || unit == "character") inside = false;
            if (!space && !inside && !char.IsLowSurrogate(c)) { n++; inside = true; }
            o[i] = unit == "all" ? 0 : Math.Max(0, n);
        }
        return o;
    }

    /// How many times Next is pressed before every word is up.
    public int Steps(string text) => Start != "onClick" || text.Trim() == "" ? 0 : Numbered(text, Unit)[^1] + 1;

    /// The order a unit arrives in, 0 first.
    public int Rank(int i, int count) => count < 2 ? 0 : Order switch
    {
        "reverse" => count - 1 - i,
        "center" => (int)Math.Ceiling(Math.Abs(i - (count - 1) / 2.0)),
        "random" => Shuffled(count)[i],
        _ => i,
    };

    /// The same shuffle for the same count, so every screen agrees.
    static int[] Shuffled(int count)
    {
        var ranks = Enumerable.Range(0, count).ToArray();
        ulong seed = unchecked(0x9E3779B97F4A7C15 * (ulong)(count + 1));
        for (int i = count - 1; i > 0; i--)
        {
            seed = unchecked(seed * 6364136223846793005 + 1442695040888963407);
            int j = (int)((seed >> 33) % (ulong)(i + 1));
            (ranks[i], ranks[j]) = (ranks[j], ranks[i]);
        }
        return ranks;
    }

    static double Part(double t, double length) => Math.Clamp(t / Math.Max(0.01, length), 0, 1);
    double Arrived(double t) => Effect == "typewriter" ? t >= 0 ? 1 : 0 : Part(t, Duration);
    public double Progress(int rank, double t) => Arrived(t - Delay - rank * Math.Max(0, Stagger));
    public double Progress(int rank, double t, List<double> clicks) => rank < clicks.Count ? Arrived(t - clicks[rank]) : 0;
    public double OutProgress(int rank, double t) => Part(t - rank * Math.Max(0, Stagger) * 0.5, Duration * 0.7);
    public double OutLength(int units) => (units - 1) * Math.Max(0, Stagger) * 0.5 + Math.Max(0.01, Duration * 0.7);
    public double BuildLength(int units) => Delay + (units - 1) * Math.Max(0, Stagger) + (Effect == "typewriter" ? 0 : Math.Max(0.01, Duration));

    /// How a unit is drawn. Offsets and blur are in font sizes; Reveal is how much shows, from the left.
    public record struct Pose(double X, double Y, double Scale, double Opacity, double Blur, double Reveal)
    {
        public static readonly Pose Still = new(0, 0, 1, 1, 0, 1);
        public readonly bool Hidden => Opacity <= 0.001 || Reveal <= 0.001;
    }

    /// `p` of the way in, `t` seconds after the slide went live.
    public Pose At(double p, int rank, double t)
    {
        double e = 1 - Math.Pow(1 - p, 3), left = 1 - e;
        var o = Pose.Still with { Opacity = e };
        o = Effect switch
        {
            "rise" => o with { Y = left * 0.55 },
            "drop" => o with { Y = -left * 0.55 },
            "slideLeft" => o with { X = left * 1.2 },
            "slideRight" => o with { X = -left * 1.2 },
            "zoom" => o with { Scale = 0.35 + 0.65 * e },
            "pop" => o with { Opacity = Math.Min(1, p * 3), Scale = 1 + 2.70158 * Math.Pow(p - 1, 3) + 1.70158 * Math.Pow(p - 1, 2) },
            "blur" => o with { Blur = left * 0.25 },
            "typewriter" => o with { Opacity = p > 0 ? 1 : 0 },
            "maskReveal" => o with { Opacity = 1, Reveal = e },
            "zoomBlur" => o with { Scale = 1.6 - 0.6 * e, Blur = left * 0.18 },
            _ => o,
        };
        // Eased in as the words arrive, so nothing jumps. Grow, Shrink, Up and Down take twenty seconds.
        double k = MotionStrength * e, w = 2 * Math.PI * MotionSpeed, along = Math.Min(1, Math.Max(0, t) * Math.Max(0.1, MotionSpeed) / 20) * k;
        return Motion switch
        {
            "float" => o with { Y = o.Y + Math.Sin(t * w * 0.25) * 0.06 * k },
            "wave" => o with { Y = o.Y + Math.Sin(t * w * 0.5 - rank * 0.45) * 0.08 * k },
            "pulse" => o with { Scale = o.Scale * (1 + Math.Sin(t * w * 0.35) * 0.035 * k) },
            "shimmer" => o with { Opacity = o.Opacity * (1 - (0.5 + 0.5 * Math.Sin(t * w * 0.6 - rank * 0.35)) * 0.4 * Math.Min(1, k)) },
            "drift" => o with { Scale = o.Scale * (1 + along * 0.06) },
            "shrink" => o with { Scale = o.Scale * (1 - along * 0.05) },
            "up" => o with { Y = o.Y - along * 0.25 },
            "down" => o with { Y = o.Y + along * 0.25 },
            _ => o,
        };
    }

    // A text box's choice: the theme's animation, none, or its own

    public static SwiftEnum Theme => SwiftEnum.Of("theme");
    public static SwiftEnum Off => SwiftEnum.Of("off");
    [System.Text.Json.Serialization.JsonIgnore]
    public SwiftEnum Own => SwiftEnum.Of("own", new JsonObject { ["_0"] = JsonSerializer.SerializeToNode(this, Json.Options) });

    /// With no choice made, it is part of the text box's own look, as in older libraries.
    public static TextAnimation? For(SlideElement e, TextStyle theme) => e.Build?.Case switch
    {
        "theme" => theme.Animation,
        "off" => null,
        "own" => e.Build.As<TextAnimation>(),
        _ => (e.Style ?? theme).Animation,
    };
}

/// Words being shown live: when they came up, each Next since, and when they left. Draws again for as long as they move.
public class Playback
{
    /// Null when only scrolling words move.
    public DateTime? Start;
    /// Null when there is no Next to wait for.
    public List<DateTime>? Clicks;
    public DateTime? End;
    /// A fixed time to draw at, for tests.
    public DateTime? Frozen;
    public DateTime Now => Frozen ?? DateTime.Now;
    /// Set while drawing: whether the next frame will look different, and how long the words take to leave.
    public bool Moving;
    public double Leaving;
    readonly Dictionary<Guid, (string Text, Lettering Set)> made = [];
    /// For words inside something that moves on its own.
    public Playback? Inside;
    EventHandler? frame;

    public Lettering Made(Guid id, string text, Func<Lettering> make)
    {
        if (!made.TryGetValue(id, out var m) || m.Text != text) made[id] = m = (text, make());
        return m.Set;
    }

    public void Draw(FrameworkElement on, Action draw)
    {
        Moving = false; Leaving = 0;
        draw();
        if (!Moving || !on.IsLoaded) Stop();
        else if (frame == null) CompositionTarget.Rendering += frame = (_, _) => on.InvalidateVisual();
    }
    public void Stop() { CompositionTarget.Rendering -= frame; frame = null; }
}

/// Words set in their box, ready to draw: as one piece, or in the letters, words or lines that move on their own.
public class Lettering
{
    class Piece { public GlyphRun Run = null!; public int At, Line, Unit; public Rect Box; }
    class Part { public readonly DrawingGroup Mark = new(), Back = new(), Face = new(); public Rect Box = Rect.Empty; }

    readonly List<Part> parts = [];
    readonly List<(Rect Box, int Unit)> lines = [];
    readonly TextStyle st;
    readonly double size;
    public Size Size { get; }

    public Lettering(string text, TextStyle st, Rect r, List<TextSpan>? spans, TextAnimation? a)
    {
        this.st = st;
        size = st.Size * Draw.Shrink(text, st, r, spans);
        var l = Draw.Layout(text, st, size, r.Width, spans);
        var f = l.Text;
        Size = new(l.Width, f.Height);
        var at = new Point(r.X, st.VAlign switch { "top" => r.Y, "bottom" => r.Bottom - f.Height, _ => r.Y + (r.Height - f.Height) / 2 });
        if (!Draw.Fits(spans, text)) spans = null;
        if (a == null && l.Track == 0 && st.LineBox == null) Whole(f, at, text, spans);
        else Split(Pieces(f, l.Broken, at), l.Track, text, r, spans, a);
    }

    void Whole(FormattedText f, Point at, string text, List<TextSpan>? spans)
    {
        var p = new Part();
        var fill = st.Gradient != null && f.BuildHighlightGeometry(at)?.Bounds is { IsEmpty: false } all ? Fade(all) : null;
        int start = 0;
        using (var dc = p.Mark.Open())
            foreach (var s in spans ?? [new() { Text = text }])
            {
                if (s.Text == "") continue;
                if (s.Highlight != null) dc.DrawGeometry(s.Highlight.Brush, null, f.BuildHighlightGeometry(at, start, s.Text.Length));
                if (s.Color == null && fill != null) f.SetForegroundBrush(fill, start, s.Text.Length);
                start += s.Text.Length;
            }
        if (NeedsShape) using (var dc = p.Back.Open()) Behind(dc, f.BuildGeometry(at));
        using (var dc = p.Face.Open()) dc.DrawText(f, at);
        parts.Add(p);
    }

    void Split(List<Piece> pieces, double track, string text, Rect r, List<TextSpan>? spans, TextAnimation? a)
    {
        bool Blank(Piece p) => char.IsWhiteSpace(text[p.At]);
        pieces.RemoveAll(p => p.At >= text.Length);
        if (pieces.Count == 0) { parts.Add(new()); return; }
        if (track != 0)
            foreach (var line in pieces.GroupBy(p => p.Line).Select(g => g.ToList()))
            {
                // The letters spaced out, and the line put back where it belongs.
                for (int i = 0; i < line.Count; i++) Shift(line[i], i * track);
                double wide = line.Where(p => !Blank(p)).Select(p => p.Box.Right).DefaultIfEmpty(r.X).Max() - r.X;
                double to = st.HAlign switch { "leading" => 0, "trailing" => r.Width - wide, _ => (r.Width - wide) / 2 };
                foreach (var p in line) Shift(p, to);
            }
        var unit = TextAnimation.Numbered(text, a?.Unit ?? "all");
        foreach (var p in pieces) p.Unit = a is { Unit: "line", Start: not "onClick" } ? p.Line : unit[p.At];
        for (int i = pieces.Max(p => p.Unit); i >= 0; i--) parts.Add(new());

        var seen = pieces.Where(p => !Blank(p)).ToList();
        foreach (var line in seen.GroupBy(p => p.Line)) lines.Add((Around(line), line.Min(p => p.Unit)));
        var all = Around(seen);
        Brush usual = st.Gradient != null && !all.IsEmpty ? Fade(all) : st.Color.Brush;
        var look = new TextSpan?[text.Length];
        int n = 0;
        foreach (var s in spans ?? []) for (int i = 0; i < s.Text.Length; i++) look[n++] = s;

        foreach (var g in pieces.GroupBy(p => p.Unit))
        {
            var part = parts[g.Key];
            part.Box = Around(g.Where(p => !Blank(p)));
            var shape = new GeometryGroup { FillRule = FillRule.Nonzero };
            using (var mark = part.Mark.Open())
            using (var face = part.Face.Open())
                foreach (var p in g)
                {
                    var s = look[p.At];
                    var color = s?.Color?.Brush ?? usual;
                    if (s?.Highlight != null) mark.DrawRectangle(s.Highlight.Brush, null, p.Box);
                    face.DrawGlyphRun(color, p.Run);
                    if (NeedsShape) shape.Children.Add(p.Run.BuildGeometry());
                    void Rule(double up)
                    {
                        double em = p.Run.FontRenderingEmSize;
                        var b = new Rect(p.Box.X, p.Run.BaselineOrigin.Y - em * up, p.Box.Width, em * 0.06);
                        face.DrawRectangle(color, null, b);
                        if (NeedsShape) shape.Children.Add(new RectangleGeometry(b));
                    }
                    if (s?.Underline == true) Rule(-0.1);
                    if (s?.Strike == true) Rule(0.3);
                }
            if (NeedsShape) using (var dc = part.Back.Open()) Behind(dc, shape);
        }
    }

    static Rect Around(IEnumerable<Piece> ps) { var r = Rect.Empty; foreach (var p in ps) r.Union(p.Box); return r; }

    static void Shift(Piece p, double x)
    {
        var g = p.Run;
        p.Run = Run(g, g.GlyphIndices, new(g.BaselineOrigin.X + x, g.BaselineOrigin.Y), g.AdvanceWidths, g.GlyphOffsets);
        p.Box.X += x;
    }
    static GlyphRun Run(GlyphRun g, IList<ushort> glyphs, Point at, IList<double> widths, IList<Point>? offsets) =>
        new(g.GlyphTypeface, g.BidiLevel, g.IsSideways, g.FontRenderingEmSize, g.PixelsPerDip, glyphs, at, widths, offsets, null, null, null, null, g.Language);

    /// Each letter where the layout put it. Text that runs right to left stays in whole runs.
    static List<Piece> Pieces(FormattedText f, string text, Point at)
    {
        var all = new DrawingGroup();
        using (var dc = all.Open()) dc.DrawText(f, at);
        var o = new List<Piece>();
        int next = 0, line = -1;
        double last = double.NaN;
        void Add(GlyphRun g, int from, int to, int chars, double x, char? first)
        {
            if (first is { } c && text.IndexOf(c, Math.Min(next, text.Length)) is >= 0 and var i) next = i;
            double y = g.BaselineOrigin.Y, em = g.FontRenderingEmSize;
            double[] widths = [.. g.AdvanceWidths.Skip(from).Take(to - from)];
            double wide = Math.Max(0, widths.Sum());
            if (double.IsNaN(last) || Math.Abs(y - last) > 1) { line++; last = y; }
            o.Add(new()
            {
                At = next, Line = line, Box = new(g.BidiLevel % 2 == 1 ? x - wide : x, y - g.GlyphTypeface.Baseline * em, wide, g.GlyphTypeface.Height * em),
                Run = Run(g, [.. g.GlyphIndices.Skip(from).Take(to - from)], new(x, y), widths, g.GlyphOffsets is { Count: > 0 } off ? [.. off.Skip(from).Take(to - from)] : null),
            });
            next += chars;
        }
        void Walk(Drawing d)
        {
            if (d is DrawingGroup more) foreach (var c in more.Children) Walk(c);
            if (d is not GlyphRunDrawing { GlyphRun: { } g }) return;
            int glyphs = g.GlyphIndices.Count, chars = g.Characters is { Count: > 0 } cs ? cs.Count : glyphs;
            if (g.BidiLevel % 2 == 1) { Add(g, 0, glyphs, chars, g.BaselineOrigin.X, null); return; }
            int Glyph(int c) => c >= chars ? glyphs : g.ClusterMap is { Count: > 0 } m ? m[c] : c;
            double x = g.BaselineOrigin.X;
            for (int c = 0, end; c < chars; c = end)
            {
                end = c + 1;
                while (end < chars && Glyph(end) == Glyph(c)) end++;
                Add(g, Glyph(c), Glyph(end), end - c, x, g.Characters is { Count: > 0 } named ? named[c] : null);
                x += o[^1].Box.Width;
            }
        }
        Walk(all);
        return o;
    }

    /// How wide each character is.
    public static double[] Widths(FormattedText f, string text)
    {
        var w = new double[text.Length];
        foreach (var p in Pieces(f, text, new())) if (p.At < w.Length) w[p.At] += p.Box.Width;
        return w;
    }

    bool NeedsShape => st.Shadow || st.Glow != null || st.Outline > 0;

    LinearGradientBrush Fade(Rect r)
    {
        double a = st.Gradient!.Angle * Math.PI / 180, dx = Math.Cos(a) / 2, dy = Math.Sin(a) / 2;
        Point P(double x, double y) => new(r.X + r.Width * x, r.Y + r.Height * y);
        var b = new LinearGradientBrush(st.Color.Color, st.Gradient.Color.Color, P(0.5 - dx, 0.5 - dy), P(0.5 + dx, 0.5 + dy)) { MappingMode = BrushMappingMode.Absolute };
        b.Freeze();
        return b;
    }

    /// Soft light or shade: the letters' outline drawn wider and fainter each time.
    static void Halo(DrawingContext dc, Geometry g, RGBA color, double blur)
    {
        int steps = blur <= 0 ? 1 : Math.Clamp((int)Math.Ceiling(blur / 2), 5, 16);
        for (int i = 0; i < steps; i++)
        {
            var c = new RGBA(color.R, color.G, color.B, color.A * 2 * (steps - i) / (steps * (steps + 1))).Brush;
            dc.DrawGeometry(c, new Pen(c, blur * 2 * i / steps) { LineJoin = PenLineJoin.Round }, g);
        }
    }

    void Behind(DrawingContext dc, Geometry g)
    {
        if (st.Glow != null) Halo(dc, g, st.Glow.Color, st.Glow.Radius);
        if (st.Shadow)
        {
            var sh = st.ShadowStyle ?? new();
            dc.PushTransform(new TranslateTransform(sh.X, sh.Y));
            Halo(dc, g, sh.Color, sh.Blur);
            dc.Pop();
        }
        if (st.Outline > 0) dc.DrawGeometry(null, new Pen(st.OutlineColor.Brush, st.Outline * 2) { LineJoin = PenLineJoin.Round }, g);
    }

    /// With no animation or no start, the words are drawn finished and still.
    public void Paint(DrawingContext dc, TextAnimation? a = null, Playback? play = null)
    {
        var poses = new TextAnimation.Pose[parts.Count];
        Array.Fill(poses, TextAnimation.Pose.Still);
        if (a != null && play?.Start is { } start) Arrange(poses, a, play, start);
        if (st.LineBox is { } b)
            foreach (var (box, unit) in lines)
            {
                var p = poses[unit];
                if (p.Hidden) continue;
                var r = Rect.Inflate(box, Math.Max(0, b.Padding), Math.Max(0, b.Padding) / 2);
                if (a?.Unit is "line" or "all") r.Offset(p.X * size, p.Y * size);
                dc.PushOpacity(p.Opacity);
                dc.DrawRoundedRectangle(b.Color.Brush, null, r, b.Radius, b.Radius);
                dc.Pop();
            }
        for (int i = 0; i < poses.Length; i++) Put(dc, parts[i].Mark, parts[i].Box, poses[i]);
        for (int i = 0; i < poses.Length; i++) Put(dc, parts[i].Back, parts[i].Box, poses[i]);
        for (int i = 0; i < poses.Length; i++) Put(dc, parts[i].Face, parts[i].Box, poses[i]);
    }

    static void Arrange(TextAnimation.Pose[] poses, TextAnimation a, Playback play, DateTime start)
    {
        int n = poses.Length;
        double t = (play.Now - start).TotalSeconds;
        var clicks = a.Start == "onClick" ? play.Clicks?.Select(c => (c - start).TotalSeconds).ToList() : null;
        double? gone = a.BuildOut && play.End is { } end ? (play.Now - end).TotalSeconds : null;
        for (int i = 0; i < n; i++)
        {
            int rank = clicks != null ? i : a.Rank(i, n);
            double p = clicks != null ? a.Progress(rank, t, clicks) : a.Progress(rank, t);
            if (gone is { } g) p = Math.Min(p, 1 - a.OutProgress(rank, g));
            poses[i] = a.At(p, rank, t);
        }
        if (a.BuildOut) play.Leaving = Math.Max(play.Leaving, a.OutLength(n));
        play.Moving |= a.Motion != "none" || (gone != null ? gone < a.OutLength(n) : clicks != null ? clicks.Count > 0 && t < clicks[^1] + a.Duration : t < a.BuildLength(n));
    }

    void Put(DrawingContext dc, DrawingGroup d, Rect box, TextAnimation.Pose p)
    {
        if (d.Children.Count == 0 || p.Hidden) return;
        if (p == TextAnimation.Pose.Still || box.IsEmpty) { dc.DrawDrawing(d); return; }
        dc.PushOpacity(p.Opacity);
        dc.PushClip(p.Reveal > 0.999 ? null : new RectangleGeometry(new(box.X - size, box.Y - size, size + box.Width * p.Reveal, box.Height + size * 2)));
        dc.PushTransform(new TranslateTransform(p.X * size, p.Y * size));
        dc.PushTransform(new ScaleTransform(p.Scale, p.Scale, box.X + box.Width / 2, box.Y + box.Height / 2));
        if (p.Blur <= 0.001) dc.DrawDrawing(d);
        else
        {
            // Out of focus: faint copies around where the words belong.
            for (int i = 0; i < 12; i++)
            {
                double way = i * Math.PI / 6, far = p.Blur * size * (i % 2 == 0 ? 1 : 0.5);
                dc.PushOpacity(0.22);
                dc.PushTransform(new TranslateTransform(Math.Cos(way) * far, Math.Sin(way) * far));
                dc.DrawDrawing(d);
                dc.Pop(); dc.Pop();
            }
        }
        dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
    }
}
