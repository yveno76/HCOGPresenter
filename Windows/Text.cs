using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace CueScreens;

/// Words that fill themselves in: {time}, {time:seconds}, {date}, {day}, {timer:Name}.
public static class Tokens
{
    public static readonly Regex Pattern = new(@"\{([^}]+)\}");

    public static bool IsLive(string t)
    {
        t = t.ToLowerInvariant();
        return t is "time" or "time:seconds" or "date" or "day" || t.StartsWith("timer:");
    }

    public static bool Ticks(string s) => s.Contains('{') && Pattern.Matches(s).Any(m => IsLive(m.Groups[1].Value));

    public static string Fill(string s) => !s.Contains('{') ? s : Pattern.Replace(s, m =>
    {
        var t = m.Groups[1].Value;
        if (!IsLive(t)) return m.Value;
        var now = Live.Shared.Now;
        switch (t.ToLowerInvariant())
        {
            case "time": return now.ToString("h:mm", CultureInfo.InvariantCulture);
            case "time:seconds": return now.ToString("h:mm:ss", CultureInfo.InvariantCulture);
            case "date": return now.ToString("dddd, MMMM d");
            case "day": return now.ToString("dddd");
        }
        var name = t["timer:".Length..].Trim();
        var def = Store.Shared.Show.Timers.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return def == null ? "--:--" : Live.Format(Live.Shared.TimerValue(def));
    });
}

/// Turns pasted lyrics into groups and slides: [Verse 1] or "Chorus:" starts a group, a blank line a new slide.
public static class LyricParser
{
    static readonly string[] Words = ["verse", "chorus", "pre-chorus", "prechorus", "pre chorus", "bridge", "tag", "intro", "outro",
        "ending", "interlude", "instrumental", "vamp", "refrain", "turnaround", "title", "hook"];

    public static string? SectionName(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('[') && t.EndsWith(']')) return t[1..^1].Trim();
        if (t.EndsWith(':')) t = t[..^1];
        var l = t.ToLowerInvariant();
        foreach (var w in Words)
            if (l == w || l.StartsWith(w + " "))
            {
                var rest = l[w.Length..].Trim();
                if (rest.All(c => char.IsDigit(c) || c is 'x' or ' ')) return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(l);
            }
        return null;
    }

    /// A slide with no words, written as a line of its own so it isn't lost.
    const string Blank = "~";

    public static string Write(Presentation p) => string.Join("\n\n", p.Groups.Select(g => $"[{g.Name}]\n" + string.Join("\n\n", g.Slides.Select(s =>
        s.Elements.FirstOrDefault(e => e.Kind == "text")?.Text is { } t && t.Trim() != "" ? t : Blank))));

    /// Puts edited words back. Each section and slide is matched to the old one in its place, and only its first text
    /// box changes, so media, notes, timing and other objects stay.
    public static void Merge(Presentation p, string text, int linesPerSlide)
    {
        var old = p.Groups;
        var used = new HashSet<Guid>();
        Slide Put(Slide fresh, Slide? s)
        {
            var words = fresh.PlainText.Trim() == Blank ? "" : fresh.PlainText;
            if (s == null) { if (words == "") fresh.Elements.Clear(); return fresh; }
            var t = s.Elements.FirstOrDefault(e => e.Kind == "text");
            if (t == null) { if (words != "") s.Elements.Insert(0, new() { Text = words }); }
            else if (words == "" && t.Box.IsSafe && t.Style == null) s.Elements.Remove(t);
            else { t.Spans = RichWords.Refit(t.Spans, words); t.Text = words; }
            return s;
        }
        p.Groups = Parse(text, linesPerSlide).Select((g, i) =>
        {
            var o = old.ElementAtOrDefault(i) is { } same && same.Name == g.Name && !used.Contains(same.Id) ? same : old.FirstOrDefault(x => x.Name == g.Name && !used.Contains(x.Id));
            if (o == null) { foreach (var s in g.Slides) Put(s, null); return g; }
            used.Add(o.Id);
            o.Slides = g.Slides.Select((s, n) => Put(s, o.Slides.ElementAtOrDefault(n))).ToList();
            return o;
        }).ToList();
        foreach (var a in p.Arrangements) a.GroupIDs.RemoveAll(id => p.Groups.All(g => g.Id != id));
    }

    public static List<SlideGroup> Parse(string text, int linesPerSlide = 0)
    {
        var groups = new List<SlideGroup>();
        SlideGroup? cur = null;
        var stanza = new List<string>();

        void FlushStanza()
        {
            if (stanza.Count == 0) return;
            cur ??= SlideGroup.Of("Verse 1", "Verse");
            foreach (var c in stanza.Chunk(linesPerSlide > 0 ? linesPerSlide : stanza.Count)) cur.Slides.Add(Slide.Of(string.Join("\n", c)));
            stanza.Clear();
        }
        void FlushGroup()
        {
            FlushStanza();
            if (cur is { Slides.Count: > 0 } g) groups.Add(g);
            cur = null;
        }

        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line == "") FlushStanza();
            else if (SectionName(line) is { } name) { FlushGroup(); cur = SlideGroup.Of(name, name); }
            else stanza.Add(line);
        }
        FlushGroup();

        // A section pasted twice with the same words is one group.
        var merged = new List<SlideGroup>();
        foreach (var g in groups)
            if (!merged.Any(m => m.Name == g.Name && m.Slides.Select(s => s.PlainText).SequenceEqual(g.Slides.Select(s => s.PlainText)))) merged.Add(g);
        return merged;
    }
}

