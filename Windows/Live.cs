using System.IO;
using System.Windows.Media;
using System.Windows.Threading;

namespace CueScreens;

/// Something on the media layer, or music. Each video has its own player, so the old one runs on under the new while they cross.
public class Playing
{
    public MediaRef Ref { get; }
    public MediaPlayer? Player { get; }
    /// The video opened (its size is known) or failed.
    public event Action? Ready;
    readonly DispatcherTimer? trim;

    /// `once` plays it through a single time whatever the file is set to do at its end, as a playlist does.
    public Playing(MediaRef m, Action? ended = null, bool once = false)
    {
        Ref = m;
        if (m.Kind is not ("video" or "audio")) return;
        var a = m.Adjust ?? new();
        var player = Player = new() { Volume = m.Muted ? 0 : Math.Clamp(a.Volume, 0, 1) };
        void End()
        {
            if (!once && m.EndBehavior == "loop") { player.Position = TimeSpan.FromSeconds(a.InPoint); player.Play(); }
            else if (m.EndBehavior == "hold" && m.Kind == "video") player.Pause();
            else ended?.Invoke();
        }
        player.MediaOpened += (_, _) => Ready?.Invoke();
        player.MediaEnded += (_, _) => End();
        player.MediaFailed += (_, e) => { Live.Shared.Log($"{m.Name} can't be played: {e.ErrorException?.Message}"); Failed = true; Ready?.Invoke(); if (m.Kind == "audio") ended?.Invoke(); };
        player.Open(new Uri(m.Path, UriKind.Absolute));
        if (a.InPoint > 0) player.Position = TimeSpan.FromSeconds(a.InPoint);
        player.SpeedRatio = Math.Clamp(a.Speed, 0.1, 4);
        if (a.OutPoint is { } o)
        {
            trim = new() { Interval = TimeSpan.FromMilliseconds(30) };
            trim.Tick += (_, _) => { if (player.Position.TotalSeconds >= o) End(); };
            trim.Start();
        }
        player.Play();
    }

    /// Seconds still to play, once the file has opened.
    public double? Left => Length is { } l ? Math.Max(0, (Ref.Adjust?.OutPoint ?? l) - Player!.Position.TotalSeconds) / Player.SpeedRatio : null;
    public double? Length => Player?.NaturalDuration is { HasTimeSpan: true } d ? d.TimeSpan.TotalSeconds : null;
    public bool Paused { get; private set; }
    public bool Failed { get; private set; }

    public void Pause() { Paused = true; Player?.Pause(); }
    public void Resume() { Paused = false; Player?.Play(); }

    DispatcherTimer? fade;
    /// A new fade takes over from one still running.
    void Fade(double to, double seconds, Action? then = null)
    {
        double from = Player!.Volume;
        var start = DateTime.Now;
        fade?.Stop();
        var t = fade = new() { Interval = TimeSpan.FromMilliseconds(40) };
        t.Tick += (_, _) =>
        {
            double k = Math.Min(1, (DateTime.Now - start).TotalSeconds / Math.Max(0.05, seconds));
            Player.Volume = from + (to - from) * k;
            if (k >= 1) { t.Stop(); then?.Invoke(); }
        };
        t.Start();
    }

    public void FadeIn(double seconds)
    {
        if (Player == null || seconds <= 0) return;
        double full = Player.Volume;
        Player.Volume = 0;
        Fade(full, seconds);
    }

    /// Fades the sound out over `seconds`, then lets the player go.
    public void FadeAway(double seconds)
    {
        if (Player != null) Fade(0, seconds, () => { trim?.Stop(); Player.Close(); });
    }
}

/// What is on the screens right now, and every way of changing it. Buttons, slides and macros all end in `Perform`.
public class Live
{
    public static Live Shared { get; private set; } = null!;
    public static void Start() => Shared = new Live();

    public record Cue(Guid PresentationID, int Index, Guid? PlaylistID = null, int? ItemIndex = null);
    public class TimerRun { public bool Running; public DateTime StartedAt; public double Banked; public DateTime? Target; }

