using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;

namespace CueScreens;

// The library's records, named and shaped as in Sources/CueScreens/Model/Models.swift.
// Every size on a slide is in design points on a 1920 by 1080 canvas.

public class RGBA
{
    public double R { get; set; }
    public double G { get; set; }
    public double B { get; set; }
    public double A { get; set; } = 1;
    public RGBA() { }
    public RGBA(double r, double g, double b, double a = 1) { R = r; G = g; B = b; A = a; }

    static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
    public static RGBA From(Color c) => new(c.R / 255.0, c.G / 255.0, c.B / 255.0, c.A / 255.0);
    [JsonIgnore] public Color Color => Color.FromArgb(Byte(A), Byte(R), Byte(G), Byte(B));
    [JsonIgnore] public SolidColorBrush Brush { get { var b = new SolidColorBrush(Color); b.Freeze(); return b; } }
    [JsonIgnore] public string HexString => $"#{Byte(R):X2}{Byte(G):X2}{Byte(B):X2}";

    /// "#RRGGBB" or "#RRGGBBAA"; null when it isn't one.
    public static RGBA? Hex(string? s)
    {
        s = (s ?? "").Trim().TrimStart('#');
        if (s.Length is not (6 or 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        if (s.Length == 6) v = v << 8 | 0xff;
        return new((v >> 24 & 255) / 255.0, (v >> 16 & 255) / 255.0, (v >> 8 & 255) / 255.0, (v & 255) / 255.0);
    }
    public static RGBA White => new(1, 1, 1);
    public static RGBA Black => new(0, 0, 0);
    public static RGBA Clear => new(0, 0, 0, 0);
    public static RGBA Midnight => new(9 / 255.0, 14 / 255.0, 20 / 255.0);
    public static RGBA Grey => new(230 / 255.0, 231 / 255.0, 232 / 255.0);
    public static RGBA Refresh => new(202 / 255.0, 231 / 255.0, 249 / 255.0);
}

public class Box
{
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    public Box() { }
    public Box(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
    [JsonIgnore] public Rect Rect => new(X, Y, Math.Max(0, W), Math.Max(0, H));
    public static Box Safe => new(120, 90, 1680, 900);
    [JsonIgnore] public bool IsSafe => X == 120 && Y == 90 && W == 1680 && H == 900;
}

public class TextShadow : Rec
{
    public RGBA Color { get; set; } = new(0, 0, 0, 0.65);
    public double Blur { get; set; } = 10;
    public double X { get; set; }
    public double Y { get; set; } = 4;
}

public class TextStyle : Rec
{
    public string Font { get; set; } = "Figtree";
    public int Weight { get; set; } = 700;
    public bool Italic { get; set; }
    public double Size { get; set; } = 88;
    public RGBA Color { get; set; } = RGBA.White;
    public string HAlign { get; set; } = "center";
    public string VAlign { get; set; } = "middle";
    public double LineSpacing { get; set; } = 8;
    public bool Uppercase { get; set; }
    public bool Shadow { get; set; } = true;
    public double Outline { get; set; }
    public RGBA OutlineColor { get; set; } = RGBA.Black;
    public bool ShrinkToFit { get; set; } = true;
    public TextShadow? ShadowStyle { get; set; }
    public string Capitalization { get; set; } = "asTyped";
    public double Tracking { get; set; }                // space between letters
    public TextGlow? Glow { get; set; }
    public TextGradient? Gradient { get; set; }
    public LineBox? LineBox { get; set; }
    public TextAnimation? Animation { get; set; }
    public TextScroll? Scroll { get; set; }
    public string List { get; set; } = "none";          // a bullet or number before each paragraph

    public TextStyle Clone() => (TextStyle)MemberwiseClone();

    public string Cased(string s)
    {
        if (Uppercase) return s.ToUpper(CultureInfo.CurrentCulture);
        return Capitalization switch
        {
            "lower" => s.ToLower(CultureInfo.CurrentCulture),
            "title" => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLower(CultureInfo.CurrentCulture)),
            "sentence" => string.Join("\n", s.Split('\n').Select(l => l.Length == 0 ? l : char.ToUpper(l[0]) + l[1..].ToLower(CultureInfo.CurrentCulture))),
            _ => s,
        };
    }
}

public class TextSpan : Rec
{
    public string Text { get; set; } = "";
    public bool? Bold { get; set; }
    public bool? Italic { get; set; }
    public bool? Underline { get; set; }
    public bool? Strike { get; set; }
    public RGBA? Color { get; set; }
    public RGBA? Highlight { get; set; }
    public double? Scale { get; set; }
    public string? Font { get; set; }
    public TextSpan With(string text) { var s = (TextSpan)MemberwiseClone(); s.Text = text; return s; }
}

public class MediaAdjust : Rec
{
    public string Scaling { get; set; } = "fill";
    public double Zoom { get; set; } = 1;
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public bool FlipH { get; set; }
    public bool FlipV { get; set; }
    public double InPoint { get; set; }
    public double? OutPoint { get; set; }
    public double Speed { get; set; } = 1;
    public double Volume { get; set; } = 1;
    public string? End { get; set; }
}

public class MediaRef : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Path { get; set; } = "";              // an absolute path, or "#RRGGBB" for a color
    public string Kind { get; set; } = "image";
    public bool Loop { get; set; } = true;
    public bool Muted { get; set; }
    public MediaAdjust? Adjust { get; set; }

    [JsonIgnore] public string Name => Kind is "image" or "video" or "audio" ? Path[(Path.LastIndexOfAny(['/', '\\']) + 1)..] : Path;
    [JsonIgnore] public string EndBehavior => Adjust?.End ?? (Loop ? "loop" : "hold");

    /// The same file with the same adjustments keeps playing instead of starting over.
    public bool ShowsSame(MediaRef? o) => o != null && Path == o.Path && Kind == o.Kind
        && Json.Write(Adjust ?? new()) == Json.Write(o.Adjust ?? new());

    public const string FileFilter = "Media|*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.gif;*.bmp;*.webp;*.mov;*.mp4;*.m4v;*.avi;*.wmv;*.mp3;*.m4a;*.wav;*.aac;*.wma";
    public static MediaRef? From(string file)
    {
        var p = file.Replace('\\', '/');                // the Mac app finds a library's Media folder by forward slashes
        return System.IO.Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".png" or ".heic" or ".tif" or ".tiff" or ".gif" or ".bmp" or ".webp" => new() { Path = p, Kind = "image", Loop = false },
            ".mov" or ".mp4" or ".m4v" or ".avi" or ".wmv" or ".mxf" => new() { Path = p, Kind = "video" },
            ".mp3" or ".m4a" or ".wav" or ".aac" or ".wma" or ".aif" or ".aiff" => new() { Path = p, Kind = "audio", Loop = false },
            _ => null,
        };
    }
}

