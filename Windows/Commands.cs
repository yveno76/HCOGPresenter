using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CueScreens;

/// The Mac app's text commands, for what this version can do:
///
///     next | previous | next item | previous item | go to slide 3 | go to the bridge
///     clear [all|slide|media|music|overlays|messages|announcements|logo|stage] | logo
///     look|macro|overlay|media|group|presentation <name>      playlist <name> item <n> [slide <m>]
///     slide <n> | item <n> [slide <m>]                         bible <reference>
///     message <name> key=value;key=value | hide message        stage <text> | stage layout <name> | hide stage
///     timer start|stop|reset|restart <name>                    pause | play
///     music <playlist>|next|stop                               next track
///
/// Capitals don't matter. A name matches whole first, then by how it starts; an id always matches.
public static class Commands
{
    static Store Lib => Store.Shared;
    static Live Now => Live.Shared;

    /// False when it isn't understood; then nothing is done.
    public static bool Run(string line, string source)
    {
        var actions = Parse(line.Trim());
        if (actions.Length == 0) { Now.Log($"{source}: unknown command \"{line.Trim()}\""); return false; }
        foreach (var a in actions) Now.Perform(a);
        return true;
    }

    static SwiftEnum A(string name) => SwiftEnum.Of(name);
    static SwiftEnum[] With<T>(T? found, Func<T, SwiftEnum> action) where T : class => found == null ? [] : [action(found)];

