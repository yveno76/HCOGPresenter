using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace CueScreens;

/// Fields of a protobuf file by number. Anything missing or damaged reads as null or empty.
public class Pb
{
    readonly List<(int Number, object Value)> fields = [];          // ulong, double or byte[]

    public Pb(byte[] b)
    {
        int i = 0;
        ulong? Varint()
        {
            ulong r = 0;
            for (int shift = 0; i < b.Length && shift <= 63; shift += 7)
            {
                byte c = b[i++];
                r |= (ulong)(c & 0x7f) << shift;
                if (c < 0x80) return r;
            }
            return null;
        }
        while (i < b.Length && Varint() is { } key && key >> 3 is > 0 and <= int.MaxValue and var n)
        {
            object? v = null;
            switch (key & 7)
            {
                case 0: v = Varint(); break;
                case 1 when i + 8 <= b.Length: v = BitConverter.ToDouble(b, i); i += 8; break;
                case 2 when Varint() is { } size && size <= (ulong)(b.Length - i): v = b[i..(i + (int)size)]; i += (int)size; break;
                case 5 when i + 4 <= b.Length: v = (double)BitConverter.ToSingle(b, i); i += 4; break;
            }
            if (v == null) return;
            fields.Add(((int)n, v));
        }
    }

    object? First(int n) => fields.FirstOrDefault(f => f.Number == n).Value;
    public bool Has(int n) => fields.Any(f => f.Number == n);
    public byte[]? Bytes(int n) => First(n) as byte[];
    public string? Str(int n) => Bytes(n) is { } b ? Encoding.UTF8.GetString(b) : null;
    public Pb? Msg(int n) => Bytes(n) is { } b ? new(b) : null;
    public List<Pb> Msgs(int n) => fields.Where(f => f.Number == n).Select(f => f.Value).OfType<byte[]>().Select(b => new Pb(b)).ToList();
    public long Int(int n) => First(n) is ulong v ? (long)v : 0;
    public double Num(int n) => First(n) switch { double d when double.IsFinite(d) => d, ulong v => v, _ => 0 };
}