public class SlideElement : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Kind { get; set; } = "text";
    public string Text { get; set; } = "";
    public Box Box { get; set; } = Box.Safe;
    public TextStyle? Style { get; set; }
    public string? ImagePath { get; set; }
    public RGBA? Fill { get; set; }
    public double CornerRadius { get; set; }
    public MediaRef? Media { get; set; }
    public string Shape { get; set; } = "rectangle";
    public RGBA? Stroke { get; set; }
    public double StrokeWidth { get; set; }
    public double Rotation { get; set; }
    public double Opacity { get; set; } = 1;
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
    public List<TextSpan>? Spans { get; set; }
    public SwiftEnum? Build { get; set; }               // its animation, apart from its look
    public bool Locked { get; set; }
    public string Name { get; set; } = "";
    public bool KeepsShape { get; set; }

    [JsonIgnore] public string Title => Name != "" ? Name : Kind switch
    {
        "text" => Text.Trim() == "" ? "Text" : Text.Trim().Split('\n')[0],
        "media" => Media?.Name ?? "Media",
        "shape" => char.ToUpper(Shape[0]) + Shape[1..],
        _ => "Picture",
    };
}

public class Transition : Rec
{
    public string Kind { get; set; } = "dissolve";
    public double Duration { get; set; } = 0.5;
    public string Direction { get; set; } = "left";
    public Transition() { }
    public Transition(string kind, double duration) { Kind = kind; Duration = duration; }
    [JsonIgnore] public double Seconds => Kind == "cut" ? 0 : Math.Max(0, Duration);
}