    public Cue? Slide { get; private set; }
    public Cue? Announcement { get; private set; }
    /// When each went live, and each Next since that brought in more of the slide's words.
    public DateTime SlideAt { get; private set; }
    public DateTime AnnouncementAt { get; private set; }
    public List<DateTime> SlideClicks { get; private set; } = [];
    public Playing? Media { get; private set; }
    public Playing? Audio { get; private set; }
    public HashSet<Guid> Props { get; } = [];
    public (Guid Id, string Text)? Message { get; private set; }
    public string? StageMessage { get; private set; }
    public bool Logo { get; private set; }
    /// The part of the service the last macro marked as one began.
    public Guid? Moment { get; private set; }
    public bool ShowScreens { get; private set; } = true;
    public Dictionary<Guid, Guid> StageLayouts { get; } = [];
    public Dictionary<Guid, TimerRun> Timers { get; } = [];
    public Transition SlideTransition { get; private set; } = new("dissolve", 0.4);
    public Transition MediaTransition { get; private set; } = new("dissolve", 0.6);
    public Transition AnnounceTransition { get; private set; } = new("dissolve", 0.4);
    public DateTime Now { get; private set; } = DateTime.Now;
    public List<string> Activity { get; } = [];

    // What the operator is looking at, so Next with nothing live starts it.
    public Guid? FocusPresentation, FocusPlaylist;
    public int? FocusItem;

    /// The live state changed. `Tick` comes four times a second, for clocks and timers.
    public event Action? Changed;
    public event Action? Tick;

    static Store Lib => Store.Shared;
    DispatcherTimer? slideAdvance, announceAdvance;
    MediaRef? announcementMedia;
    int generation;                                     // Clear all stops every macro already running
    readonly Dictionary<Guid, (double Value, string Set)> lastTimer = [];
    // The live slides themselves, to find them again after an edit moves them.
    (Guid Id, int Occurrence)? slideKey, announceKey;
    Guid? slideItem;