    public static T? Find<T>(IEnumerable<T> items, string query, Func<T, string> name, Func<T, Guid> id) where T : class
    {
        var q = query.Trim();
        if (q == "") return null;
        return (Guid.TryParse(q, out var g) ? items.FirstOrDefault(x => id(x) == g) : null)
            ?? items.FirstOrDefault(x => name(x).Trim().Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? items.FirstOrDefault(x => name(x).StartsWith(q, StringComparison.OrdinalIgnoreCase));
    }

    public static SwiftEnum[] Parse(string line)
    {
        var cut = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (cut.Length == 0) return [];
        string head = cut[0].ToLowerInvariant(), rest = cut.Length > 1 ? cut[1] : "", lower = rest.ToLowerInvariant();
        var show = Lib.Show;
        switch (head)
        {
            case "go" when lower.StartsWith("to "):
                var target = Regex.Replace(rest[3..].Trim(), "^the ", "", RegexOptions.IgnoreCase);
                var inner = Parse(target);
                return inner.Length > 0 || target == "" ? inner : [SwiftEnum.Of("triggerGroup", new JsonObject { ["name"] = target })];
            case "next" or "go": return lower switch { "" or "slide" => [A("next")], "item" or "song" => [A("nextItem")], "track" => [A("nextTrack")], _ => [] };
            case "prev" or "previous" or "back": return lower switch { "" or "slide" => [A("previous")], "item" or "song" => [A("previousItem")], _ => [] };
            case "clear":
                return lower switch
                {
                    "" or "all" or "everything" => [A("clearAll")],
                    "slide" or "slides" or "text" or "lyrics" => [SwiftEnum.Of("clear", "slide")],
                    "media" or "video" or "background" => [SwiftEnum.Of("clear", "media")],
                    "audio" or "music" => [A("stopAudio")],
                    "props" or "prop" or "overlays" or "overlay" => [SwiftEnum.Of("clear", "props")],
                    "messages" or "message" => [SwiftEnum.Of("clear", "messages")],
                    "announcements" or "announcement" => [SwiftEnum.Of("clear", "announcements")],
                    "logo" or "to logo" => [A("clearToLogo")],
                    "stage" or "stage message" => [A("hideStageMessage")],
                    _ => [],
                };
            case "logo": return rest == "" ? [A("clearToLogo")] : [];
            case "skip": return lower == "track" ? [A("nextTrack")] : [];
            case "music" or "audio":
                return lower switch
                {
                    "next" or "skip" => [A("nextTrack")],
                    "stop" or "off" or "fade" or "fade out" => [A("stopAudio")],
                    _ => With(Find(show.AudioPlaylists, rest, p => p.Name, p => p.Id), p => SwiftEnum.Of("playAudioPlaylist", p.Id)),
                };
            case "stop" when lower is "music" or "the music": return [A("stopAudio")];
            case "bible" or "scripture" or "verse":
                try
                {
                    var p = Bible.Kjv.ToPresentation(Bible.Kjv.Passages(rest));
                    if (Lib.Presentations.FirstOrDefault(x => x.Kind == "scripture" && x.Name == p.Name) is { } had) p = had;      // asked for before
                    else Lib.Add(p);
                    return [Slide(p, 1)];
                }
                catch (FormatException) { return []; }
            case "media": return With(Find(show.Media.Where(m => m.Kind is "image" or "video" or "audio" or "color"), rest, m => m.Name, m => m.Id), m => SwiftEnum.Of("playMedia", m));
            case "look" or "mode": return With(Find(show.Looks, rest, l => l.Name, l => l.Id), l => SwiftEnum.Of("setLook", l.Id));
            case "macro": return With(Find(show.Macros, rest, m => m.Name, m => m.Id), m => SwiftEnum.Of("macro", m.Id));
            case "prop" or "overlay": return With(Find(show.Props, rest, p => p.Name, p => p.Id), p => SwiftEnum.Of("toggleProp", p.Id));
            case "message": return lower is "hide" or "clear" ? [A("hideMessage")] : Message(rest);
            case "hide": return lower switch { "message" or "messages" => [A("hideMessage")], "stage" or "stage message" => [A("hideStageMessage")], _ => [] };
            case "stage":
                if (!lower.StartsWith("layout ")) return rest == "" ? [A("hideStageMessage")] : [SwiftEnum.Of("stageMessage", rest)];
                return With(Find(show.StageLayouts, rest[7..], l => l.Name, l => l.Id), l => SwiftEnum.Of("setStageLayout", new JsonObject { ["layout"] = l.Id.ToString().ToUpperInvariant() }));
            case "timer":
                var verb = rest.Split(' ', 2, StringSplitOptions.TrimEntries);
                var t = verb.Length > 1 ? Find(show.Timers, verb[1], x => x.Name, x => x.Id) : show.Timers.Count == 1 ? show.Timers[0] : null;
                if (t == null) return [];
                return verb[0].ToLowerInvariant() switch
                {
                    "start" => [SwiftEnum.Of("startTimer", t.Id)],
                    "stop" or "pause" => [SwiftEnum.Of("stopTimer", t.Id)],
                    "reset" => [SwiftEnum.Of("resetTimer", t.Id)],
                    "restart" => [SwiftEnum.Of("resetTimer", t.Id), SwiftEnum.Of("startTimer", t.Id)],
                    _ => [],
                };
            case "group": return rest == "" ? [] : [SwiftEnum.Of("triggerGroup", new JsonObject { ["name"] = rest })];
            case "slide":
                return int.TryParse(rest, out int n) && Lib.Presentation(Now.Slide?.PresentationID ?? Now.FocusPresentation) is { } here && n >= 1 && n <= here.Ordered().Count ? [Slide(here, n)] : [];
            case "item":
                var m1 = Regex.Match(rest, @"^(\d{1,6})(?:\s+(?:slide\s+)?(\d{1,6}))?$", RegexOptions.IgnoreCase);
                return m1.Success ? Item(Lib.Playlist(Now.FocusPlaylist) ?? show.Playlists.LastOrDefault(), m1.Groups[1], m1.Groups[2]) : [];
            case "playlist":
                var m2 = Regex.Match(rest, @"^(.+?)\s+item\s+(\d{1,6})(?:\s+slide\s+(\d{1,6}))?$", RegexOptions.IgnoreCase);
                return m2.Success ? Item(Find(show.Playlists, m2.Groups[1].Value, p => p.Name, p => p.Id), m2.Groups[2], m2.Groups[3]) : [];
            case "presentation" or "song":
                // A number at the end is a slide, unless it is part of the name.
                var m3 = Regex.Match(rest, @"^(.+?)\s+(\d{1,6})$");
                Presentation? Exact(string q) => Lib.Presentations.FirstOrDefault(p => p.Name.Equals(q, StringComparison.OrdinalIgnoreCase));
                if (Exact(rest) is { } whole) return [Slide(whole, 1)];
                var numbered = m3.Success ? Exact(m3.Groups[1].Value) : null;
                if (numbered == null && Find(Lib.Presentations, rest, p => p.Name, p => p.Id) is { } start) return [Slide(start, 1)];
                numbered ??= m3.Success ? Find(Lib.Presentations, m3.Groups[1].Value, p => p.Name, p => p.Id) : null;
                return numbered != null && int.Parse(m3.Groups[2].Value) is >= 1 and var s && s <= numbered.Ordered().Count ? [Slide(numbered, s)] : [];
            case "pause": return lower is "" or "media" ? [A("pauseMedia")] : [];
            case "play" or "resume": return lower is "" or "media" ? [A("resumeMedia")] : [];
        }
        return [];
    }

    /// `number` counts from 1.
    public static SwiftEnum Slide(Presentation p, int number) => SwiftEnum.Of("triggerSlide", new JsonObject { ["presentation"] = p.Id.ToString().ToUpperInvariant(), ["index"] = number - 1 });

    static SwiftEnum[] Item(Playlist? pl, Group item, Group slide)
    {
        int n = int.Parse(item.Value), s = slide.Success ? int.Parse(slide.Value) : 1;
        return pl == null || n < 1 || n > pl.Items.Count || s < 1 ? []
            : [SwiftEnum.Of("triggerPlaylistItem", new JsonObject { ["playlist"] = pl.Id.ToString().ToUpperInvariant(), ["item"] = n - 1, ["slide"] = s - 1 })];
    }

    /// message <name> key=value;key=value, or message <name> <value> for its first field.
    static SwiftEnum[] Message(string rest)
    {
        var defs = Lib.Show.Messages;
        var def = defs.Where(d => d.Name != "" && (rest + " ").StartsWith(d.Name + " ", StringComparison.OrdinalIgnoreCase)).MaxBy(d => d.Name.Length);
        var args = def != null ? rest[def.Name.Length..].Trim() : "";
        if (def == null && rest.IndexOf('=') is > 0 and var eq)
        {
            int space = rest.LastIndexOf(' ', eq);
            if (space > 0) { def = Find(defs, rest[..space], d => d.Name, d => d.Id); args = rest[space..].Trim(); }
        }
        def ??= Find(defs, rest, d => d.Name, d => d.Id);
        if (def == null) return [];
        var fields = def.Fields();
        var values = new JsonObject();
        if (args.Contains('='))
            foreach (var kv in args.Split(';', '|', '&').Select(p => p.Split('=', 2, StringSplitOptions.TrimEntries)).Where(kv => kv.Length == 2 && kv[0] != ""))
                values[fields.Select(f => f.Name).FirstOrDefault(f => f.Equals(kv[0], StringComparison.OrdinalIgnoreCase)) ?? kv[0]] = kv[1];
        else if (args != "" && fields.Count > 0) values[fields[0].Name] = args;
        return [SwiftEnum.Of("showMessage", new JsonObject { ["_0"] = def.Id.ToString().ToUpperInvariant(), ["_1"] = values })];
    }
}
