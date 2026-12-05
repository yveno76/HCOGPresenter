using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;

namespace CueScreens;

/// The library on disk, laid out as the Mac app does: show.json, one file per presentation in Presentations, and Media.
public class Store
{
    public static Store Shared { get; private set; } = null!;
    public static void Open(string root) { Shared = new Store(root); Shared.Load(); }

    public List<Presentation> Presentations { get; private set; } = [];
    public ShowConfig Show { get; private set; } = new();
    public string Root { get; }
    public string MediaDir => Path.Combine(Root, "Media");
    string PresentationsDir => Path.Combine(Root, "Presentations");
    string ShowFile => Path.Combine(Root, "show.json");
    string LockFile => Path.Combine(Root, ".cuescreens-open");

    /// Raised after any edit to the library.
    public event Action? Changed;
    public List<string> Problems { get; } = [];
    public bool ReadOnly { get; private set; }
    /// show.json couldn't be read. Nothing is saved until a backup is restored.
    public bool Damaged { get; private set; }
    public bool Unsaved => dirty.Count > 0 || showDirty;

    readonly Dictionary<Guid, string> fileNames = [];
    readonly HashSet<Guid> dirty = [];
    bool showDirty;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromSeconds(0.6) };
    /// What to put back: a presentation as it was (null for one that wasn't there), the show as it was, or both.
    record Step(Guid? Id, string? Presentation, string? Show, List<Step>? Parts = null);
    readonly Stack<Step> undo = new(), redo = new();

    Store(string root)
    {
        Root = root;
        saveTimer.Tick += (_, _) => SaveNow();
    }

    public static string DefaultRoot => Environment.GetEnvironmentVariable("CUESCREENS_LIBRARY") is { Length: > 0 } env ? env
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "HCOG Presenter");

    static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException;

    const string Unread = "show.json could not be read";

    // Loading

    void Load()
    {
        Directory.CreateDirectory(PresentationsDir);
        Directory.CreateDirectory(MediaDir);
        ReadOnly = !Lock();
        bool first = !File.Exists(ShowFile);
        if (first) { Show = Defaults.Show(); showDirty = true; }
        else
        {
            try { Show = Json.Read<ShowConfig>(RemapMedia(File.ReadAllText(ShowFile))); }
            catch (Exception e)
            {
                // Never write over a library that couldn't be read.
                Show = Defaults.Show();
                Damaged = !ReadOnly;
                ReadOnly = true;
                Problems.Add($"{Unread} ({e.Message}). Running on defaults; nothing will be saved." + (Damaged ? " In Edit, Backups can put it right." : ""));
            }
        }
        foreach (var f in Directory.GetFiles(PresentationsDir, "*.json"))
        {
            try
            {
                var p = Json.Read<Presentation>(RemapMedia(File.ReadAllText(f)));
                Presentations.Add(p);
                fileNames[p.Id] = Path.GetFileName(f);
            }
            catch (Exception e) { Problems.Add($"{Path.GetFileName(f)} could not be read and was left as it is: {e.Message}"); }
        }
        if (first && Presentations.Count == 0)
        {
            Presentations = Defaults.Presentations();
            foreach (var p in Presentations) dirty.Add(p.Id);
            Show.Playlists = Defaults.Playlists(Presentations);
        }
        Repair();
        Sort();
        SaveNow();
    }

    void Repair()
    {
        var d = Defaults.Show();
        if (Show.Themes.Count == 0) Show.Themes = d.Themes;
        if (Show.Screens.Count == 0) Show.Screens = d.Screens;
        if (Show.Looks.Count == 0) Show.Looks = [new Look { Name = "Service" }];
        if (Show.Looks.All(l => l.Id != Show.LookID)) Show.LookID = Show.Looks[0].Id;
        if (Show.StageLayouts.Count == 0) Show.StageLayouts = d.StageLayouts;
        Show.ShowProfile ??= ShowMode.Everything();                     // the Mac app always writes one
    }

    /// Media paths are absolute. One into another computer's copy of this library (a Mac's /Users/.../Media/loop.mp4)
    /// is pointed at the same file in this library's Media folder, when it is here.
    string RemapMedia(string json) => Regex.Replace(json, @"""path""\s*:\s*""((?:[^""\\]|\\.)*)""", m =>
    {
        var path = JsonSerializer.Deserialize<string>("\"" + m.Groups[1].Value + "\"")!.Replace('\\', '/');
        int i = path.IndexOf("/Media/", StringComparison.Ordinal);
        if (i < 0 || File.Exists(path)) return m.Value;
        var mine = Path.Combine(MediaDir, path[(i + 7)..]).Replace('\\', '/');
        return File.Exists(mine) ? "\"path\": " + JsonSerializer.Serialize(mine, Json.Options) : m.Value;
    });

    static double UnixNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    /// The same lock file the Mac app uses, so two computers sharing a folder don't write over each other.
    /// False when the operator chooses to open it without saving.
    bool Lock()
    {
        if (OtherHolder() is { } host && App.Interactive && MessageBox.Show(
                $"This library is open on {host}.\n\nIf both save, one will write over the other's changes.\n\n" +
                "Yes: open it here without saving.\nNo: open it anyway.",
                App.Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) return false;
        Touch();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        t.Tick += (_, _) => Touch();
        t.Start();
        return true;
    }

    string? OtherHolder()
    {
        try
        {
            if (!File.Exists(LockFile)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(LockFile));
            var e = doc.RootElement;
            var host = e.GetProperty("host").GetString();
            if (host != Environment.MachineName) return UnixNow - e.GetProperty("at").GetDouble() < 180 ? host : null;
            int pid = e.GetProperty("pid").GetInt32();
            using var me = Process.GetCurrentProcess();
            return pid != me.Id && Process.GetProcessesByName(me.ProcessName).Any(p => p.Id == pid) ? "another copy of the app on this PC" : null;
        }
        catch (Exception e) when (IsFileError(e) || e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    void Touch()
    {
        try { File.WriteAllText(LockFile, JsonSerializer.Serialize(new { host = Environment.MachineName, pid = Environment.ProcessId, at = UnixNow })); }
        catch (Exception e) when (IsFileError(e)) { }
    }

    public void Close()
    {
        SaveNow();
        if (ReadOnly) return;
        try { File.Delete(LockFile); } catch (Exception e) when (IsFileError(e)) { }
    }

    // Lookups

    public Presentation? Presentation(Guid? id) => id == null ? null : Presentations.FirstOrDefault(p => p.Id == id);
    public Playlist? Playlist(Guid? id) => id == null ? null : Show.Playlists.FirstOrDefault(p => p.Id == id);
    public Theme? Theme(Guid? id) => id == null ? null : Show.Themes.FirstOrDefault(t => t.Id == id);
    public Theme DefaultTheme => Show.Themes[0];

    /// The theme a presentation is drawn with, with its own animation for the words.
    public Theme ThemeFor(Presentation p) => p.Build?.Case switch { "off" => BaseTheme(p).With(null), "own" => BaseTheme(p).With(p.Build.As<TextAnimation>()), _ => BaseTheme(p) };
    /// A presentation's own theme, else its type's, else the first.
    public Theme BaseTheme(Presentation p) => Theme(p.ThemeID)
        ?? (Show.TypeThemes?.TryGetValue(p.Kind, out var id) == true ? Theme(id) : null) ?? DefaultTheme;
    public Look CurrentLook => Show.Looks.FirstOrDefault(l => l.Id == Show.LookID) ?? Show.Looks[0];

    /// The service to open on: the next one coming up, else the latest.
    public Playlist? CurrentPlaylist
    {
        get
        {
            var dated = Show.Playlists.Where(p => p.Date != null).ToList();
            return dated.Where(p => p.Date >= DateTime.Today).MinBy(p => p.Date) ?? dated.MaxBy(p => p.Date) ?? Show.Playlists.LastOrDefault();
        }
    }

    // Editing. Every edit is one undo step.

    public void Edit(Presentation p, Action change)
    {
        var before = Json.Write(p);
        change();
        Did(new(p.Id, before, null));
        Touched(p);
    }

    void Touched(Presentation p)
    {
        p.Modified = DateTime.Now;
        dirty.Add(p.Id);
        Sort();
        Notify();
    }

    void Replace(Presentation p)
    {
        Presentations.RemoveAll(x => x.Id == p.Id);
        Presentations.Add(p);
        Touched(p);
    }

    /// One made or changed somewhere else, so it isn't a step the operator can undo.
    public void Receive(Presentation p) => Replace(p);

    public void Add(Presentation p)
    {
        Presentations.Add(p);
        Did(new(p.Id, null, null));
        Touched(p);
    }

    public void Delete(Presentation p)
    {
        var show = Json.Write(Show);
        var copy = Json.Write(p);
        Remove(p.Id);
        Did(new(p.Id, copy, show));
    }

    void Remove(Guid id)
    {
        Presentations.RemoveAll(p => p.Id == id);
        foreach (var pl in Show.Playlists) pl.Items.RemoveAll(i => i.PresentationID == id);
        dirty.Remove(id);
        if (!ReadOnly && fileNames.Remove(id, out var name))
        {
            // To the Recycle Bin, so a mistake can be put right in Explorer too.
            try { FileSystem.DeleteFile(Path.Combine(PresentationsDir, name), UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin); }
            catch (Exception e) when (IsFileError(e) || e is OperationCanceledException) { Problems.Add(e.Message); }
        }
        showDirty = true;
        Notify();
    }

    public void EditShow(Action<ShowConfig> change, bool undoable = true)
    {
        var before = undoable ? Json.Write(Show) : null;
        change(Show);
        if (before != null) Did(new(null, null, before));
        showDirty = true;
        Notify();
    }

    /// Undo never changes which outputs are open or the live look, so the room's screens stay as they are, or whether
    /// the remote is on.
    void RestoreShow(string before)
    {
        var s = Json.Read<ShowConfig>(before);
        if (s.Looks.Any(l => l.Id == Show.LookID)) s.LookID = Show.LookID;
        foreach (var sc in s.Screens)
        {
            var now = Show.Screens.FirstOrDefault(x => x.Id == sc.Id);
            sc.Output = now?.Output ?? SwiftEnum.Of("none");
            sc.Enabled = now?.Enabled ?? sc.Enabled;
        }
        s.Control = Show.Control;
        Show = s;
        showDirty = true;
        Notify();
    }

    void Did(Step s) { if (together != null) together.Add(s); else { undo.Push(s); redo.Clear(); } }

    List<Step>? together;
    bool quiet;

    /// Many edits as one undo step, with the windows brought up to date once at the end.
    public void AsOne(Action edits)
    {
        var steps = together = [];
        try { Quietly(edits); }
        finally
        {
            together = null;
            if (steps.Count > 0) Did(new(null, null, null, steps));
        }
    }
    void Quietly(Action edits)
    {
        quiet = true;
        try { edits(); }
        finally { quiet = false; Notify(); }
    }

    public void Undo() { if (undo.TryPop(out var s)) redo.Push(PutBack(s)); }
    public void Redo() { if (redo.TryPop(out var s)) undo.Push(PutBack(s)); }

    /// Returns the step that takes it back again.
    Step PutBack(Step s)
    {
        if (s.Parts is { } parts)
        {
            var taken = new List<Step>();
            Quietly(() => { foreach (var p in Enumerable.Reverse(parts)) taken.Add(PutBack(p)); });
            return new(null, null, null, taken);
        }
        var back = new Step(s.Id, Presentation(s.Id) is { } now ? Json.Write(now) : null, s.Show == null ? null : Json.Write(Show));
        if (s.Presentation != null) Replace(Json.Read<Presentation>(s.Presentation));
        else if (s.Id is { } id) Remove(id);
        if (s.Show != null) RestoreShow(s.Show);
        return back;
    }

    // Backups

    /// A backup's contents, with the names of the presentation files in it that can't be read.
    public record Copy(string Show, List<Presentation> Presentations, List<string> Unreadable);

    public Copy ReadCopy(string folder)
    {
        var show = RemapMedia(File.ReadAllText(Path.Combine(folder, "show.json")));
        Json.Read<ShowConfig>(show);
        var copy = new Copy(show, [], []);
        foreach (var f in Directory.GetFiles(Path.Combine(folder, "Presentations"), "*.json"))
        {
            try { copy.Presentations.Add(Json.Read<Presentation>(RemapMedia(File.ReadAllText(f)))); }
            catch (Exception e) when (!IsFileError(e)) { copy.Unreadable.Add(Path.GetFileName(f)); }
        }
        return copy;
    }

    /// Makes the library the same as the copy, as one undo step. Outputs, the live look and the remote stay as they are.
    public void PutInPlace(Copy copy)
    {
        if (Damaged) { Damaged = ReadOnly = false; Problems.RemoveAll(p => p.StartsWith(Unread)); }
        // The show is in the step twice because taking presentations out also takes them out of the services: the first
        // one put back keeps the services whole for redo, and the last one leaves them whole.
        var show = new Step(null, null, Json.Write(Show));
        var steps = new List<Step> { show };
        Quietly(() =>
        {
            var keep = copy.Presentations.Select(p => p.Id).ToHashSet();
            foreach (var p in Presentations.Where(p => !keep.Contains(p.Id) && !copy.Unreadable.Contains(fileNames.GetValueOrDefault(p.Id, ""), StringComparer.OrdinalIgnoreCase)).ToList())
            {
                steps.Add(new(p.Id, Json.Write(p), null));
                Remove(p.Id);
            }
            foreach (var p in copy.Presentations.DistinctBy(p => p.Id))
            {
                var now = Presentation(p.Id) is { } had ? Json.Write(had) : null;
                if (now == Json.Write(p)) continue;
                steps.Add(new(p.Id, now, null));
                Replace(p);
            }
            RestoreShow(copy.Show);
            Repair();
        });
        steps.Add(show);
        Did(new(null, null, null, steps));
        SaveNow();
    }

    void Sort() => Presentations.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));

    void Notify()
    {
        if (quiet) return;
        if (!ReadOnly) { saveTimer.Stop(); saveTimer.Start(); }
        Live.Shared?.LibraryChanged();
        Changed?.Invoke();
    }

    // Saving

    string FileName(Presentation p)
    {
        var b = string.Concat(p.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim().Trim('.');
        if (b == "" || Regex.IsMatch(b, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)) b = "Untitled " + b;
        if (b.Length > 80) b = b[..80];
        b = b.Trim();
        var taken = fileNames.Where(f => f.Key != p.Id).Select(f => f.Value.ToLowerInvariant()).ToHashSet();
        for (int n = 1; ; n++)
        {
            var name = n == 1 ? b + ".json" : $"{b} {n}.json";
            if (!taken.Contains(name.ToLowerInvariant())) return name;
        }
    }

    /// Written beside the old file and swapped in, so a full disk or a crash never leaves half a file.
    static void WriteSafely(string file, string text)
    {
        var tmp = file + ".tmp";
        try { File.WriteAllText(tmp, text); File.Move(tmp, file, true); }
        catch
        {
            try { File.Delete(tmp); } catch (Exception e) when (IsFileError(e)) { }
            throw;
        }
    }

    /// What fails to save is kept and tried again at the next save.
    public void SaveNow()
    {
        saveTimer.Stop();
        if (ReadOnly) { dirty.Clear(); showDirty = false; return; }
        foreach (var id in dirty.ToList())
        {
            if (Presentation(id) is not { } p) { dirty.Remove(id); continue; }
            try
            {
                var name = FileName(p);
                WriteSafely(Path.Combine(PresentationsDir, name), Json.Write(p));
                if (fileNames.TryGetValue(id, out var old) && !old.Equals(name, StringComparison.OrdinalIgnoreCase)) File.Delete(Path.Combine(PresentationsDir, old));
                fileNames[id] = name;
                dirty.Remove(id);
            }
            catch (Exception e) when (IsFileError(e)) { Failed(p.Name, e); }
        }
        if (!showDirty) return;
        try { WriteSafely(ShowFile, Json.Write(Show)); showDirty = false; }
        catch (Exception e) when (IsFileError(e)) { Failed("show.json", e); }
    }

    void Failed(string what, Exception e)
    {
        Problems.Add($"{what} could not be saved: {e.Message}");
        Live.Shared?.Raise();
    }
}

/// The starter library, the same as the Mac app's.
public static class Defaults
{
    static Guid Id(string tail) => Guid.Parse("5E0F4C1A-" + tail);
    public static readonly Guid Lyrics = Id("0001-4000-8000-000000000001"), LowerThird = Id("0001-4000-8000-000000000002"), Message = Id("0001-4000-8000-000000000003");
    public static readonly Guid Audience = Id("0002-4000-8000-000000000001"), Stream = Id("0002-4000-8000-000000000002"), Stage = Id("0002-4000-8000-000000000003");
    static readonly Guid Countdown = Id("0003-4000-8000-000000000001"), Clock = Id("0003-4000-8000-000000000002");

    public static ShowConfig Show()
    {
        var service = new Look { Name = "Service", Screens = { [Stream] = new() { Layers = ["slide", "props", "messages"], ThemeID = LowerThird } } };
        var lyricsOnly = new Look
        {
            Name = "Lyrics only",
            Screens = { [Audience] = new() { Layers = ["slide", "messages"] }, [Stream] = new() { Layers = ["slide"], ThemeID = LowerThird } },
        };
        var pre = new Look { Name = "Pre-service", Screens = { [Stream] = new() { Layers = ["media", "announcements"] } } };
        var band = new StageLayout
        {
            Name = "Band",
            Items = [
                new() { Kind = "currentText", Box = new(40, 40, 1180, 640), Size = 72 },
                new() { Kind = "nextText", Box = new(40, 700, 1180, 340), Size = 48, Color = RGBA.Refresh },
                new() { Kind = "groupName", Box = new(1260, 40, 620, 100), Size = 54, Color = RGBA.Refresh },
                new() { Kind = "nextGroup", Box = new(1260, 150, 620, 80), Size = 38, Color = RGBA.Grey },
                new() { Kind = "clock", Box = new(1260, 260, 620, 140), Size = 96 },
                new() { Kind = "timer", Box = new(1260, 420, 620, 140), Size = 96, Color = RGBA.Refresh, TimerID = Countdown },
                new() { Kind = "stageMessage", Box = new(1260, 600, 620, 440), Size = 54, Color = RGBA.Refresh }],
        };
        return new()
        {
            Themes = [
                new() { Id = Lyrics, Name = "Worship Lyrics", Background = RGBA.Clear },
                new() { Id = LowerThird, Name = "Lower Third", Text = new() { Size = 58, VAlign = "bottom" }, TextBox = new(160, 760, 1600, 250), Background = RGBA.Clear },
                new() { Id = Message, Name = "Sermon", Text = new() { Size = 76, HAlign = "leading", Weight = 800 }, Background = RGBA.Midnight }],
            TypeThemes = new() { ["song"] = Lyrics, ["message"] = Message, ["announcement"] = Message, ["scripture"] = Message, ["other"] = Lyrics },
            Screens = [
                new() { Id = Audience, Name = "Front Screens" },
                new() { Id = Stream, Name = "Stream" },
                new() { Id = Stage, Name = "Stage", Role = "stage", StageLayoutID = band.Id }],
            Looks = [service, lyricsOnly, pre],
            LookID = service.Id,
            StageLayouts = [band],
            Timers = [new() { Id = Countdown, Name = "Service Countdown" }, new() { Id = Clock, Name = "Service Clock", Kind = "elapsed" }],
            Messages = [
                new() { Name = "Parent Page", Template = "Parent of {Child}, please come to the kids check in" },
                new() { Name = "Vehicle", Template = "{Message=Owner of a }" }],
            Props = [new() { Name = "Corner Bug", Elements = [new() {
                Text = "LIVE", Box = new(1680, 60, 180, 70), Fill = RGBA.Refresh, CornerRadius = 12,
                Style = new() { Size = 34, Weight = 800, Color = RGBA.Midnight, Shadow = false } }] }],
            Macros = [
                new() { Name = "Walk-in", Actions = [SwiftEnum.Of("setLook", pre.Id), SwiftEnum.Of("clear", "slide"), SwiftEnum.Of("startTimer", Countdown)] },
                new() { Name = "Service", Color = RGBA.Grey, Actions = [SwiftEnum.Of("setLook", service.Id), SwiftEnum.Of("clear", "announcements"), SwiftEnum.Of("startTimer", Clock)] },
                new() { Name = "Clear all", Color = RGBA.Grey, Actions = [SwiftEnum.Of("clearAll")] }],
        };
    }

    public static List<Presentation> Presentations()
    {
        var welcome = new Presentation
        {
            Name = "Welcome", Kind = "announcement", Loops = true,
            Groups = [SlideGroup.Of("Announcements", "Title", Slide.Of("Welcome home", "Welcome"),
                Slide.Of("Connect Card\nScan the code on your seat", "Connect"), Slide.Of("Kids check in opens 20 minutes before service", "Kids"))],
        };
        foreach (var s in welcome.Groups[0].Slides) s.AutoAdvance = 8;
        return [
            new() { Name = "Amazing Grace", Ccli = new() { SongNumber = "22025", Author = "John Newton", Publisher = "Public Domain", CopyrightYear = "1779" }, Groups = LyricParser.Parse("""
                [Verse 1]
                Amazing grace how sweet the sound
                That saved a wretch like me

                I once was lost but now am found
                Was blind but now I see

                [Verse 2]
                'Twas grace that taught my heart to fear
                And grace my fears relieved

                How precious did that grace appear
                The hour I first believed

                [Verse 3]
                Through many dangers toils and snares
                I have already come

                'Tis grace hath brought me safe thus far
                And grace will lead me home

                [Verse 4]
                When we've been there ten thousand years
                Bright shining as the sun

                We've no less days to sing God's praise
                Than when we'd first begun
                """) },
            new() { Name = "Holy, Holy, Holy", Ccli = new() { SongNumber = "1156", Author = "Reginald Heber, John Bacchus Dykes", Publisher = "Public Domain", CopyrightYear = "1826" }, Groups = LyricParser.Parse("""
                [Verse 1]
                Holy, holy, holy! Lord God Almighty!
                Early in the morning our song shall rise to Thee

                Holy, holy, holy! Merciful and mighty!
                God in three Persons, blessed Trinity!

                [Verse 2]
                Holy, holy, holy! All the saints adore Thee
                Casting down their golden crowns around the glassy sea

                Cherubim and seraphim falling down before Thee
                Which wert, and art, and evermore shalt be

                [Verse 3]
                Holy, holy, holy! Lord God Almighty!
                All Thy works shall praise Thy name in earth and sky and sea

                Holy, holy, holy! Merciful and mighty!
                God in three Persons, blessed Trinity!
                """) },
            new() { Name = "Doxology", Groups = LyricParser.Parse("""
                [Verse]
                Praise God from whom all blessings flow
                Praise Him all creatures here below

                Praise Him above ye heavenly host
                Praise Father, Son and Holy Ghost

                [Tag]
                Amen, amen
                """) },
            welcome,
            new() { Name = "Sermon", Kind = "message", Groups = [
                SlideGroup.Of("Title", "Title", Slide.Of("Grace That Leads Us Home", "Title")),
                SlideGroup.Of("Scripture", "Scripture", Slide.Of("For it is by grace you have been saved, through faith\n\nEphesians 2:8", "Ephesians 2:8")),
                SlideGroup.Of("Point 1", "Point", Slide.Of("Grace finds us")),
                SlideGroup.Of("Point 2", "Point", Slide.Of("Grace keeps us"))] }];
    }

    public static List<Playlist> Playlists(List<Presentation> ps)
    {
        PlaylistItem H(string s) => new() { Kind = SwiftEnum.Of("header", s) };
        PlaylistItem P(string s) => new() { Kind = SwiftEnum.Of("presentation", ps.First(p => p.Name == s).Id) };
        return [new() { Name = "Sunday", Date = DateTime.Now, Items = [
            H("Pre-service"), P("Welcome"), H("Worship"), P("Holy, Holy, Holy"), P("Amazing Grace"), H("Message"), P("Sermon"), H("Response"), P("Doxology")] }];
    }
}
