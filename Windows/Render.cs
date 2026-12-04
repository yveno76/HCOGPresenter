using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace CueScreens;

/// Draws slides on the 1920 by 1080 design canvas.
public static class Draw
{
    public const double W = 1920, H = 1080;
    static readonly Dictionary<(string, int, DateTime), BitmapSource?> images = [];

    /// A picture, read no larger than it is shown.
    public static BitmapSource? Image(string? path, int maxWidth = 3840)
    {
        if (path == null || !File.Exists(path)) return null;
        var key = (path, maxWidth, File.GetLastWriteTimeUtc(path));
        if (images.TryGetValue(key, out var hit)) return hit;
        BitmapSource? img = null;
        try
        {
            var uri = new Uri(path, UriKind.Absolute);
            int w = BitmapFrame.Create(uri, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).PixelWidth;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.UriSource = uri;
            if (w > maxWidth) b.DecodePixelWidth = maxWidth;
            b.EndInit();
            b.Freeze();
            img = b;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or ArgumentException or OverflowException
                                      or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { }
        return images[key] = img;
    }

    /// Where a picture lands in a frame: filling it, fitted or stretched, then zoomed and moved.
    public static Rect Place(double w, double h, Size into, MediaAdjust? a)
    {
        a ??= new();
        double sx = into.Width / Math.Max(1, w), sy = into.Height / Math.Max(1, h);
        if (a.Scaling != "stretch") sx = sy = a.Scaling == "fit" ? Math.Min(sx, sy) : Math.Max(sx, sy);
        sx *= a.Zoom; sy *= a.Zoom;
        double k = into.Width / W;
        return new((into.Width - w * sx) / 2 + a.OffsetX * k, (into.Height - h * sy) / 2 + a.OffsetY * k, w * sx, h * sy);
    }

    public static void Media(DrawingContext dc, MediaRef m, MediaPlayer? player, Size size, int maxWidth = 3840)
    {
        var all = new Rect(size);
        dc.PushClip(new RectangleGeometry(all));
        var a = m.Adjust;
        dc.PushTransform(new ScaleTransform(a?.FlipH == true ? -1 : 1, a?.FlipV == true ? -1 : 1, size.Width / 2, size.Height / 2));
        if (m.Kind == "color") dc.DrawRectangle((RGBA.Hex(m.Path) ?? RGBA.Black).Brush, null, all);
        else if (m.Kind == "image" && Image(m.Path, maxWidth) is { } img) dc.DrawImage(img, Place(img.PixelWidth, img.PixelHeight, size, a));
        else if (m.Kind == "video" && player is { NaturalVideoWidth: > 0 }) dc.DrawVideo(player, Place(player.NaturalVideoWidth, player.NaturalVideoHeight, size, a));
        else if (m.Kind == "video" && player == null)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(30, 36, 44)), null, all);
            Words(dc, "▶  " + m.Name, new() { Size = size.Height * 0.09, Weight = 500, Shadow = false, Color = new(1, 1, 1, 0.5) }, all);
        }
        dc.Pop(); dc.Pop();
    }

    /// One slide with its theme. `stillMedia` draws the media it fires under its words, for thumbnails.
    public static void Slide(DrawingContext dc, Slide s, Theme theme, bool background, bool stillMedia)
    {
        var all = new Rect(0, 0, W, H);
        if (stillMedia && s.Media is { Kind: not "audio" } m) Media(dc, m, null, all.Size, 480);
        else if (background)
        {
            dc.DrawRectangle(theme.Background.Brush, null, all);
            if (theme.Media != null) Media(dc, theme.Media, null, all.Size);
        }
        if (s.Background != null) dc.DrawRectangle(s.Background.Brush, null, all);
        foreach (var e in s.Elements) Element(dc, e, theme, true);
    }

    /// Text in the standard box follows the theme's box, so a lower third look moves the lyrics down.
    public static Box BoxOf(SlideElement e, Theme theme) => e.Kind == "text" && e.Box.IsSafe ? theme.TextBox : e.Box;

    /// Where the words go inside their box: a filled box keeps them off its edges.
    public static Rect Inside(SlideElement e, Rect r)
    {
        if (e.Fill != null) r.Inflate(-Math.Min(16, r.Width / 2), -Math.Min(16, r.Height / 2));
        return r;
    }

    public static void Element(DrawingContext dc, SlideElement e, Theme theme, bool themeBox)
    {
        var r = (themeBox ? BoxOf(e, theme) : e.Box).Rect;
        double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        dc.PushOpacity(Math.Clamp(e.Opacity, 0, 1));
        dc.PushTransform(new RotateTransform(e.Rotation, cx, cy));
        dc.PushTransform(new ScaleTransform(e.FlipX ? -1 : 1, e.FlipY ? -1 : 1, cx, cy));
        var pen = e.Stroke != null && e.StrokeWidth > 0 ? new Pen(e.Stroke.Brush, e.StrokeWidth) : null;
        if (e.Kind == "shape") Shape(dc, e, r, pen);
        else
        {
            if (e.Fill != null || pen != null) dc.DrawRoundedRectangle(e.Fill?.Brush, pen, r, e.CornerRadius, e.CornerRadius);
            if (e.Kind == "text")
                Words(dc, e.Text, e.Style ?? theme.Text, Inside(e, r), e.Spans);
            else if (e.Kind == "image" && Image(e.ImagePath) is { } img)
            {
                var at = Place(img.PixelWidth, img.PixelHeight, r.Size, new() { Scaling = "fit" });
                at.Offset(r.X, r.Y);
                dc.DrawImage(img, at);
            }
            else if (e.Kind == "media" && e.Media != null)
            {
                dc.PushTransform(new TranslateTransform(r.X, r.Y));
                dc.PushClip(new RectangleGeometry(new(r.Size), e.CornerRadius, e.CornerRadius));
                Media(dc, e.Media, null, r.Size);
                dc.Pop(); dc.Pop();
            }
        }
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    static void Shape(DrawingContext dc, SlideElement e, Rect r, Pen? pen)
    {
        var fill = (e.Fill ?? new(1, 1, 1, 0.9)).Brush;
        switch (e.Shape)
        {
            case "ellipse": dc.DrawEllipse(fill, pen, new(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2); break;
            case "line":
                var line = new Pen((e.Stroke ?? RGBA.White).Brush, Math.Max(2, e.StrokeWidth)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(line, new(r.X, r.Y + r.Height / 2), new(r.Right, r.Y + r.Height / 2));
                break;
            case "triangle":
                var g = new PathGeometry([new PathFigure(new(r.X + r.Width / 2, r.Y), [new PolyLineSegment([r.BottomRight, r.BottomLeft], true)], true)]);
                dc.DrawGeometry(fill, pen, g);
                break;
            default: dc.DrawRoundedRectangle(fill, pen, r, e.CornerRadius, e.CornerRadius); break;
        }
    }

    static readonly Dictionary<string, FontFamily> families = [];
    /// The style's font, or Segoe UI where it isn't installed (Figtree is a free download).
    public static FontFamily Family(string name) => families.TryGetValue(name, out var f) ? f : families[name] = new(name + ", Segoe UI");

    static bool Fits(List<TextSpan>? spans, string text) => spans != null && spans.Sum(s => s.Text.Length) == text.Length;
    public static FontWeight Weight(bool bold, TextStyle st) => !bold ? FontWeights.Normal : st.Weight >= 700 ? FontWeights.Black : FontWeights.Bold;
    public static TextDecorationCollection Lines(TextSpan s) =>
        [.. s.Underline == true ? TextDecorations.Underline : [], .. s.Strike == true ? TextDecorations.Strikethrough : []];

    /// How much smaller the words are drawn to fit their box, no smaller than a quarter.
    public static double Shrink(string text, TextStyle st, Rect r, List<TextSpan>? spans)
    {
        bool Ok(double k) { var t = Layout(text, st, st.Size * k, r.Width, spans); return t.Height <= r.Height + 0.5 && t.MinWidth <= r.Width + 0.5; }
        if (!st.ShrinkToFit || Ok(1)) return 1;
        double lo = 0.25, hi = 1;
        for (int i = 0; i < 7; i++) { double mid = (lo + hi) / 2; if (Ok(mid)) lo = mid; else hi = mid; }
        return lo;
    }

    static FormattedText Layout(string text, TextStyle st, double size, double width, List<TextSpan>? spans)
    {
        var face = new Typeface(Family(st.Font), st.Italic ? FontStyles.Italic : FontStyles.Normal, FontWeight.FromOpenTypeWeight(Math.Clamp(st.Weight, 1, 999)), FontStretches.Normal);
        var f = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, st.Color.Brush, 1)
        {
            MaxTextWidth = Math.Max(1, width),
            TextAlignment = st.HAlign switch { "leading" => TextAlignment.Left, "trailing" => TextAlignment.Right, _ => TextAlignment.Center },
            LineHeight = Math.Max(1, size * face.FontFamily.LineSpacing + st.LineSpacing * size / st.Size),
        };
        // Words formatted one by one. Left plain when the formatting no longer matches the words.
        if (Fits(spans, text))
        {
            int at = 0;
            foreach (var s in spans!)
            {
                int n = s.Text.Length;
                if (n == 0) continue;
                if (s.Bold is { } b) f.SetFontWeight(Weight(b, st), at, n);
                if (s.Italic is { } i) f.SetFontStyle(i ? FontStyles.Italic : FontStyles.Normal, at, n);
                if (s.Underline == true || s.Strike == true) f.SetTextDecorations(Lines(s), at, n);
                if (s.Color != null) f.SetForegroundBrush(s.Color.Brush, at, n);
                if (s.Scale is > 0 and var k) f.SetFontSize(size * k, at, n);
                if (s.Font != null) f.SetFontFamily(Family(s.Font), at, n);
                at += n;
            }
        }
        return f;
    }

    /// Words in a box, made smaller until they fit.
    public static void Words(DrawingContext dc, string text, TextStyle st, Rect r, List<TextSpan>? spans = null)
    {
        text = st.Cased(Tokens.Fill(text));
        if (text.Trim() == "" || r.Width < 1 || r.Height < 1 || st.Size <= 0) return;
        var f = Layout(text, st, st.Size * Shrink(text, st, r, spans), r.Width, spans);
        var at = new Point(r.X, st.VAlign switch { "top" => r.Y, "bottom" => r.Bottom - f.Height, _ => r.Y + (r.Height - f.Height) / 2 });
        if (Fits(spans, text))
        {
            int start = 0;
            foreach (var s in spans!)
            {
                if (s.Highlight != null && s.Text != "") dc.DrawGeometry(s.Highlight.Brush, null, f.BuildHighlightGeometry(at, start, s.Text.Length));
                start += s.Text.Length;
            }
        }
        if (st.Shadow || st.Outline > 0)
        {
            var g = f.BuildGeometry(at);
            if (st.Shadow)
            {
                // A soft shadow: the letters' outline drawn wider and fainter each time.
                var sh = st.ShadowStyle ?? new();
                dc.PushTransform(new TranslateTransform(sh.X, sh.Y));
                const int steps = 4;
                var c = new RGBA(sh.Color.R, sh.Color.G, sh.Color.B, sh.Color.A / steps).Brush;
                for (int i = 0; i < steps; i++)
                    dc.DrawGeometry(c, new Pen(c, sh.Blur * 2 * i / steps) { LineJoin = PenLineJoin.Round }, g);
                dc.Pop();
            }
            if (st.Outline > 0) dc.DrawGeometry(null, new Pen(st.OutlineColor.Brush, st.Outline * 2) { LineJoin = PenLineJoin.Round }, g);
        }
        dc.DrawText(f, at);
    }
}

/// Runs a drawing on the design canvas, fitted to whatever size it is given.
public class CanvasView : FrameworkElement
{
    readonly Action<DrawingContext> draw;
    readonly bool ticks;
    public CanvasView(Action<DrawingContext> draw, bool ticks = false)
    {
        this.draw = draw;
        this.ticks = ticks;
        ClipToBounds = true;
        if (!ticks) return;
        Loaded += (_, _) => { Live.Shared.Tick -= InvalidateVisual; Live.Shared.Tick += InvalidateVisual; };
        Unloaded += (_, _) => Live.Shared.Tick -= InvalidateVisual;
    }
    protected override void OnRender(DrawingContext dc)
    {
        double s = Math.Min(ActualWidth / Draw.W, ActualHeight / Draw.H);
        if (s <= 0) return;
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, (ActualWidth - Draw.W * s) / 2, (ActualHeight - Draw.H * s) / 2));
        draw(dc);
        dc.Pop();
    }
    public static CanvasView Of(Slide s, Theme t, bool background, bool stillMedia = false) =>
        new(dc => Draw.Slide(dc, s, t, background, stillMedia), s.Elements.Any(e => Tokens.Ticks(e.Text)));
}