/// The King James Version that comes with the app. Reads "John 3:16", "1 Cor 13:4-7", "Psalm 23", and several with semicolons.
public class Bible
{
    public record Book(string Name, List<List<string>> Chapters);
    record BibleFile(string Abbreviation, List<Book> Books);
    public record Verse(int Book, int Chapter, int Number, string Text);
    public record Passage(string Reference, List<Verse> Verses);

    static readonly Lazy<Bible> kjv = new(() => new Bible(Path.Combine(AppContext.BaseDirectory, "Bibles", "KJV.json")));
    public static Bible Kjv => kjv.Value;
    public List<Book> Books { get; }
    public string Abbreviation { get; }

    Bible(string file)
    {
        var f = Json.Read<BibleFile>(File.ReadAllText(file));
        var space = new Regex(@"\s+([,;:.?!])");        // the source sets a space before some punctuation
        Books = f.Books.Select(b => b with { Chapters = b.Chapters.Select(c => c.Select(v => space.Replace(v, "$1")).ToList()).ToList() }).ToList();
        Abbreviation = f.Abbreviation;
    }

    static readonly Dictionary<string, string> Aliases = new()
    {
        ["gen"] = "Genesis", ["ex"] = "Exodus", ["exo"] = "Exodus", ["lev"] = "Leviticus", ["num"] = "Numbers", ["deut"] = "Deuteronomy",
        ["dt"] = "Deuteronomy", ["josh"] = "Joshua", ["judg"] = "Judges", ["jdg"] = "Judges", ["ps"] = "Psalms", ["psa"] = "Psalms",
        ["psalm"] = "Psalms", ["pss"] = "Psalms", ["prov"] = "Proverbs", ["prv"] = "Proverbs", ["eccl"] = "Ecclesiastes",
        ["ecc"] = "Ecclesiastes", ["song"] = "Song of Solomon", ["sos"] = "Song of Solomon", ["songofsongs"] = "Song of Solomon",
        ["isa"] = "Isaiah", ["jer"] = "Jeremiah", ["lam"] = "Lamentations", ["ezek"] = "Ezekiel", ["eze"] = "Ezekiel", ["dan"] = "Daniel",
        ["hos"] = "Hosea", ["obad"] = "Obadiah", ["jon"] = "Jonah", ["mic"] = "Micah", ["nah"] = "Nahum", ["hab"] = "Habakkuk",
        ["zeph"] = "Zephaniah", ["hag"] = "Haggai", ["zech"] = "Zechariah", ["mal"] = "Malachi", ["mt"] = "Matthew", ["matt"] = "Matthew",
        ["mk"] = "Mark", ["mrk"] = "Mark", ["lk"] = "Luke", ["jn"] = "John", ["jhn"] = "John", ["rom"] = "Romans", ["gal"] = "Galatians",
        ["eph"] = "Ephesians", ["phil"] = "Philippians", ["php"] = "Philippians", ["col"] = "Colossians", ["tit"] = "Titus",
        ["philem"] = "Philemon", ["phm"] = "Philemon", ["heb"] = "Hebrews", ["jas"] = "James", ["jude"] = "Jude", ["rev"] = "Revelation",
        ["revelations"] = "Revelation", ["1kgs"] = "1 Kings", ["2kgs"] = "2 Kings", ["1chr"] = "1 Chronicles", ["2chr"] = "2 Chronicles",
        ["1jn"] = "1 John", ["2jn"] = "2 John", ["3jn"] = "3 John",
    };

    static string Key(string s)
    {
        var t = s.ToLowerInvariant().Trim();
        foreach (var (a, n) in new[] { ("iii ", "3"), ("ii ", "2"), ("i ", "1"), ("first ", "1"), ("second ", "2"), ("third ", "3") })
            if (t.StartsWith(a)) { t = n + t[a.Length..]; break; }
        return new(t.Where(char.IsLetterOrDigit).ToArray());
    }

    int BookIndex(string name)
    {
        var k = Key(name);
        if (k == "") return -1;
        if (Aliases.TryGetValue(k, out var full)) return Books.FindIndex(b => b.Name == full);
        int exact = Books.FindIndex(b => Key(b.Name) == k);
        if (exact >= 0) return exact;
        var starts = Enumerable.Range(0, Books.Count).Where(i => Key(Books[i].Name).StartsWith(k)).ToList();
        return starts.Count == 1 ? starts[0] : -1;
    }

    static readonly Regex Ref = new(@"^\s*((?:[1-3]\s*)?[A-Za-z][A-Za-z .]*?)?\s*(\d+)(?::(\d+))?(?:\s*-\s*(\d+)(?::(\d+))?)?\s*$");