/// Reads presentations and playlists a church saved from ProPresenter. The files are only read, never changed.
/// The field numbers are those documented in Sources/CueScreens/Import/ProPresenterImport.swift, and these, read from a
/// church's own ProPresenter folder:
///
///     Base slide     4 draws its background color, 5 background color
///     Graphics       9 fill {1 color, 3 media {2 url}, 4 on}
///     Theme          (Themes/<name>/Theme) 3 template slides {1 base slide, 2 name}
public static class ProPresenter
{
    public static readonly string[] Extensions = [".pro", ".pro6"];
    static string? Some(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// Where ProPresenter keeps its documents on a PC unless it was told otherwise.
    public static string? Workspace
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ProPresenter");
            return Directory.Exists(Path.Combine(d, "Libraries")) ? d : null;
        }
    }

    /// Pictures and themes brought from a copy of a ProPresenter folder, such as the one a service planner keeps. A path
    /// in a file that came from another computer is looked for here too.
    public static string Kept => Path.GetFullPath(Path.Combine(Store.Shared.MediaDir, "ProPresenter"));

    /// ProPresenter may have the file open, so it is shared.
    static byte[] Bytes(string file)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var m = new MemoryStream();
        f.CopyTo(m);
        return m.ToArray();
    }

    /// Throws FormatException, with a reason to show, when it isn't a presentation.
    public static Presentation Read(string file)
    {
        var data = Bytes(file);
        var p = Path.GetExtension(file).Equals(".pro6", StringComparison.OrdinalIgnoreCase) ? Version6(data) : Version7(data, file);
        if (p.Groups.Count == 0) throw new FormatException("there are no slides in it");
        p.Name = CleanTitle(Path.GetFileNameWithoutExtension(file));
        p.Kind = Kind(p, file);
        return p;
    }

    static Presentation Version7(byte[] data, string file)
    {
        if (data.AsSpan().StartsWith("<"u8)) throw new FormatException("it is an older ProPresenter file");
        var m = new Pb(data);
        if (!m.Has(13) && !m.Has(12) && !(m.Has(2) && m.Has(3))) throw new FormatException("it is not a ProPresenter presentation");
        var ids = new Dictionary<string, Guid>();
        Guid Id(string key) => ids.TryGetValue(key, out var g) ? g : ids[key] = Guid.TryParse(key, out g) ? g : Guid.NewGuid();

        var p = new Presentation();
        if (m.Msg(14) is { } c)
            p.Ccli = new()
            {
                Author = Some(c.Str(1)) ?? Some(c.Str(2)) ?? "", Publisher = c.Str(4) ?? "",
                CopyrightYear = c.Int(5) > 0 ? c.Int(5).ToString(CultureInfo.InvariantCulture) : "", SongNumber = c.Int(6) > 0 ? c.Int(6).ToString(CultureInfo.InvariantCulture) : "",
            };

        var cues = new Dictionary<string, Slide>();
        foreach (var (cue, i) in m.Msgs(13).Select((x, i) => (x, i))) { var key = cue.Msg(1)?.Str(1) ?? $"cue-{i}"; cues.TryAdd(key, Cue(cue, Id(key), file)); }
        var used = new HashSet<string>();
        foreach (var (g, i) in m.Msgs(12).Select((x, i) => (x, i)))
        {
            var info = g.Msg(1);
            var name = Some(info?.Str(2)) ?? $"Group {i + 1}";
            var group = new SlideGroup { Id = Id(info?.Msg(1)?.Str(1) ?? $"group-{i}"), Name = name, Color = Color(info?.Msg(3)) ?? SlideGroup.DefaultColor(name) };
            foreach (var k in g.Msgs(2).Select(r => r.Str(1)).OfType<string>())
            {
                if (!cues.TryGetValue(k, out var s)) continue;
                if (!used.Add(k)) { s = Json.Copy(s); s.Id = Guid.NewGuid(); }          // the same slide twice
                group.Slides.Add(s);
            }
            p.Groups.Add(group);
        }
        // Slides no group holds still come across.
        var loose = cues.Where(x => !used.Contains(x.Key)).Select(x => x.Value).ToArray();
        if (loose.Length > 0) p.Groups.Add(SlideGroup.Of(p.Groups.Count == 0 ? "Slides" : "Other Slides", "", loose));

        foreach (var (a, i) in m.Msgs(11).Select((x, i) => (x, i)))
            p.Arrangements.Add(new()
            {
                Id = Id(a.Msg(1)?.Str(1) ?? $"arrangement-{i}"), Name = Some(a.Str(2)) ?? $"Arrangement {i + 1}",
                GroupIDs = a.Msgs(3).Select(r => r.Str(1)).OfType<string>().Where(ids.ContainsKey).Select(k => ids[k]).Where(id => p.Groups.Any(g => g.Id == id)).ToList(),
            });
        // Some song files carry an arrangement but choose none: that order is the one sung.
        p.ArrangementID = p.Arrangements.FirstOrDefault(a => m.Msg(10)?.Str(1) is { } sel && ids.GetValueOrDefault(sel) == a.Id)?.Id
            ?? p.Arrangements.FirstOrDefault(a => a.GroupIDs.Count > 0)?.Id;
        return p;
    }

    static Slide Cue(Pb c, Guid id, string file)
    {
        var s = new Slide { Id = id, Enabled = c.Int(12) != 0 };                        // false is left out of the file
        foreach (var a in c.Msgs(10))
        {
            if (a.Msg(23) is { } slide)
            {
                if (s.Label == "") s.Label = a.Msg(3)?.Str(2)?.Trim() ?? "";
                if (slide.Msg(2) is not { } ps) continue;
                (s.Elements, s.Chords) = Words(ps.Msg(1), file);
                if (ps.Msg(1) is { } bs && bs.Int(4) != 0 && Color(bs.Msg(5)) is { A: > 0 } bg) s.Background = bg;
                if (ps.Msg(2)?.Bytes(1) is { } notes) s.Notes = new Rtf(notes).Text;
            }
            else if (a.Int(9) == 2 || a.Has(20)) s.Media ??= Media(a.Msg(20)?.Msg(5)?.Msg(2), file);
        }
        if (s.Label == "" && s.Elements.Count == 0) s.Label = c.Str(2)?.Trim() ?? "";
        return s;
    }

    /// What a slide shows: its words, with the pictures and colored boxes behind or around them.
    static (List<SlideElement>, string? Chords) Words(Pb? slide, string file)
    {
        if (slide == null) return ([], null);
        double Or(double? v, double other) => v is > 0 ? v.Value : other;
        double w = Or(slide.Msg(6)?.Num(1), Draw.W), h = Or(slide.Msg(6)?.Num(2), Draw.H), sx = Draw.W / w, sy = Draw.H / h;
        var found = new List<SlideElement>();
        var chords = new List<string>();
        int pictures = 0;
        foreach (var g in slide.Msgs(1).Select(e => e.Msg(1)).OfType<Pb>())
        {
            var b = g.Msg(3);
            var box = new Box((b?.Msg(1)?.Num(1) ?? 0) * sx, (b?.Msg(1)?.Num(2) ?? 0) * sy, Or(b?.Msg(2)?.Num(1), w) * sx, Or(b?.Msg(2)?.Num(2), h) * sy);
            if (g.Msg(9) is { } fill && fill.Int(4) != 0)
            {
                if (fill.Msg(3)?.Msg(2) is { } url && Picture(url, file) is { } path) { found.Add(new() { Kind = "image", ImagePath = path, Box = box, Name = Some(g.Str(2)) ?? "" }); pictures++; }
                else if (Color(fill.Msg(1)) is { A: > 0 } color) { found.Add(new() { Kind = "shape", Fill = color, Box = box, Name = Some(g.Str(2)) ?? "" }); pictures++; }
            }
            if (g.Msg(13) is not { } t || t.Bytes(5) is not { } data) continue;
            var rtf = new Rtf(data);
            if (rtf.Text is not ({ Length: > 0 } and var text)) continue;
            var look = t.Msg(3);
            if (rtf.Style(Math.Min(sx, sy)) is { } st)
            {
                // The font's family, by name, whether or not this PC has it.
                var font = look?.Msg(1);
                st.Font = Some(font?.Str(9)) ?? st.Font;
                if (st.Weight == 400 && font?.Str(1) is { } full) st.Weight = Rtf.Weight(full);
                st.VAlign = t.Int(6) switch { 0 => "top", 2 => "bottom", _ => "middle" };
            }
            else st = null;
            found.Add(new() { Text = text, Style = st, Box = box });

            // Chords are kept by their place in the words.
            var marks = (look?.Msgs(13) ?? []).Select(x => (At: (int)Math.Clamp(x.Msg(1)?.Int(1) ?? 0, 0, rtf.Raw.Length), Chord: Some(x.Str(7)))).Where(x => x.Chord != null).OrderByDescending(x => x.At).ToList();
            if (marks.Count == 0) continue;
            var line = rtf.Raw;
            foreach (var (at, chord) in marks) line = line.Insert(at, $"[{chord}]");
            chords.Add(Rtf.Clean(line));
        }
        if (found.Count == 1 && pictures == 0) found = [new() { Text = found[0].Text }]; // one block of words follows the theme
        return (found, chords.Count == 0 ? null : string.Join("\n", chords));
    }

    static RGBA? Color(Pb? c)
    {
        if (c == null || !Enumerable.Range(1, 4).Any(c.Has)) return null;
        double N(int n) => Math.Clamp(c.Num(n), 0, 1);
        return new(N(1), N(2), N(3), N(4) == 0 ? 1 : N(4));
    }

    /// The file a slide plays, here or where it would be on this PC when the presentation came from another computer.
    static MediaRef? Media(Pb? url, string file) => url == null ? null : Tries(url, file).Where(IsHere).Select(MediaRef.From).FirstOrDefault(m => m != null);

    /// A picture in a slide. One not on this PC yet keeps the place a copy of the old Media folder brings it to, so it
    /// appears once the planner's copy has it.
    static string? Picture(Pb url, string file)
    {
        static bool IsPicture(string p) => MediaRef.From(p) is { Kind: "image" };
        if (Tries(url, file).Where(IsHere).FirstOrDefault(IsPicture) is { } here) return here;
        if (Some(url.Msg(4)?.Str(2))?.TrimStart('/', '\\') is not { } rel || !IsPicture(rel)) return null;
        var later = Path.GetFullPath(Path.Combine(Kept, rel));
        return later.StartsWith(Kept + "\\", StringComparison.OrdinalIgnoreCase) ? later : null;
    }

    static List<string> Tries(Pb url, string file)
    {
        var tries = new List<string>();
        if (Some(url.Str(1)) is { } abs)
        {
            var path = LocalPath(abs);
            tries.Add(path);
            var parts = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            int users = Array.FindIndex(parts, x => x.Equals("Users", StringComparison.OrdinalIgnoreCase));
            if (users >= 0 && parts.Length > users + 2) tries.Add(Path.Combine([Home, .. parts[(users + 2)..]]));
        }
        if (Some(url.Msg(4)?.Str(2)) is { } rel)
        {
            rel = rel.TrimStart('/', '\\').Replace('/', '\\');
            for (var d = Path.GetDirectoryName(file); d != null; d = Path.GetDirectoryName(d))
                if (Path.GetFileName(d) == "Libraries") { tries.Add(Path.Combine(Path.GetDirectoryName(d)!, rel)); break; }
            // A theme's pictures are beside it.
            if (Path.GetDirectoryName(file) is { } here) tries.Add(Path.Combine(here, rel));
            tries.Add(Path.Combine(Kept, rel));
            if (Workspace is { } ws) tries.Add(Path.Combine(ws, rel));
            tries.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ProPresenter", rel));
            foreach (var sub in new[] { "", "Documents", "Videos", "Pictures", "Music", "Desktop", "Downloads" }) tries.Add(Path.Combine(Home, sub, rel));
        }
        return tries.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Themes

    /// A theme folder's template slides, each as a theme of its own: the look of its largest words, and its color or
    /// a picture that fills the screen behind them.
    public static List<Theme> Themes(string file, string name)
    {
        var m = new Pb(Bytes(file));
        var o = new List<Theme>();
        var slides = m.Msgs(3);
        foreach (var (t, i) in slides.Select((x, i) => (x, i)))
        {
            if (t.Msg(1) is not { } slide) continue;
            double Or(double? v, double other) => v is > 0 ? v.Value : other;
            double w = Or(slide.Msg(6)?.Num(1), Draw.W), h = Or(slide.Msg(6)?.Num(2), Draw.H), sx = Draw.W / w, sy = Draw.H / h;
            Box BoxOf(Pb g) { var b = g.Msg(3); return new((b?.Msg(1)?.Num(1) ?? 0) * sx, (b?.Msg(1)?.Num(2) ?? 0) * sy, Or(b?.Msg(2)?.Num(1), w) * sx, Or(b?.Msg(2)?.Num(2), h) * sy); }
            var elements = slide.Msgs(1).Select(e => e.Msg(1)).OfType<Pb>().ToList();
            // Every box can hold words, a picture's too: the largest one with words in it, else the largest that isn't a picture.
            var texts = elements.Where(g => g.Msg(13) != null && !(g.Msg(9) is { } f && f.Int(4) != 0 && f.Has(3))).OrderByDescending(g => BoxOf(g).W * BoxOf(g).H).ToList();
            var words = texts.FirstOrDefault(g => g.Msg(13)!.Bytes(5) is { } b && new Rtf(b).Text.Trim() != "") ?? texts.FirstOrDefault();
            var picture = elements.Where(g => g.Msg(9) is { } f && f.Int(4) != 0 && BoxOf(g).W * BoxOf(g).H >= Draw.W * Draw.H * 0.9)
                .Select(g => g.Msg(9)!.Msg(3)?.Msg(2) is { } url ? Media(url, file) : null).FirstOrDefault(x => x is { Kind: "image" or "video" });
            if (words == null && picture == null) continue;
            var theme = new Theme
            {
                Name = slides.Count == 1 ? name : $"{name} · {Some(t.Str(2)) ?? (i + 1).ToString(CultureInfo.InvariantCulture)}",
                Background = slide.Int(4) != 0 && Color(slide.Msg(5)) is { A: > 0 } bg ? new RGBA(bg.R, bg.G, bg.B) : RGBA.Black,
                Media = picture,
            };
            if (words != null)
            {
                theme.TextBox = BoxOf(words);
                var text = words.Msg(13)!;
                var font = text.Msg(3)?.Msg(1);
                var st = text.Bytes(5) is { } rtf ? new Rtf(rtf).Style(Math.Min(sx, sy)) : null;
                st ??= new TextStyle { Size = Or(font?.Num(2), 60) * Math.Min(sx, sy), Color = Color(text.Msg(3)?.Msg(3)) ?? RGBA.White };
                st.Font = Some(font?.Str(9)) ?? st.Font;
                if (font?.Str(1) is { } full) st.Weight = Rtf.Weight(full);
                st.VAlign = text.Int(6) switch { 0 => "top", 2 => "bottom", _ => "middle" };
                theme.Text = st;
            }
            o.Add(theme);
        }
        return o;
    }
    /// Only files on this PC's own drives: a path in someone's file must never reach out to another computer.
    static bool IsHere(string path) => path.Length > 2 && path[1] == ':' && !path.StartsWith(@"\\") && File.Exists(path);
    static string LocalPath(string s)
    {
        if (!s.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return Uri.UnescapeDataString(s);
        s = Uri.UnescapeDataString(s[5..]).TrimStart('/');
        return s.Length > 1 && s[1] == ':' ? s.Replace('/', '\\') : "/" + s;
    }

    // ProPresenter 6: XML

    static Presentation Version6(byte[] data)
    {
        XElement root;
        try { root = XDocument.Load(new MemoryStream(data)).Root!; }
        catch (XmlException) { throw new FormatException("it is damaged"); }
        string A(XElement e, string n) => (string?)e.Attribute(n) ?? "";
        IEnumerable<string> Strings(XElement e, string name) => e.Descendants("NSString").Where(s => A(s, "rvXMLIvarName") == name).Select(s => s.Value.Trim());
        byte[] Decode(string s) { try { return Convert.FromBase64String(s); } catch (FormatException) { return []; } }

        var p = new Presentation { Ccli = new() { SongNumber = A(root, "CCLISongNumber"), Author = A(root, "CCLIAuthor"), Publisher = A(root, "CCLIPublisher"), CopyrightYear = A(root, "CCLICopyrightYear") } };
        var ids = new Dictionary<string, Guid>();
        Slide Read(XElement e)
        {
            var words = e.Descendants("RVTextElement").Select(t => Strings(t, "RTFData").FirstOrDefault() is { } rtf ? new Rtf(Decode(rtf)).Text
                : Rtf.Clean(Encoding.UTF8.GetString(Decode(Strings(t, "PlainText").FirstOrDefault() ?? ""))));
            // The empty box's prompt isn't words.
            var s = Slide.Of(string.Join("\n", words.Where(w => w != "" && w != "Double-click to edit")), A(e, "label"));
            s.Notes = A(e, "notes"); s.Enabled = A(e, "enabled") != "false";
            return s;
        }
        foreach (var g in root.Descendants("RVSlideGrouping"))
        {
            var name = Some(A(g, "name")) ?? $"Group {p.Groups.Count + 1}";
            var c = A(g, "color").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, 0, 1) : 0).ToArray();
            var group = SlideGroup.Of(name, name, [.. g.Descendants("RVDisplaySlide").Select(Read)]);
            if (c.Length >= 3 && (c.Length == 3 || c[3] > 0)) group.Color = new(c[0], c[1], c[2]);
            ids.TryAdd(A(g, "uuid"), group.Id);
            p.Groups.Add(group);
        }
        if (p.Groups.Count == 0 && root.Descendants("RVDisplaySlide").Select(Read).ToArray() is { Length: > 0 } all) p.Groups.Add(SlideGroup.Of("Slides", "", all));
        foreach (var a in root.Descendants("RVSongArrangement"))
        {
            var order = a.Descendants("array").Where(x => A(x, "rvXMLIvarName") == "groupIDs").SelectMany(x => x.Descendants("NSString")).Select(x => x.Value.Trim()).Where(ids.ContainsKey).Select(k => ids[k]).ToList();
            if (order.Count == 0) continue;
            var arr = new Arrangement { Name = Some(A(a, "name")) ?? "Arrangement", GroupIDs = order };
            p.Arrangements.Add(arr);
            if (A(a, "uuid") != "" && A(a, "uuid") == A(root, "selectedArrangementID")) p.ArrangementID = arr.Id;
        }
        return p;
    }

    // What it is

    /// The library folder it came from says the most, then its name, then what is in it.
    static string Kind(Presentation p, string file)
    {
        string name = p.Name.ToLowerInvariant(), folder = (Path.GetFileName(Path.GetDirectoryName(file)) ?? "").ToLowerInvariant();
        bool Any(string s, params string[] words) => words.Any(s.Contains);
        if (Any(name, "announcement") || Any(folder, "announcement")) return "announcement";
        if (p.Ccli.SongNumber != "" || p.Ccli.Author != "") return "song";
        bool sung = p.Groups.Any(g => LyricParser.SectionName(g.Name) != null
            || new[] { "verse", "chorus", "prechorus", "bridge", "refrain", "tag", "vamp", "interlude", "turnaround" }.Any(g.Name.ToLowerInvariant().Replace(" ", "").Replace("-", "").StartsWith));
        if (Any(folder, "song", "worship")) return sung || p.Groups.Count > 1 ? "song" : "other";
        if (Any(folder, "message", "sermon")) return "message";
        if (Any(name, "loop", "countdown", "bumper", "video", "walk-in", "walk in", "walk-out", "walk out", "closing", "offering", "welcome", "lobby", "pre-service", "post-service", "intro", "outro")
            || Any(folder, "service elements", "pre-service", "post-service", "lobby", "videos", "media", "elements")) return sung ? "song" : "other";
        return sung ? "song" : Any(name, "scripture", "reading") ? "scripture" : "message";
    }

    /// Long names are cut inside a bracket ("Song (Live) [feat"): a bracket left open, and what follows it, is dropped.
    public static string CleanTitle(string s)
    {
        s = s.Trim();
        foreach (var (open, close) in new[] { ('[', ']'), ('(', ')') })
            if (s.LastIndexOf(open) is > 0 and var i && s.IndexOf(close, i) < 0 && s[..i].Trim() is { Length: > 0 } cut) s = cut;
        return s;
    }

    // Playlists

    public record Item(string Kind, string Name, RGBA? Color = null, string? File = null);

    /// The playlists of a workspace, with each presentation's file where it is here. An item of a kind not read has no kind.
    public static List<(string Name, List<Item> Items)> Playlists(string workspace)
    {
        var o = new List<(string, List<Item>)>();
        var file = Path.Combine(workspace, "Playlists", "Library");
        if (!File.Exists(file)) return o;
        Item Read(Pb m)
        {
            var name = m.Str(2) ?? "";
            if (m.Msg(3) is { } h) return new("header", name, Color(h.Msg(1)));
            if (m.Msg(4)?.Msg(1) is { } at)
            {
                var rel = Some(at.Msg(4)?.Str(2))?.TrimStart('/', '\\');
                var tries = new[] { rel == null ? "" : Path.Combine(workspace, rel), LocalPath(at.Str(1) ?? "") };
                return new("presentation", name, null, tries.FirstOrDefault(IsHere));
            }
            return new(m.Has(8) ? "placeholder" : "", name);
        }
        void Walk(Pb node, int depth)
        {
            if (node.Msg(13) is { } items) o.Add((Some(node.Str(2)) ?? "Playlist", items.Msgs(1).Select(Read).ToList()));
            if (depth < 50) foreach (var child in node.Msg(12)?.Msgs(1) ?? []) Walk(child, depth + 1);
        }
        if (new Pb(Bytes(file)).Msg(3) is { } library) Walk(library, 0);
        return o;
    }
}