/// The media layer fills a screen of any shape.
public class MediaView : FrameworkElement
{
    readonly MediaRef media;
    readonly Playing? playing;
    public MediaView(MediaRef m, Playing? p)
    {
        media = m; playing = p;
        if (p != null) { Loaded += (_, _) => p.Ready += InvalidateVisual; Unloaded += (_, _) => p.Ready -= InvalidateVisual; }
    }
    protected override void OnRender(DrawingContext dc) => Draw.Media(dc, media, playing?.Player, RenderSize);
}

/// One layer of a screen. Each change comes in with its own transition.
public class LayerHost : Grid
{
    object? key;
    string content = "";
    FrameworkElement? current;
    public LayerHost() => ClipToBounds = true;

    /// `key` says which thing it is; `body` what it looks like, so an edit to the live slide shows at once without a fade.
    public void Set(object? key, string body, Func<FrameworkElement> make, Transition t, bool opaque)
    {
        if (Equals(key, this.key) && body == content) return;
        bool edited = key != null && Equals(key, this.key);
        this.key = key; content = body;
        var old = current;
        current = key == null ? null : make();
        if (current != null) Children.Add(current);
        double secs = edited || !IsLoaded ? 0 : t.Seconds;
        if (secs <= 0) { if (old != null) Children.Remove(old); return; }

        var time = new Duration(TimeSpan.FromSeconds(secs));
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        void Fade(UIElement e, double? from, double to, double start = 0, double part = 1) => e.BeginAnimation(OpacityProperty,
            new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromSeconds(secs * part), BeginTime = TimeSpan.FromSeconds(secs * start), EasingFunction = ease });
        var (dx, dy) = t.Direction switch { "right" => (1, 0), "up" => (0, -1), "down" => (0, 1), _ => (-1, 0) };
        void Move(UIElement e, double from, double to)
        {
            var m = new TranslateTransform(dx * from * ActualWidth, dy * from * ActualHeight);
            e.RenderTransform = m;
            m.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx * to * ActualWidth, time) { EasingFunction = ease });
            m.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy * to * ActualHeight, time) { EasingFunction = ease });
        }
        bool oldLeaves = !opaque || current == null;
        switch (t.Kind)
        {
            case "dip":
                if (old != null) Fade(old, null, 0, 0, 0.5);
                if (current != null) { current.Opacity = 0; Fade(current, 0, 1, 0.5, 0.5); }
                break;
            case "push":
                if (old != null) Move(old, 0, 1);
                if (current != null) Move(current, -1, 0);
                break;
            case "cover":
                if (current != null) Move(current, -1, 0);
                if (old != null && oldLeaves) Fade(old, null, 0);
                break;
            case "wipe" when current != null:
                var full = new Rect(0, 0, ActualWidth, ActualHeight);
                var from = new Rect(dx < 0 ? ActualWidth : 0, dy < 0 ? ActualHeight : 0, dx == 0 ? ActualWidth : 0, dy == 0 ? ActualHeight : 0);
                var clip = new RectangleGeometry(full);
                current.Clip = clip;
                clip.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(from, full, time) { EasingFunction = ease });
                if (old != null && oldLeaves) Fade(old, null, 0);
                break;
            case "zoom" when current != null:
                var z = new ScaleTransform(0.8, 0.8, ActualWidth / 2, ActualHeight / 2);
                current.RenderTransform = z;
                z.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, time) { EasingFunction = ease });
                z.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, time) { EasingFunction = ease });
                goto default;
            default:
                if (current != null) Fade(current, 0, 1);
                if (old != null && oldLeaves) Fade(old, null, 0);
                break;
        }
        if (old != null) RemoveLater(old, secs);
    }
    async void RemoveLater(UIElement old, double secs)
    {
        await Task.Delay(TimeSpan.FromSeconds(secs + 0.05));
        Children.Remove(old);
    }
}