    /// Throws FormatException, worded for the operator, when the reference can't be found.
    public List<Passage> Passages(string text)
    {
        var o = new List<Passage>();
        int lastBook = -1, lastChapter = 0;
        foreach (var part in text.Replace('–', '-').Replace('—', '-').Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Ref.Match(part);
            if (!m.Success) throw new FormatException($"I couldn't read \"{part}\" as a reference. Try \"John 3:16\" or \"Psalm 23\".");
            int? N(int i) => int.TryParse(m.Groups[i].Value, out var n) ? n : null;
            var given = m.Groups[1].Value.Trim();
            int b = given != "" ? BookIndex(given) : lastBook;
            if (b < 0) throw new FormatException(given != "" ? $"There's no book called {given}." : $"\"{part}\" needs a book name.");
            var bk = Books[b];
            int n1 = N(2) ?? 1, chapter;
            int? from, toChapter = null, to = null;
            if (N(3) is { } v)
            {
                chapter = n1; from = v;
                if (N(5) != null) { toChapter = N(4); to = N(5); } else to = N(4);
            }
            else if (given == "" && lastChapter > 0) { chapter = lastChapter; from = n1; to = N(4); }
            else if (bk.Chapters.Count == 1) { chapter = 1; from = n1; to = N(4); }
            else { chapter = n1; from = null; toChapter = N(4); }
            if (chapter < 1 || chapter > bk.Chapters.Count)
                throw new FormatException($"{bk.Name} has {bk.Chapters.Count} chapter{(bk.Chapters.Count == 1 ? "" : "s")}.");

            var verses = new List<Verse>();
            int last = Math.Max(chapter, Math.Min(toChapter ?? chapter, bk.Chapters.Count));
            for (int c = chapter; c <= last; c++)
            {
                var ch = bk.Chapters[c - 1];
                int start = c == chapter ? from ?? 1 : 1;
                int end = c == last ? Math.Min(to ?? (from != null && toChapter == null ? start : ch.Count), ch.Count) : ch.Count;
                if (start < 1 || start > ch.Count) throw new FormatException($"{bk.Name} {c} has {ch.Count} verses.");
                for (int i = start; i <= Math.Max(start, end); i++) verses.Add(new(b, c, i, ch[i - 1]));
            }
            o.Add(new(Reference(verses), verses));
            lastBook = b; lastChapter = verses[^1].Chapter;
        }
        return o.Count > 0 ? o : throw new FormatException("Give a reference, like John 3:16.");
    }

    string Reference(List<Verse> vs)
    {
        var (a, z) = (vs[0], vs[^1]);
        var name = Books[a.Book].Name;
        if (name == "Psalms" && a.Chapter == z.Chapter) name = "Psalm";
        if (a.Chapter != z.Chapter) return $"{name} {a.Chapter}:{a.Number}–{z.Chapter}:{z.Number}";
        if (a.Number == 1 && z.Number == Books[a.Book].Chapters[a.Chapter - 1].Count) return $"{name} {a.Chapter}";
        return a.Number == z.Number ? $"{name} {a.Chapter}:{a.Number}" : $"{name} {a.Chapter}:{a.Number}–{z.Number}";
    }

    /// Whole verses gathered onto slides of about `max` letters; a verse too long for one is split at a pause.
    public Presentation ToPresentation(List<Passage> passages, int max = 220, bool numbers = false)
    {
        var p = new Presentation { Name = string.Join("; ", passages.Select(x => x.Reference)) + $" ({Abbreviation})", Kind = "scripture" };
        foreach (var passage in passages)
        {
            var g = SlideGroup.Of(passage.Reference, "Scripture");
            var words = "";
            var on = new List<Verse>();
            void Add(string t, List<Verse> vs) { var r = Reference(vs); g.Slides.Add(Slide.Of($"{t}\n{r} {Abbreviation}", r)); }
            void Flush() { if (on.Count > 0) Add(words, on); words = ""; on = []; }
            foreach (var v in passage.Verses)
            {
                var t = numbers ? $"{v.Number} {v.Text}" : v.Text;
                if (t.Length > max) { Flush(); foreach (var piece in Split(t, max)) Add(piece, [v]); continue; }
                if (words.Length + t.Length + 1 > max) Flush();
                words = words == "" ? t : words + " " + t;
                on.Add(v);
            }
            Flush();
            g.Slides[0].Notes = string.Join(" ", passage.Verses.Select(v => $"{v.Number} {v.Text}"));
            p.Groups.Add(g);
        }
        return p;
    }

    static IEnumerable<string> Split(string s, int max)
    {
        while (s.Length > max)
        {
            int cut = s.LastIndexOfAny(['.', ';', ':', '?', '!'], max - 1);
            if (cut <= 0) cut = s.LastIndexOf(',', max - 1);
            if (cut <= 0) cut = s.LastIndexOf(' ', max - 1);
            if (cut <= 0) cut = max - 1;
            yield return s[..(cut + 1)].Trim();
            s = s[(cut + 1)..].TrimStart();
        }
        if (s.Trim() != "") yield return s.Trim();
    }
}