public class Slide : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Label { get; set; } = "";
    public List<SlideElement> Elements { get; set; } = [];
    public string Notes { get; set; } = "";
    public MediaRef? Media { get; set; }
    public MediaRef? Audio { get; set; }
    public List<SwiftEnum> Actions { get; set; } = [];
    public bool Enabled { get; set; } = true;
    public double? AutoAdvance { get; set; }
    public string? Chords { get; set; }
    public Transition? Transition { get; set; }
    public Transition? MediaTransition { get; set; }
    public RGBA? Background { get; set; }

    [JsonIgnore] public string PlainText => string.Join("\n", Elements.Where(e => e.Kind == "text").Select(e => e.Text));

    /// The Mac app shows who set the actions up; a change here makes them the operator's.
    public void ByOperator() { if (Extra?.ContainsKey("cuesBy") == true) Extra["cuesBy"] = JsonSerializer.SerializeToElement("you"); }

    /// The slide as one block of words in the theme's own box, for lower thirds.
    [JsonIgnore] public Slide Flattened
    {
        get
        {
            var words = string.Join("\n", Elements.Where(e => e.Kind == "text" && e.Text.Trim() != "").Select(e => e.Text));
            return new() { Id = Id, Label = Label, Elements = words == "" ? [] : [new() { Text = words }] };
        }
    }
    public static Slide Of(string text, string label = "") => new() { Label = label, Elements = [new() { Text = text }] };
}

public class SlideGroup : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public RGBA Color { get; set; } = RGBA.Grey;
    public List<Slide> Slides { get; set; } = [];

    static readonly (string, string)[] Colors = [
        ("verse", "#7D93AB"), ("chorus", "#B68E8C"), ("pre", "#BBA67F"), ("bridge", "#9D90B3"), ("tag", "#88A59B"),
        ("intro", "#7E868F"), ("outro", "#7E868F"), ("ending", "#7E868F"), ("interlude", "#8CA7B5"), ("instrumental", "#8CA7B5"),
        ("vamp", "#AA8FA2"), ("title", "#A9C6D8"), ("scripture", "#91A98C"), ("point", "#B7AA84")];
    public static RGBA DefaultColor(string name)
    {
        var n = name.ToLowerInvariant();
        foreach (var (k, hex) in Colors) if (n.StartsWith(k)) return RGBA.Hex(hex)!;
        return RGBA.Hex("#8B939C")!;
    }
    public static SlideGroup Of(string name, string colorOf, params Slide[] slides) => new() { Name = name, Color = DefaultColor(colorOf), Slides = [.. slides] };
}

public class Arrangement : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<Guid> GroupIDs { get; set; } = [];
}

public class CCLIInfo : Rec
{
    public string SongNumber { get; set; } = "";
    public string Author { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string CopyrightYear { get; set; } = "";
}

/// One slide in play order, with where it came from.
public record PlaySlide(int Index, int GroupIndex, int SlideIndex, SlideGroup Group, Slide Slide);

public class Presentation : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Untitled";
    public string Kind { get; set; } = "song";
    public List<SlideGroup> Groups { get; set; } = [];
    public List<Arrangement> Arrangements { get; set; } = [];
    public Guid? ArrangementID { get; set; }
    public Guid? ThemeID { get; set; }
    public CCLIInfo Ccli { get; set; } = new();
    public bool Loops { get; set; }
    public DateTime Modified { get; set; } = DateTime.Now;
    public Guid? StreamThemeID { get; set; }
    public Transition? SlideTransition { get; set; }
    public Transition? MediaTransition { get; set; }
    public SwiftEnum? Build { get; set; }               // the words' animation on every slide

    /// Slides in play order: the chosen arrangement, or the groups as written.
    public List<PlaySlide> Ordered()
    {
        var arr = Arrangements.FirstOrDefault(a => a.Id == ArrangementID);
        var order = arr == null ? Groups : arr.GroupIDs.Select(id => Groups.FirstOrDefault(g => g.Id == id)).OfType<SlideGroup>().ToList();
        var o = new List<PlaySlide>();
        for (int g = 0; g < order.Count; g++)
            for (int s = 0; s < order[g].Slides.Count; s++) o.Add(new(o.Count, g, s, order[g], order[g].Slides[s]));
        return o;
    }
}