/// Everything one screen shows, following the current look. Bottom to top: media, slide, announcements, overlays, messages.
public class ScreenView : Grid
{
    readonly Guid id;
    readonly LayerHost media = new(), slide = new(), announce = new(), props = new(), message = new();
    readonly CanvasView stage;
    static Store Lib => Store.Shared;
    static Live Now => Live.Shared;

    public ScreenView(Guid screen)
    {
        id = screen;
        Background = Brushes.Black;
        ClipToBounds = true;
        stage = new(dc => StageDraw.Layout(dc, id), true);
        foreach (var l in new UIElement[] { media, slide, announce, props, message, stage }) Children.Add(l);
        Update();
        Loaded += (_, _) => { Now.Changed -= Update; Now.Changed += Update; Update(); };
        Unloaded += (_, _) => Now.Changed -= Update;
    }

    void Update()
    {
        var sc = Lib.Show.Screens.FirstOrDefault(s => s.Id == id);
        bool isStage = sc?.Role == "stage";
        stage.Visibility = isStage ? Visibility.Visible : Visibility.Collapsed;
        if (isStage) { stage.InvalidateVisual(); return; }

        var look = Lib.CurrentLook.For(id);
        var live = Lib.Presentation(Now.Slide?.PresentationID);
        bool showMedia = look.Layers.Contains("media") && !(look.SongsWordsOnly && live?.Kind == "song");
        var m = !showMedia ? null : Now.Media?.Ref ?? (Now.Logo ? Lib.Show.Logo : null);
        media.Set(m == null ? null : (object?)Now.Media ?? m.Id, "", () => new MediaView(m!, Now.Media), sc?.MediaTransition ?? Now.MediaTransition, true);

        SetSlide(slide, look.Layers.Contains("slide") ? Now.CurrentSlide : null, live, look, m == null, sc?.SlideTransition ?? Now.SlideTransition);
        SetSlide(announce, look.Layers.Contains("announcements") ? Now.PlaySlide(Now.Announcement) : null,
            Lib.Presentation(Now.Announcement?.PresentationID), null, m == null, sc?.SlideTransition ?? Now.AnnounceTransition);

        var fade = new Transition("dissolve", (sc?.SlideTransition ?? Lib.Show.SlideTransition).Seconds);
        var up = look.Layers.Contains("props") ? Lib.Show.Props.Where(p => Now.Props.Contains(p.Id)).ToList() : [];
        props.Set(up.Count == 0 ? null : string.Join(",", up.Select(p => p.Id)), Json.Write(up), () => new CanvasView(dc =>
        {
            foreach (var e in up.SelectMany(p => p.Elements)) Draw.Element(dc, e, Lib.DefaultTheme, false);
        }, up.SelectMany(p => p.Elements).Any(e => Tokens.Ticks(e.Text))), fade, false);

        var msg = look.Layers.Contains("messages") ? Now.Message : null;
        var def = Lib.Show.Messages.FirstOrDefault(d => d.Id == msg?.Id);
        message.Set(def == null ? null : msg, def == null ? "" : Json.Write(def.Box) + Json.Write(def.Style) + Json.Write(def.Fill), () => new CanvasView(dc =>
            Draw.Element(dc, new() { Text = msg!.Value.Text, Box = def!.Box, Style = def.Style, Fill = def.Fill }, Lib.DefaultTheme, false), Tokens.Ticks(msg!.Value.Text)), fade, false);
    }