/// Brings files into the library. A presentation or playlist whose name is already here is left alone, so importing twice adds nothing.
public static class Importer
{
    public class Result
    {
        public List<string> Added = [], Playlists = [], Themes = [], Skipped = [], Problems = [];
        public string Summary => $"Added {Added.Count} {(Added.Count == 1 ? "presentation" : "presentations")}{(Playlists.Count > 0 ? $", {Playlists.Count} {(Playlists.Count == 1 ? "service" : "services")}" : "")}{(Themes.Count > 0 ? $", {Themes.Count} {(Themes.Count == 1 ? "theme" : "themes")}" : "")}. "
            + $"{Skipped.Count} already here. {Problems.Count} {(Problems.Count == 1 ? "problem" : "problems")}.";
    }

    public static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException or FormatException;

    /// Files, folders of them, or a whole ProPresenter folder with its playlists.
    public static async Task<Result> Run(IEnumerable<string> paths)
    {
        var r = new Result();
        var (read, lists, themes) = await Task.Run(() =>
        {
            var files = new List<string>();
            var lists = new List<(string, List<ProPresenter.Item>)>();
            var themes = new List<Theme>();
            foreach (var p in paths)
            {
                if (!Directory.Exists(p)) { files.Add(p); continue; }
                files.AddRange(Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    .Where(f => ProPresenter.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())).Order());
                // An old copy may be inside another folder, such as a backup drive's.
                var spaces = Directory.EnumerateDirectories(p, "Playlists", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).Select(d => Path.GetDirectoryName(d)!).Order();
                try { foreach (var s in spaces) lists.AddRange(ProPresenter.Playlists(s)); }
                catch (Exception e) when (IsFileError(e)) { r.Problems.Add($"Playlists: {e.Message}"); }
                // Themes/<name>/Theme, a theme in a folder of themes, or the Themes folder itself
                var top = Path.GetFileName(Path.TrimEndingDirectorySeparator(p)).Equals("Themes", StringComparison.OrdinalIgnoreCase) ? [p]
                    : Directory.EnumerateDirectories(p, "Themes", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).Order().ToList();
                foreach (var dir in top)
                    foreach (var t in Directory.EnumerateFiles(dir, "Theme", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).Order())
                        try { themes.AddRange(ProPresenter.Themes(t, Path.GetRelativePath(dir, Path.GetDirectoryName(t)!).Replace('\\', '/').Replace("/", " · "))); }
                        catch (Exception e) when (IsFileError(e)) { r.Problems.Add($"Theme {Path.GetFileName(Path.GetDirectoryName(t))}: {e.Message}"); }
            }
            // A playlist can hold presentations kept outside the folder.
            files.AddRange(lists.SelectMany(l => l.Item2).Select(i => i.File).OfType<string>());
            var read = new List<(string File, Presentation P)>();
            foreach (var f in files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!ProPresenter.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())) { r.Problems.Add($"{Path.GetFileName(f)}: this kind of file can't be imported yet"); continue; }
                try { read.Add((f, ProPresenter.Read(f))); }
                catch (Exception e) when (IsFileError(e)) { r.Problems.Add($"{Path.GetFileName(f)}: {e.Message}"); }
            }
            return (read, lists, themes);
        });

        var lib = Store.Shared;
        var names = new Dictionary<string, Presentation>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var p in lib.Presentations) names.TryAdd(p.Name, p);
        var byFile = new Dictionary<string, Presentation>(StringComparer.OrdinalIgnoreCase);
        var add = new List<Presentation>();
        foreach (var (f, p) in read)
        {
            if (names.TryGetValue(p.Name, out var here)) { byFile[f] = here; r.Skipped.Add(p.Name); continue; }
            p.Id = Guid.NewGuid();
            names[p.Name] = byFile[f] = p;
            add.Add(p);
            r.Added.Add(p.Name);
        }

        var made = new List<Playlist>();
        foreach (var (name, items) in lists)
        {
            if (lib.Show.Playlists.Any(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) { r.Skipped.Add(name); continue; }
            var pl = new Playlist { Name = name };
            foreach (var i in items)
            {
                if (i.Kind == "") { r.Problems.Add($"{name}: \"{i.Name}\" is a kind of item that can't be imported yet"); continue; }
                if (i.Kind != "presentation") { pl.Items.Add(new() { Kind = SwiftEnum.Of(i.Kind, i.Name), Color = i.Color }); continue; }
                var p = i.File != null ? byFile.GetValueOrDefault(Path.GetFullPath(i.File)) : null;
                if ((p ?? names.GetValueOrDefault(i.Name)) is { } found) pl.Items.Add(new() { Kind = SwiftEnum.Of("presentation", found.Id) });
                else r.Problems.Add($"{name}: \"{i.Name}\" was not found");
            }
            made.Add(pl);
            r.Playlists.Add(name);
        }
        var looks = new List<Theme>();
        foreach (var t in themes)
        {
            if (lib.Show.Themes.Concat(looks).Any(x => x.Name.Equals(t.Name, StringComparison.CurrentCultureIgnoreCase))) { r.Skipped.Add(t.Name); continue; }
            looks.Add(t);
            r.Themes.Add(t.Name);
        }
        if (add.Count + made.Count + looks.Count > 0)
            lib.AsOne(() =>
            {
                foreach (var p in add) lib.Add(p);
                if (made.Count + looks.Count > 0) lib.EditShow(s => { s.Playlists.AddRange(made); s.Themes.AddRange(looks); });
            });
        return r;
    }
}
