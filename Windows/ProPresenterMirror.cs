using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CueScreens;

/// Reads the answers of ProPresenter's published network API (openapi.propresenter.com) and chooses this library's
/// slide for the one it has up. Nothing here connects to anything.
public static class ProPresenterMirror
{
    public record PPSlide(string Group, int SlideInGroup, string Text);
    public record Song(string Name, List<PPSlide> Flat, List<PPSlide> Arranged, bool ArrangementChosen);
    public record Up(string Uuid, string Name, int Index);

    static JsonNode? At(JsonNode? n, string key) => (n as JsonObject)?[key];
    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    static IEnumerable<JsonNode?> List(JsonNode? n) => n as JsonArray ?? [];

    public static string? Version(JsonNode? answer) => Str(At(answer, "host_description"));

    /// Null when nothing is up.
    public static Up? Live(JsonNode? answer)
    {
        var at = At(answer, "presentation_index");
        var id = At(at, "presentation_id");
        return Str(At(id, "uuid")) is { } uuid && At(at, "index") is JsonValue v && v.TryGetValue(out int i) ? new(uuid, Str(At(id, "name")) ?? "", i) : null;
    }

    /// "" for a slide with no words, null when nothing is up.
    public static string? CurrentText(JsonNode? answer) => At(answer, "current") is JsonObject c ? Str(c["text"]) ?? "" : null;

    public static Song? Presentation(JsonNode? answer)
    {
        var p = At(answer, "presentation");
        if (Str(At(At(p, "id"), "uuid")) == null) return null;
        var groups = List(At(p, "groups")).ToList();
        static IEnumerable<PPSlide> Slides(JsonNode? g) => List(At(g, "slides")).Select((s, i) => new PPSlide(Str(At(g, "name")) ?? "", i, Str(At(s, "text")) ?? ""));
        var flat = groups.SelectMany(Slides).ToList();
        var arrangements = List(At(p, "arrangements")).ToList();
        var current = Str(At(At(p, "current_arrangement"), "uuid")) ?? Str(At(p, "current_arrangement"));
        var used = arrangements.FirstOrDefault(a => current != null && Str(At(At(a, "id"), "uuid")) == current) ?? (arrangements.Count == 1 ? arrangements[0] : null);
        var order = List(At(used, "groups")).Select(Str).ToList();
        var arranged = order.Count == 0 ? flat : order.Select(id => groups.FirstOrDefault(g => id != null && Str(At(g, "uuid")) == id)).SelectMany(Slides).ToList();
        return new(Str(At(At(p, "id"), "name")) ?? "", flat, arranged, !string.IsNullOrEmpty(current));
    }

    /// Letters and digits only, so line breaks and punctuation don't matter.
    public static string Norm(string s) => string.Concat(s.ToLowerInvariant().Where(char.IsLetterOrDigit));
    /// Without what is in brackets, such as "(Live)".
    public static string LooseName(string s) => Norm(Regex.Replace(s, @"\(.*?\)|\[.*?\]", ""));

    /// "Pre-Chorus 2" is ("prechorus", "2"). A repeat mark such as "x2" isn't part of the name.
    public static (string Base, string Number) Section(string s)
    {
        var m = Regex.Match(Norm(Regex.Replace(s, @"\bx\d+\b", "", RegexOptions.IgnoreCase)), @"^(.*?)(\d*)$");
        var b = m.Groups[1].Value;
        return (b switch { "pre" => "prechorus", "turn" => "turnaround", "end" => "ending", _ => b }, m.Groups[2].Value);
    }

    /// The API doesn't say whether its index follows the arrangement, so the slide whose words are up wins.
    public static PPSlide? LiveSlide(Song p, int index, string? text)
    {
        var options = (p.ArrangementChosen ? new[] { p.Arranged, p.Flat } : [p.Flat, p.Arranged]).Select(l => l.ElementAtOrDefault(index)).OfType<PPSlide>().ToList();
        var want = text == null ? null : Norm(text);
        return (want == null ? null : options.FirstOrDefault(s => Norm(s.Text) == want))
            ?? (string.IsNullOrEmpty(want) ? null : p.Arranged.FirstOrDefault(s => Norm(s.Text) == want)) ?? options.FirstOrDefault();
    }

    /// The same words first, then the same section and slide number, then the section's first slide. Repeats go to the
    /// one nearest the same place in the song. Null when nothing fits.
    public static int? Pick(PPSlide live, int at, int of, IReadOnlyList<PlaySlide> ours)
    {
        double place = of > 1 ? (double)at / (of - 1) * (ours.Count - 1) : 0;
        int? Nearest(IEnumerable<int> l) => l.OrderBy(i => Math.Abs(i - place)).Select(i => (int?)i).FirstOrDefault();
        var all = Enumerable.Range(0, ours.Count).ToList();
        var group = Section(live.Group);
        var same = all.Where(i => Section(ours[i].Group.Name) == group).ToList();
        var words = Norm(live.Text);
        var match = words == "" ? [] : all.Where(i => Norm(ours[i].Slide.PlainText) == words).ToList();
        return Nearest(match.Intersect(same)) ?? Nearest(match) ?? Nearest(same.Where(i => ours[i].SlideIndex == live.SlideInGroup))
            ?? Nearest(all.Where(i => ours[i].SlideIndex == 0 && Section(ours[i].Group.Name).Base == group.Base));
    }
}