    /// A screen whose look sets a theme (the stream's lower third) shows the words as one block in it.
    static void SetSlide(LayerHost host, PlaySlide? ps, Presentation? p, ScreenLook? look, bool background, Transition t)
    {
        var s = ps?.Slide;
        var theme = p == null ? null : Lib.ThemeFor(p);
        if (s != null && p != null && look != null && (look.ThemeID != null || look.LowerThirdID != null))
        {
            s = s.Flattened;
            if (s.Elements.Count == 0) s = null;
            theme = Lib.Theme(p.StreamThemeID) ?? Lib.Theme(look.ThemeID) ?? Lib.Theme(Defaults.LowerThird) ?? theme;
        }
        host.Set(s == null ? null : (s.Id, theme!.Id), s == null ? "" : Json.Write(s.Elements) + Json.Write(theme) + s.Background?.HexString + background,
            () => CanvasView.Of(s!, theme!, background), t, false);
    }
}

/// Stage displays: current and next words, notes, clocks and timers.
public static class StageDraw
{
    public static void Layout(DrawingContext dc, Guid screen)
    {
        var lib = Store.Shared; var live = Live.Shared;
        var sc = lib.Show.Screens.FirstOrDefault(s => s.Id == screen);
        Guid? id = live.StageLayouts.TryGetValue(screen, out var put) ? put : lib.CurrentLook.For(screen).StageLayoutID ?? sc?.StageLayoutID;
        var layout = lib.Show.StageLayouts.FirstOrDefault(l => l.Id == id) ?? lib.Show.StageLayouts[0];
        dc.DrawRectangle(layout.Background.Brush, null, new(0, 0, Draw.W, Draw.H));
        foreach (var i in layout.Items) Item(dc, i);
    }