public class Theme : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Theme";
    public TextStyle Text { get; set; } = new();
    public Box TextBox { get; set; } = Box.Safe;
    public Theme With(TextAnimation? a) { var t = (Theme)MemberwiseClone(); t.Text = Text.Clone(); t.Text.Animation = a; return t; }
    public RGBA Background { get; set; } = RGBA.Black;
    public MediaRef? Media { get; set; }
}

public class PlaylistItem : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public SwiftEnum Kind { get; set; } = SwiftEnum.Of("header", "");      // presentation, header, media, placeholder
    public Guid? ArrangementID { get; set; }
    public RGBA? Color { get; set; }
    [JsonIgnore] public Guid? PresentationID => Kind.Case == "presentation" ? Kind.Id() : null;
}

public class Playlist : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public DateTime? Date { get; set; }
    public List<PlaylistItem> Items { get; set; } = [];
}

public class ScreenConfig : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Role { get; set; } = "audience";
    public SwiftEnum Output { get; set; } = SwiftEnum.Of("none");
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public Guid? StageLayoutID { get; set; }
    public bool Enabled { get; set; } = true;
    public Transition? SlideTransition { get; set; }
    public Transition? MediaTransition { get; set; }
}

public class ScreenLook : Rec
{
    public static readonly string[] AllLayers = ["media", "slide", "announcements", "props", "messages"];
    public List<string> Layers { get; set; } = [.. AllLayers];
    public Guid? ThemeID { get; set; }
    public Guid? StageLayoutID { get; set; }
    public Guid? LowerThirdID { get; set; }
    public bool SongsWordsOnly { get; set; }
}

public class Look : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public Dictionary<Guid, ScreenLook> Screens { get; set; } = [];
    public ScreenLook For(Guid screen) => Screens.GetValueOrDefault(screen) ?? new();
}

public class StageItem : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Kind { get; set; } = "clock";
    public Box Box { get; set; } = new(100, 100, 600, 140);
    public double Size { get; set; } = 60;
    public RGBA Color { get; set; } = RGBA.White;
    public Guid? TimerID { get; set; }
    public string? Font { get; set; }
    public int? Weight { get; set; }
    public string? HAlign { get; set; }
    public string? VAlign { get; set; }
    public bool? Uppercase { get; set; }
    public RGBA? Fill { get; set; }
    public double? CornerRadius { get; set; }
    public RGBA? BorderColor { get; set; }
    public double? BorderWidth { get; set; }
    public double? Padding { get; set; }
    public bool? ShowLabel { get; set; }
    public RGBA? LabelColor { get; set; }
    public RGBA? OverrunColor { get; set; }
    public string? Prefix { get; set; }
    public string? ClockFormat { get; set; }
}

public class StageLayout : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public RGBA Background { get; set; } = RGBA.Black;
    public List<StageItem> Items { get; set; } = [];
}

public class Prop : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<SlideElement> Elements { get; set; } = [];
    public double? AutoClear { get; set; }
}

public class MessageDef : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Template { get; set; } = "";
    public TextStyle Style { get; set; } = new();
    public Box Box { get; set; } = new(0, 960, 1920, 120);
    public RGBA Fill { get; set; } = new(0, 0, 0, 0.75);

    /// The {fields} the operator fills in, with what each starts with: {Message=Owner of a }.
    public List<(string Name, string Start)> Fields()
    {
        var o = new List<(string, string)>();
        foreach (System.Text.RegularExpressions.Match m in Tokens.Pattern.Matches(Template))
        {
            var (n, s) = Split(m.Groups[1].Value);
            if (!Tokens.IsLive(n) && !o.Any(x => x.Item1 == n)) o.Add((n, s));
        }
        return o;
    }
    static (string, string) Split(string raw)
    {
        int eq = raw.IndexOf('=');
        return eq < 0 ? (raw, "") : (raw[..eq].Trim(), raw[(eq + 1)..]);
    }
    public string Render(IReadOnlyDictionary<string, string> values) => Tokens.Pattern.Replace(Template, m =>
    {
        var (n, s) = Split(m.Groups[1].Value);
        return values.TryGetValue(n, out var v) ? v : Tokens.IsLive(n) ? m.Value : s;
    });
}