    Live()
    {
        var t = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(0.25) };
        t.Tick += (_, _) => { Now = DateTime.Now; RunTimerCues(); CrossTracks(); Tick?.Invoke(); };
        t.Start();
    }

    public void Raise() => Changed?.Invoke();
    public void Log(string s)
    {
        Activity.Add($"{DateTime.Now:HH:mm:ss}  {s}");
        if (Activity.Count > 300) Activity.RemoveAt(0);
    }

    // Reading

    public PlaySlide? PlaySlide(Cue? c) => c == null ? null : Lib.Presentation(c.PresentationID)?.Ordered().ElementAtOrDefault(c.Index);
    public PlaySlide? CurrentSlide => PlaySlide(Slide);
    public Cue? NextCue
    {
        get
        {
            if (Slide != null) return Step(Slide, 1, true);
            return FocusCue() is { } f && FirstEnabled(f.PresentationID, 0, 1) is { } i ? f with { Index = i } : null;
        }
    }

    public static string Format(double seconds)
    {
        int t = (int)Math.Floor(Math.Abs(seconds));
        var body = t >= 3600 ? $"{t / 3600}:{t % 3600 / 60:00}:{t % 60:00}" : $"{t / 60}:{t % 60:00}";
        return seconds < 0 ? "-" + body : body;
    }

    public double TimerValue(TimerDef d)
    {
        var r = Timers.GetValueOrDefault(d.Id) ?? new();
        double counted = r.Banked + (r.Running ? Math.Max(0, (Now - r.StartedAt).TotalSeconds) : 0);
        double left = d.Duration - counted;
        if (d.Kind == "elapsed") return counted;
        if (d.Kind == "countdownToTime")
        {
            // The next time of day it lands on, or the one passed in the last twelve hours.
            var target = Now.Date + d.Target.TimeOfDay;
            if (target < Now.AddHours(-12)) target = target.AddDays(1);
            else if (target > Now.AddHours(12)) target = target.AddDays(-1);
            left = (target - Now).TotalSeconds;
        }
        else if (d.Kind == "toNextService")
        {
            if ((r.Target ?? ServiceTime.Next(Now, Lib.Show.ServiceTimes)) is not { } s) return 0;
            left = (s - Now).TotalSeconds;
        }
        return d.AllowsOverrun ? left : Math.Max(0, left);
    }

    void RunTimerCues()
    {
        foreach (var d in Lib.Show.Timers.Where(d => d.Cues.Count > 0).ToList())
        {
            if (Timers.GetValueOrDefault(d.Id)?.Running != true) { lastTimer.Remove(d.Id); continue; }
            double v = TimerValue(d);
            // A timer set to another time jumps, which isn't passing the times between.
            var set = $"{d.Kind} {d.Duration} {d.Target.TimeOfDay}";
            if (lastTimer.TryGetValue(d.Id, out var last) && last.Set == set && last.Value is var was)
                foreach (var c in d.Cues.ToList())
                    if (d.Kind == "elapsed" ? was < c.At && v >= c.At : was > c.At && v <= c.At) Run(c.Actions);
            lastTimer[d.Id] = (v, set);
        }
    }

    public double? VideoRemaining => Media is { Ref.Kind: "video", Player: { NaturalDuration.HasTimeSpan: true } p }
        ? Math.Max(0, (p.NaturalDuration.TimeSpan - p.Position).TotalSeconds) : null;

    // Doing

    public void Perform(string action) => Perform(SwiftEnum.Of(action));

    public void Perform(SwiftEnum a)
    {
        Log(a.ToString());
        var show = Lib.Show;
        MediaTransition = show.MediaTransition;
        SlideTransition = Lib.Presentation(Slide?.PresentationID)?.SlideTransition ?? show.SlideTransition;
        switch (a.Case)
        {
            case "next":
                if (Lib.Presentation(Slide?.PresentationID) is { } on && CurrentSlide is { } up && SlideClicks.Count < Steps(up.Slide, Lib.ThemeFor(on))) SlideClicks.Add(DateTime.Now);
                else Go(1);
                break;
            case "previous": Go(-1); break;
            case "nextItem": GoItem(1); break;
            case "previousItem": GoItem(-1); break;
            case "triggerSlide":
                var pid = a.Id("presentation");
                var at = ItemIndex(pid, FocusPlaylist, FocusItem);
                Trigger(new(pid, a.Int("index"), at == null ? null : FocusPlaylist, at));
                break;
            case "triggerPlaylistItem": TriggerItem(a.Id("playlist"), a.Int("item"), a.Int("slide")); break;
            case "triggerGroup": TriggerGroup(a.Str("name")); break;
            case "clearAll":
                generation++;
                MediaTransition = ClearFade;
                ClearSlide(); ClearAnnouncement(); StopMedia(); StopAudio();
                Props.Clear(); Message = null; Logo = false;
                break;
            case "clear":
                switch (a.Str())
                {
                    case "slide": ClearSlide(); break;
                    case "announcements": ClearAnnouncement(); break;
                    case "media": MediaTransition = ClearFade; StopMedia(); Logo = false; break;   // the music keeps playing
                    case "props": Props.Clear(); break;
                    case "messages": Message = null; break;
                }
                break;
            case "clearToLogo":
                generation++;
                MediaTransition = ClearFade;
                ClearSlide(); ClearAnnouncement(); StopMedia(); Props.Clear(); Message = null;
                Logo = show.Logo != null;
                break;
            case "setLook":
                if (show.Looks.Any(l => l.Id == a.Id())) { StageLayouts.Clear(); Lib.EditShow(s => s.LookID = a.Id(), false); }
                break;
            case "setStageLayout":
                if (show.StageLayouts.Any(l => l.Id == a.Id("layout")))
                    foreach (var s in show.Screens.Where(s => s.Role == "stage" && (a.MaybeId("screen") ?? s.Id) == s.Id)) StageLayouts[s.Id] = a.Id("layout");
                break;
            case "macro":
                if (show.Macros.FirstOrDefault(m => m.Id == a.Id()) is not { } mac) break;
                if (mac.Moment) Moment = mac.Id;
                Run(mac.Actions);
                break;
            case "toggleProp": ToggleProp(a.Id()); break;
            case "showMessage":
                if (show.Messages.FirstOrDefault(m => m.Id == a.Id()) is { } def)
                    Message = (def.Id, def.Render(a.As<Dictionary<string, string>>("_1") ?? []));
                break;
            case "hideMessage": Message = null; break;
            case "stageMessage": StageMessage = a.Str() == "" ? null : a.Str(); break;
            case "hideStageMessage": StageMessage = null; break;
            case "startTimer":
                var r = TimerOf(a.Id());
                if (!r.Running) { r.Running = true; r.StartedAt = DateTime.Now; }
                r.Target ??= NextService(a.Id());
                break;
            case "stopTimer":
                r = TimerOf(a.Id());
                if (r.Running) r.Banked += (DateTime.Now - r.StartedAt).TotalSeconds;
                r.Running = false;
                break;
            case "resetTimer":
                r = TimerOf(a.Id());
                r.Banked = 0; r.StartedAt = DateTime.Now; r.Target = r.Running ? NextService(a.Id()) : null;
                break;
            case "playMedia": if (a.As<MediaRef>() is { } media) PlayMedia(media); break;
            case "pauseMedia": Media?.Pause(); Audio?.Pause(); break;
            case "resumeMedia": Media?.Resume(); Audio?.Resume(); break;
            case "stopAudio": StopAudio(); break;
            case "playAudioPlaylist": PlayMusic(a.Id()); break;
            case "nextTrack": if (MusicPlaylist != null) { misses = 0; NextTrack(); } break;
            case "sendOSC" or "sendTCP" or "sendUDP" or "sendRossTalk": _ = Sender.Send(a); break;
            case "http": _ = WebSender.Send(a); break;
            case "wait": break;                         // only means something inside Run
            default: Log($"\"{a.Case}\" isn't available on Windows yet"); break;
        }
        Raise();
    }

    TimerRun TimerOf(Guid id) => Timers.TryGetValue(id, out var r) ? r : Timers[id] = new();
    static DateTime? NextService(Guid timer) => Lib.Show.Timers.FirstOrDefault(t => t.Id == timer)?.Kind == "toNextService"
        ? ServiceTime.Next(DateTime.Now, Lib.Show.ServiceTimes) : null;

    /// Runs actions in order; "wait" holds the rest. Macros and slides that set each other off without a wait are stopped,
    /// or they would take the app down.
    public void Run(IEnumerable<SwiftEnum> actions)
    {
        if (depth >= 16) { runaway = true; Log("Stopped: these macros or slides keep starting each other"); return; }
        depth++;
        try { RunSteps(actions); }
        finally { if (--depth == 0) runaway = false; }
    }
    int depth;
    bool runaway;

    async void RunSteps(IEnumerable<SwiftEnum> actions)
    {
        int gen = generation;
        foreach (var a in actions.ToList())
        {
            if (gen != generation) return;
            if (a.Case == "wait") { await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(a.Num(), 0, 86400))); continue; }
            Perform(a);
            if (runaway) return;
            gen = generation;                           // a run that clears, itself or through another macro, goes on with its own actions
        }
    }

    readonly Dictionary<Guid, int> propShowing = [];
    async void ToggleProp(Guid id)
    {
        if (!Props.Add(id)) { Props.Remove(id); return; }
        int n = propShowing[id] = propShowing.GetValueOrDefault(id) + 1;
        double secs = Lib.Show.Props.FirstOrDefault(p => p.Id == id)?.AutoClear ?? 0;
        if (secs <= 0) return;
        await Task.Delay(TimeSpan.FromSeconds(Math.Min(secs, 86400)));
        if (propShowing[id] == n && Props.Remove(id)) Raise();      // only the same showing, not one put up again since
    }

    public void SetShowScreens(bool on) { ShowScreens = on; Raise(); }

    // Slides

    public static int? ItemIndex(Guid pid, Guid? playlist, int? hint)
    {
        if (Lib.Playlist(playlist) is not { } pl) return null;
        if (hint is { } h && pl.Items.ElementAtOrDefault(h)?.PresentationID == pid) return h;
        int i = pl.Items.FindIndex(x => x.PresentationID == pid);
        return i < 0 ? null : i;
    }

    void TriggerItem(Guid playlist, int item, int slide)
    {
        if (Lib.Playlist(playlist)?.Items.ElementAtOrDefault(item) is not { } it) return;
        if (it.Kind.Case == "media" && it.Kind.As<MediaRef>() is { } m) { PlayMedia(m); return; }
        if (Lib.Presentation(it.PresentationID) is not { } p) return;
        if (it.ArrangementID is { } arr) p.ArrangementID = arr;
        Trigger(new(p.Id, slide, playlist, item));
    }

    void TriggerGroup(string name)
    {
        if ((Slide ?? FocusCue()) is not { } cue || Lib.Presentation(cue.PresentationID) is not { } p) return;
        var firsts = p.Ordered().Where(s => s.SlideIndex == 0).ToList();
        int from = Slide?.Index ?? -1;
        bool Exact(PlaySlide s) => s.Group.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
        bool Starts(PlaySlide s) => s.Group.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase);
        var hit = firsts.FirstOrDefault(s => s.Index > from && Exact(s)) ?? firsts.FirstOrDefault(Exact)
            ?? firsts.FirstOrDefault(s => s.Index > from && Starts(s)) ?? firsts.FirstOrDefault(Starts);
        if (hit != null) Trigger(cue with { Index = hit.Index });
    }

    public void Trigger(Cue cue)
    {
        if (Lib.Presentation(cue.PresentationID) is not { } p || PlaySlide(cue) is not { } ps) return;
        var s = ps.Slide;
        MediaTransition = s.MediaTransition ?? p.MediaTransition ?? Lib.Show.MediaTransition;
        var words = s.Transition ?? p.SlideTransition ?? Lib.Show.SlideTransition;
        Logo = false;
        if (p.Kind == "announcement")
        {
            AnnounceTransition = words;
            Announcement = cue; announceKey = KeyOf(cue); AnnouncementAt = DateTime.Now;
            if (s.Media != null) announcementMedia = s.Media;
        }
        else
        {
            SlideTransition = words;
            // A slide takes the screens from the announcements, and the announcement's picture leaves with it.
            if (Announcement != null)
            {
                var card = announcementMedia;
                ClearAnnouncement();
                if (s.Media == null && card != null && card.ShowsSame(Media?.Ref)) StopMedia();
            }
            Slide = cue; slideKey = KeyOf(cue); SlideAt = DateTime.Now; SlideClicks = [];
            slideItem = Lib.Playlist(cue.PlaylistID)?.Items.ElementAtOrDefault(cue.ItemIndex ?? -1)?.Id;
            FocusPresentation = cue.PresentationID;
            if (cue.PlaylistID != null) { FocusPlaylist = cue.PlaylistID; FocusItem = cue.ItemIndex; }
        }
        ScheduleAdvance(s, p.Kind == "announcement");
        if (s.Media != null) PlayMedia(s.Media);
        if (s.Audio != null && !s.Audio.ShowsSame(Audio?.Ref)) PlayMedia(s.Audio);
        if (s.Actions.Count > 0) Run(s.Actions);
        Raise();
    }

    void ScheduleAdvance(Slide s, bool announcement)
    {
        (announcement ? announceAdvance : slideAdvance)?.Stop();
        DispatcherTimer? t = null;
        if (s.AutoAdvance is { } secs)
        {
            t = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(Math.Clamp(secs, 0.5, 86400)) };
            t.Tick += (o, _) =>
            {
                ((DispatcherTimer)o!).Stop();
                if (!announcement) Go(1);
                else if (Step(Announcement, 1, false) is { } next) Trigger(next);
            };
            t.Start();
        }
        if (announcement) announceAdvance = t; else slideAdvance = t;
    }

    Cue? FocusCue() => FocusPresentation is { } id ? new(id, 0, FocusPlaylist, FocusItem) : null;

    /// How many times Next brings in more words before the slide moves on.
    public static int Steps(Slide s, Theme t) => s.Elements.Where(e => e.Kind == "text")
        .Select(e => TextAnimation.For(e, t.Text)?.Steps(Draw.Ready(e.Text, e.Style ?? t.Text).Text) ?? 0).DefaultIfEmpty(0).Max();

    void Go(int by)
    {
        if (Slide == null) { if (by > 0 && NextCue is { } c) Trigger(c); }
        else if (Step(Slide, by, true) is { } t) Trigger(t);
    }

    /// The cue one slide away: skips disabled slides, loops, or moves into the next playlist item at the ends.
    static Cue? Step(Cue? cue, int by, bool crossItems)
    {
        if (cue == null || Lib.Presentation(cue.PresentationID) is not { } p) return null;
        if (FirstEnabled(p.Id, cue.Index + by, by) is { } i) return cue with { Index = i };
        if (p.Loops && by > 0 && FirstEnabled(p.Id, 0, 1) is { } first) return cue with { Index = first };
        return crossItems && cue.PlaylistID is { } pl && cue.ItemIndex is { } item ? Neighbour(pl, item, by > 0 ? 1 : -1, by < 0) : null;
    }

    static Cue? Neighbour(Guid playlist, int from, int dir, bool atEnd)
    {
        if (Lib.Playlist(playlist) is not { } pl) return null;
        for (int j = from + dir; j >= 0 && j < pl.Items.Count; j += dir)
        {
            if (Lib.Presentation(pl.Items[j].PresentationID) is not { } p || p.Kind == "announcement") continue;
            int n = p.Ordered().Count;
            if (n > 0) return new(p.Id, (atEnd ? FirstEnabled(p.Id, n - 1, -1) : FirstEnabled(p.Id, 0, 1)) ?? 0, playlist, j);
        }
        return null;
    }

    void GoItem(int dir)
    {
        var b = Slide ?? FocusCue();
        if ((b?.PlaylistID ?? FocusPlaylist) is not { } pl) return;
        int from = b?.ItemIndex ?? (dir > 0 ? -1 : Lib.Playlist(pl)?.Items.Count ?? 0);
        if (Neighbour(pl, from, dir, false) is { } c) Trigger(c);
    }

    static int? FirstEnabled(Guid pid, int from, int dir)
    {
        var o = Lib.Presentation(pid)?.Ordered() ?? [];
        for (int i = from; i >= 0 && i < o.Count; i += dir) if (o[i].Slide.Enabled) return i;
        return null;
    }

    void ClearSlide() { Slide = null; slideKey = null; slideAdvance?.Stop(); }
    void ClearAnnouncement() { Announcement = null; announceKey = null; announcementMedia = null; announceAdvance?.Stop(); }

    // Media

    void PlayMedia(MediaRef m)
    {
        if (m.Kind is "audio" or "image" or "video" && !File.Exists(m.Path)) { Log($"{m.Name} isn't on this PC"); return; }
        if (m.Kind == "audio")
        {
            StopAudio();
            Playing? a = null;
            a = new(m, () => { if (Audio == a) { StopAudio(); Raise(); } });
            Audio = a;
            return;
        }
        if (m.Kind is not ("image" or "video" or "color")) { Log($"{m.Kind} media isn't available on Windows yet"); return; }
        if (m.ShowsSame(Media?.Ref)) return;            // a background shared by a run of slides keeps playing
        Retire(Media);
        Playing? p = null;
        p = new(m, () => { if (Media == p) { MediaTransition = ClearFade; StopMedia(); Raise(); } });
        Media = p;
    }

    void StopMedia() { Retire(Media); Media = null; }
    void StopAudio(double fade = 1) { Audio?.FadeAway(fade); Audio = null; MusicPlaylist = null; }
    void Retire(Playing? p) => p?.FadeAway(Math.Max(MediaTransition.Seconds, Lib.Show.Screens.Max(s => s.MediaTransition?.Seconds) ?? 0) + 0.2);

    // Music playlists. The next track is found when it is needed, so changes to a playlist count while it plays.

    /// The playlist playing now, and its track.
    public Guid? MusicPlaylist { get; private set; }
    public Guid? MusicTrack { get; private set; }
    int trackAt, misses;                                // misses: tracks in a row that wouldn't play
    readonly HashSet<Guid> heard = [];                  // this time through, for shuffle

    /// From `first`, or from the start (any track, when shuffled).
    public void PlayMusic(Guid id, Guid? first = null)
    {
        if (Lib.Show.AudioPlaylists.FirstOrDefault(p => p.Id == id) is not { Tracks.Count: > 0 } pl) return;
        MusicPlaylist = id; MusicTrack = null;
        trackAt = Math.Max(0, pl.Tracks.FindIndex(t => t.Id == first));
        misses = 0; heard.Clear();
        NextTrack(start: pl.Tracks.FirstOrDefault(t => t.Id == first));
        Raise();
    }

    MediaRef? TrackAfter(AudioPlaylist pl)
    {
        if (pl.Tracks.Count == 0) return null;
        if (pl.Shuffle)
        {
            var left = pl.Tracks.Where(t => !heard.Contains(t.Id)).ToList();
            if (left.Count == 0)
            {
                if (!pl.Loop) return null;
                heard.Clear();
                left = pl.Tracks.Where(t => t.Id != MusicTrack || pl.Tracks.Count == 1).ToList();
            }
            return left.Count == 0 ? null : left[Random.Shared.Next(left.Count)];
        }
        int i = pl.Tracks.FindIndex(t => t.Id == MusicTrack);
        i = i < 0 ? trackAt : i + 1;                    // a track taken out leaves the next one in its place
        return i < pl.Tracks.Count ? pl.Tracks[i] : pl.Loop ? pl.Tracks[0] : null;
    }

    /// With `playOut`, the last track of a playlist that doesn't loop is left to finish.
    void NextTrack(bool playOut = false, MediaRef? start = null)
    {
        if (Lib.Show.AudioPlaylists.FirstOrDefault(p => p.Id == MusicPlaylist) is not { } pl) { StopAudio(); return; }
        MediaRef? t;
        while (true)
        {
            t = start ?? TrackAfter(pl);
            start = null;
            if (t == null) { if (!playOut) StopAudio(Math.Max(1, pl.Crossfade)); return; }
            if (misses >= pl.Tracks.Count) { Log($"Nothing in {pl.Name} can be played"); StopAudio(); return; }
            MusicTrack = t.Id; trackAt = pl.Tracks.IndexOf(t); heard.Add(t.Id);
            if (File.Exists(t.Path)) break;
            Log($"{t.Name} isn't on this PC");
            misses++;
        }
        bool over = Audio is { Failed: false };
        Audio?.FadeAway(pl.Crossfade);
        Playing? p = null;
        p = new(t, () => { if (Audio == p) { misses = p!.Failed ? misses + 1 : 0; NextTrack(); Raise(); } }, true);
        if (over) p.FadeIn(pl.Crossfade);
        Audio = p;
    }

    /// Starts the next track while the one playing still has its crossfade to go.
    void CrossTracks()
    {
        if (MusicPlaylist == null || Audio is not { Paused: false, Left: { } left, Length: { } length } || Lib.Show.AudioPlaylists.FirstOrDefault(p => p.Id == MusicPlaylist) is not { } pl) return;
        if (left > Math.Min(pl.Crossfade, length / 2)) return;
        var was = Audio;
        misses = 0;
        NextTrack(playOut: true);
        if (Audio != was) Raise();
    }

    /// Clearing media always fades, whatever brings media in.
    static Transition ClearFade => new("dissolve", Math.Max(0.5, Lib.Show.MediaTransition.Kind == "cut" ? 0.6 : Lib.Show.MediaTransition.Seconds));

    // Following edits: the live slide and playlist item are found again by id, so the room stays on the same words.

    static (Guid, int)? KeyOf(Cue c)
    {
        var o = Lib.Presentation(c.PresentationID)?.Ordered();
        return o?.ElementAtOrDefault(c.Index) is { } ps ? (ps.Slide.Id, o.Take(c.Index).Count(x => x.Slide.Id == ps.Slide.Id)) : null;
    }

    static Cue? Follow(Cue? c, (Guid Id, int Occurrence)? key)
    {
        var o = Lib.Presentation(c?.PresentationID)?.Ordered() ?? [];
        if (c == null || o.Count == 0) return null;
        var hits = o.Where(x => x.Slide.Id == key?.Id).ToList();
        var hit = hits.ElementAtOrDefault(key?.Occurrence ?? 0) ?? hits.FirstOrDefault();
        return c with { Index = hit?.Index ?? Math.Clamp(c.Index, 0, o.Count - 1) };
    }

    public void LibraryChanged()
    {
        Slide = Follow(Slide, slideKey);
        Announcement = Follow(Announcement, announceKey);
        if (Slide is { PlaylistID: { } plid } s && Lib.Playlist(plid) is { } pl)
        {
            int i = pl.Items.FindIndex(x => x.Id == slideItem);
            Slide = s with { ItemIndex = i >= 0 ? i : ItemIndex(s.PresentationID, plid, null) };
        }
        Raise();
    }
}