    /// Clocks, timers and messages sit in the middle of their box unless they say otherwise.
    public static bool Centred(string kind) => kind is "clock" or "timer" or "stageMessage" or "videoCountdown";

    /// `sample` fills in for what isn't live, so a layout can be arranged with nothing on the screens.
    public static void Item(DrawingContext dc, StageItem i, bool sample = false)
    {
        var lib = Store.Shared; var live = Live.Shared;
        Live.Cue? cue = live.Slide, nextCue = cue == null ? null : live.NextCue;
        if (sample && cue == null && lib.Presentations.FirstOrDefault(p => p.Kind == "song" && p.Ordered().Count > 1) is { } song) (cue, nextCue) = (new(song.Id, 0), new(song.Id, song.Ordered().Count - 1));
        var r = i.Box.Rect;
        if (i.Fill != null) dc.DrawRoundedRectangle(i.Fill.Brush, null, r, i.CornerRadius ?? 0, i.CornerRadius ?? 0);
        if (i.BorderColor != null && i.Kind is not ("currentSlide" or "nextSlide")) dc.DrawRoundedRectangle(null, new Pen(i.BorderColor.Brush, i.BorderWidth ?? 2), r, i.CornerRadius ?? 0, i.CornerRadius ?? 0);
        bool centred = Centred(i.Kind);
        double pad = Math.Min(i.Padding ?? 8, Math.Min(r.Width, r.Height) / 2);
        var inner = Rect.Inflate(r, -pad, -pad);
        void Text(string s, RGBA? color = null, double scale = 1, Rect? at = null) => Draw.Words(dc, s, new()
        {
            Font = i.Font ?? "Figtree", Weight = i.Weight ?? 700, Size = i.Size * scale, Color = color ?? i.Color, Shadow = false, Uppercase = i.Uppercase == true,
            HAlign = i.HAlign ?? (centred ? "center" : "leading"), VAlign = i.VAlign ?? (centred ? "middle" : "top"),
        }, at ?? inner);
        void Picture(Live.Cue? c)
        {
            if (live.PlaySlide(c) is not { } ps || lib.Presentation(c!.PresentationID) is not { } p) return;
            double k = Math.Min(r.Width / Draw.W, r.Height / Draw.H);
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, r.X + (r.Width - Draw.W * k) / 2, r.Y + (r.Height - Draw.H * k) / 2));
            dc.PushClip(new RectangleGeometry(new(0, 0, Draw.W, Draw.H)));
            Draw.Slide(dc, ps.Slide, lib.ThemeFor(p), true, true);
            dc.Pop();
            if (i.BorderColor != null) dc.DrawRectangle(null, new Pen(i.BorderColor.Brush, (i.BorderWidth ?? 1) / k), new(0, 0, Draw.W, Draw.H));
            dc.Pop();
        }
        var cur = live.PlaySlide(cue);
        var next = live.PlaySlide(nextCue);
        switch (i.Kind)
        {
            case "currentSlide": Picture(cue); break;
            case "nextSlide": Picture(nextCue); break;
            case "currentText": Text(cur?.Slide.PlainText ?? ""); break;
            case "nextText": Text(next?.Slide.PlainText ?? ""); break;
            case "notes": Text(cur?.Slide.Notes is { Length: > 0 } notes ? notes : sample ? "Notes for this slide" : ""); break;
            case "clock": Text(Clock(live.Now, i.ClockFormat)); break;
            case "groupName": Text((i.Prefix ?? "") + cur?.Group.Name); break;
            case "nextGroup": if (next != null && next.Group.Id != cur?.Group.Id) Text((i.Prefix ?? "Next: ") + next.Group.Name); break;
            case "playlistItem": Text((i.Prefix ?? "") + lib.Presentation(cue?.PresentationID)?.Name); break;
            case "videoCountdown": if ((live.VideoRemaining ?? (sample ? 90 : null)) is { } v) Text(Live.Format(v)); break;
            case "stageMessage":
                if ((live.StageMessage ?? (sample ? "A message for the stage" : null)) is not { } message) break;
                if (i.Fill == null && i.BorderColor == null) dc.DrawRoundedRectangle(null, new Pen(i.Color.Brush, i.BorderWidth ?? 4), r, i.CornerRadius ?? 16, i.CornerRadius ?? 16);
                Text(message);
                break;
            case "timer":
                if (lib.Show.Timers.FirstOrDefault(t => t.Id == i.TimerID) is not { } def) break;
                double left = live.TimerValue(def), head = i.ShowLabel == false ? 0 : Math.Min(i.Size * 0.36, inner.Height * 0.4);
                if (head > 0) Text(def.Name.ToUpper(), i.LabelColor ?? new(0.56, 0.56, 0.58), 0.3, new(inner.X, inner.Y, inner.Width, head));
                Text(Live.Format(left), left < 0 ? i.OverrunColor ?? new(1, 0.27, 0.23) : null, 1, new(inner.X, inner.Y + head, inner.Width, inner.Height - head));
                break;
        }
    }

    /// Mac date patterns use "a" for AM and PM where .NET uses "tt".
    static string Clock(DateTime t, string? format)
    {
        try { return t.ToString((format ?? "h:mm:ss").Replace("a", "tt"), CultureInfo.InvariantCulture); }
        catch (FormatException) { return t.ToString("h:mm:ss", CultureInfo.InvariantCulture); }
    }
}