public class TimerCue : Rec
{
    public double At { get; set; }
    public List<SwiftEnum> Actions { get; set; } = [];
}

public class ServiceTime : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Weekday { get; set; } = 1;               // 1 Sunday to 7 Saturday
    public int Hour { get; set; } = 10;
    public int Minute { get; set; } = 30;

    /// The next service, or the one that started in the last 20 minutes, so a late countdown still counts to it.
    public static DateTime? Next(DateTime now, IEnumerable<ServiceTime> times)
    {
        var from = now.AddMinutes(-20);
        return times.Select(t =>
        {
            var d = from.Date.AddDays((t.Weekday - 1 - (int)from.DayOfWeek + 7) % 7).AddHours(t.Hour).AddMinutes(t.Minute);
            return (DateTime?)(d < from ? d.AddDays(7) : d);
        }).Min();
    }
}

public class TimerDef : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "countdown";     // countdown, countdownToTime, elapsed, toNextService
    public double Duration { get; set; } = 300;
    public DateTime Target { get; set; } = DateTime.Now;
    public bool AllowsOverrun { get; set; } = true;
    public List<TimerCue> Cues { get; set; } = [];
}

public class Macro : Rec
{
    /// The Mac app shows who set the steps up; a change here makes them the operator's.
    public void ByOperator() { if (Extra?.ContainsKey("stepsBy") == true) Extra["stepsBy"] = JsonSerializer.SerializeToElement("you"); }

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public RGBA Color { get; set; } = RGBA.Refresh;
    public List<SwiftEnum> Actions { get; set; } = [];
    public bool Moment { get; set; }
}

/// Everything but the presentations, which live one file each.
/// Control from outside the app. Off in a new library. Who may connect is kept by NetAccess, never here.
public class ControlSettings : Rec
{
    public bool HttpEnabled { get; set; }
    public int HttpPort { get; set; } = 57133;
    /// Plain text commands.
    public bool TcpEnabled { get; set; }
    public int TcpPort { get; set; } = 57130;
    public bool UdpEnabled { get; set; }
    public int UdpPort { get; set; } = 57131;
    public bool OscEnabled { get; set; }
    public int OscPort { get; set; } = 57132;
    /// Put up the slide ProPresenter has up.
    public bool ProPresenterFollow { get; set; }
    /// Its address and port on another computer; empty is this PC.
    public string ProPresenterFollowAddress { get; set; } = "";
}

/// What Show mode does with each part of the window, where it differs from the standard.
public class ShowProfile : Rec
{
    public Dictionary<string, string> States { get; set; } = [];
}

/// Music played as a set, one track after another.
public class AudioPlaylist : Rec
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Music";
    public List<MediaRef> Tracks { get; set; } = [];
    public bool Shuffle { get; set; }
    public bool Loop { get; set; } = true;
    public double Crossfade { get; set; } = 3;          // seconds each track overlaps the next
}

public class ShowConfig : Rec
{
    public ControlSettings Control { get; set; } = new();
    public List<Theme> Themes { get; set; } = [];
    public List<Playlist> Playlists { get; set; } = [];
    public List<ScreenConfig> Screens { get; set; } = [];
    public List<Look> Looks { get; set; } = [];
    public Guid? LookID { get; set; }
    public List<StageLayout> StageLayouts { get; set; } = [];
    public List<Prop> Props { get; set; } = [];
    public List<MessageDef> Messages { get; set; } = [];
    public List<TimerDef> Timers { get; set; } = [];
    public List<Macro> Macros { get; set; } = [];
    public List<MediaRef> Media { get; set; } = [];
    public List<AudioPlaylist> AudioPlaylists { get; set; } = [];
    public MediaRef? Logo { get; set; }
    public ShowProfile? ShowProfile { get; set; }
    public Transition SlideTransition { get; set; } = new("dissolve", 0.4);
    public Transition MediaTransition { get; set; } = new("dissolve", 0.6);
    public Dictionary<string, Guid>? TypeThemes { get; set; }
    public List<ServiceTime> ServiceTimes { get; set; } = [];
    public List<LowerThird> LowerThirds { get; set; } = [];
}
