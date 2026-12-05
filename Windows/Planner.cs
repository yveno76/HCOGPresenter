using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Data;

namespace CueScreens;

/// Brings in the services a church publishes in its own web planner, with the songs written there. The planner is only
/// read. Where it is and its key are kept on this PC alone, never in the library, so a copied library connects to nothing.
public class Planner : INotifyPropertyChanged
{
    public static Planner Shared { get; } = new();

    record Item(string T, string Name, int SongId, string Ref, string Tr, string Who, string Color);
    record Plan(string Id, string Date, string Title, string Start, int Req, List<Item> Items);
    record Group(string Name, List<List<string>> Slides);
    record Song(int Id, int Rev, string Name, List<Group> Groups);
    record Answer(List<Plan> Plans, List<Song> Songs);
    /// A file of the copy. The same contents can be in two places, so it is known by both.
    record Copy(string P, string S, long N) { public string Key => P + "|" + S; }
    record Copies(List<Copy> Files);
    /// What was made from a plan, kept with the service so a change made here can be told from one made there.
    record Made(int Req, List<Guid> Items);
    const string Mark = "planner";

    static readonly JsonSerializerOptions plain = new(JsonSerializerDefaults.Web);
    // The key is only ever sent to the address typed.
    static readonly HttpClient web = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 70 << 20 };
    static Store Lib => Store.Shared;

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Status { get; private set; } = "Off";
    void Say(string s) { if (s == Status) return; Status = s; PropertyChanged?.Invoke(this, new(nameof(Status))); }
    public void Show(System.Windows.Controls.TextBlock t) => t.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(Status)) { Source = this });

    /// The planner's folder. Only an encrypted address, as the key goes with every request.
    public static Uri? Address(string s)
    {
        s = s.Trim().TrimEnd('/');
        return Uri.TryCreate((s.Contains("://") ? s : "https://" + s) + "/", UriKind.Absolute, out var u) && u.Host != "" && (u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback) && u.Query == "" ? u : null;
    }

    CancellationTokenSource? running;
    /// When the planner's copy of ProPresenter was last looked at for new songs, and what came of it.
    DateTime looked;
    string brought = "";
    readonly SemaphoreSlim copying = new(1, 1);
    public static TimeSpan LookEvery = TimeSpan.FromMinutes(10);
    /// Makes every service again, for songs that have arrived since.
    bool again;

    public void Apply()
    {
        Stop();
        if (Address(NetAccess.Shared.PlannerAddress) is not { } at || NetAccess.Shared.PlannerAddress == "") return;
        running = new();
        (looked, brought) = (DateTime.MinValue, "");
        Say("Connecting to " + at.Host);
        _ = Run(at, NetAccess.Shared.PlannerKey(), running.Token);
    }

    public void Stop() { running?.Cancel(); running = null; Say("Off"); }

    async Task Run(Uri at, string key, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            int wait = 15;
            try
            {
                var a = JsonSerializer.Deserialize<Answer>(await Get(at, "presenter.php", key, ct), plain);
                if (a?.Plans == null) throw new JsonException();
                ct.ThrowIfCancellationRequested();
                if (DateTime.UtcNow - looked > LookEvery)
                {
                    looked = DateTime.UtcNow;
                    try
                    {
                        var (n, t) = await BringSongs(at, key, ct);
                        var what = string.Join(" and ", new[] { n > 0 ? $"{n} {(n == 1 ? "song" : "songs")}" : "", t > 0 ? $"{t} {(t == 1 ? "theme" : "themes")}" : "" }.Where(x => x != ""));
                        if (what != "") brought = $" {what} came from the planner's copy of ProPresenter.";
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested && (IsExpected(e) || e is FormatException)) { brought = " The planner's copy of ProPresenter couldn't be read: " + (e is IOException && e.InnerException == null ? e.Message : Why(e, at)); }
                }
                var later = Take(a);
                Say($"Connected to {at.Host}. {a.Plans.Count} published {(a.Plans.Count == 1 ? "service" : "services")}." + brought + (later ? " A change waits until its service or song is off the screens." : ""));
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                wait = 60;
                Say(Why(e, at));
                if (!IsExpected(e)) Live.Shared.Log("Planner: " + e);
            }
            catch (OperationCanceledException) { return; }
            try { await Task.Delay(TimeSpan.FromSeconds(wait), ct); } catch (OperationCanceledException) { return; }
        }
    }

    static bool IsExpected(Exception e) => e is HttpRequestException or OperationCanceledException or JsonException or IOException or UnauthorizedAccessException;
    static string Why(Exception e, Uri at) => e switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized } => "The planner refused the sync key.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => $"{at.Host} answers, but hasn't got presenter.php yet. Upload it next to the planner's api.php.",
        HttpRequestException { StatusCode: { } c } => $"{at.Host} answered {(int)c}.",
        JsonException => $"{at.Host} answered, but not as the planner does.",
        HttpRequestException or OperationCanceledException => $"{at.Host} can't be reached. It is tried again every minute.",
        _ => e.Message,
    };

    static async Task<byte[]> Get(Uri at, string path, string key, CancellationToken ct)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, new Uri(at, path));
        ask.Headers.Add("Authorization", "Bearer " + key);
        ask.Headers.Add("X-Sync-Key", key);
        using var r = await web.SendAsync(ask, ct);
        if (r.StatusCode != HttpStatusCode.OK) throw new HttpRequestException(null, null, r.StatusCode);
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    // What arrived

    /// The same thing in the planner is always the same id here.
    static Guid Id(string what) => new(SHA256.HashData(Encoding.UTF8.GetBytes("planner " + what)).AsSpan(0, 16));
    static T? Kept<T>(Rec r) where T : class => r.Extra?.TryGetValue(Mark, out var v) == true ? v.Deserialize<T>(plain) : null;
    static void Keep<T>(Rec r, T v) => (r.Extra ??= [])[Mark] = JsonSerializer.SerializeToElement(v, plain);

    static string Words(Song s) => string.Join("\n\n", (s.Groups ?? []).Select((g, i) =>
        $"[{(string.IsNullOrWhiteSpace(g.Name) ? $"Verse {i + 1}" : g.Name.Trim())}]\n" + string.Join("\n\n", (g.Slides ?? []).Select(l => string.Join("\n", l)))));

    /// Returns whether something waits, so nothing changes under a slide the room is looking at.
    bool Take(Answer a)
    {
        bool later = false, all = again;
        again = false;
        var live = Live.Shared.Slide;
        var songs = (a.Songs ?? []).ToDictionary(s => s.Id);
        foreach (var s in songs.Values)
        {
            if (Lib.Presentation(Id($"song {s.Id}")) is not { } p || Kept<int[]>(p) is [var rev] && rev == s.Rev) continue;
            if (live?.PresentationID == p.Id) { later = true; continue; }
            var fresh = Json.Copy(p);
            fresh.Name = s.Name;
            // The look and notes given to its slides here stay.
            LyricParser.Merge(fresh, Words(s), 0);
            Keep(fresh, new[] { s.Rev });
            Lib.Receive(fresh);
        }
        foreach (var plan in a.Plans ?? [])
        {
            var id = Id("plan " + plan.Id);
            var old = Lib.Playlist(id);
            var made = old == null ? null : Kept<Made>(old);
            if (!all && made?.Req == plan.Req) continue;
            if (old != null && live?.PlaylistID == id) { later = true; again |= all; continue; }
            var items = new List<PlaylistItem>();
            foreach (var it in plan.Items ?? [])
            {
                var what = $"{plan.Id} {it.T} {it.SongId} {it.Name} {it.Ref}";
                int n = 0;
                while (items.Any(x => x.Id == Id($"{what} {n}"))) n++;
                var mine = Id($"{what} {n}");
                var kind = Kind(it, songs);
                items.Add(new() { Id = mine, Kind = kind, Color = RGBA.Hex(it.Color ?? ""), ArrangementID = old?.Items.FirstOrDefault(x => x.Id == mine && x.PresentationID == (kind.Case == "presentation" ? kind.Id() : null))?.ArrangementID });
            }
            var ours = items.Select(i => i.Id).ToList();
            // What the operator added here stays after the item it followed.
            for (int i = 0; i < (old?.Items.Count ?? 0); i++)
                if (made?.Items.Contains(old!.Items[i].Id) != true && !ours.Contains(old!.Items[i].Id))
                    items.Insert(i == 0 ? 0 : items.FindIndex(x => x.Id == old.Items[i - 1].Id) is >= 0 and var at ? at + 1 : items.Count, old.Items[i]);
            Lib.EditShow(s =>
            {
                if (old == null) s.Playlists.Add(old = new() { Id = id });
                old.Name = $"{plan.Date} {plan.Title}".Trim();
                old.Date = DateTime.TryParse($"{plan.Date} {plan.Start}", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : old.Date;
                old.Items = items;
                Keep(old, new Made(plan.Req, ours));
            }, false);
            Live.Shared.Log($"Planner: {plan.Date} {plan.Title} came in");
        }
        return later;
    }

    static SwiftEnum Kind(Item it, Dictionary<int, Song> songs)
    {
        var name = (it.Name ?? "").Trim();
        if (it.T == "header") return SwiftEnum.Of("header", name + (string.IsNullOrWhiteSpace(it.Who) ? "" : $" · {it.Who.Trim()}"));
        if (it.T == "reading" && name == "") name = it.Ref ?? "";
        if (it.T is "song" or "reading")
        {
            var mine = Id($"song {it.SongId}");
            // Exactly the same name: a song and its translation may differ only in brackets.
            bool Same(Presentation x) => name != "" && (x.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase) || x.Name.Equals(ProPresenter.CleanTitle(name), StringComparison.CurrentCultureIgnoreCase));
            // One the library already has, such as one brought over from ProPresenter, comes before making another.
            var p = it.SongId > 0 ? Lib.Presentation(mine) : null;
            p ??= Lib.Presentations.FirstOrDefault(Same);
            if (p == null && it.T == "song" && songs.TryGetValue(it.SongId, out var s) && LyricParser.Parse(Words(s)) is { Count: > 0 } groups)
            {
                p = new() { Id = mine, Name = s.Name, Groups = groups };
                Keep(p, new[] { s.Rev });
                Lib.Receive(p);
            }
            if (p == null && it.T == "reading" && it.Tr == "KJV")
                try
                {
                    p = Bible.Kjv.ToPresentation(Bible.Kjv.Passages(it.Ref ?? ""));
                    if (Lib.Presentations.FirstOrDefault(x => x.Name == p.Name) is { } here) p = here; else Lib.Receive(p);
                }
                catch (FormatException) { p = null; }
            if (p != null) return SwiftEnum.Of("presentation", p.Id);
            return SwiftEnum.Of("placeholder", $"{name}{(it.T == "reading" && !string.IsNullOrWhiteSpace(it.Tr) ? $" ({it.Tr})" : "")} - not in this library");
        }
        return SwiftEnum.Of("placeholder", name);
    }

    // The church's ProPresenter songs

    static bool IsSong(Copy f) => f.P.StartsWith("Libraries/") && ProPresenter.Extensions.Contains(Path.GetExtension(f.P).ToLowerInvariant());
    /// The pictures songs show and the themes, which stay in the library's own Media folder.
    static bool IsKept(Copy f) => f.P.StartsWith("Themes/") || f.P.StartsWith("Media/") && MediaRef.From(f.P) is { Kind: "image" };
    static bool IsPart(Copy f) => IsSong(f) || IsKept(f);
    static async Task<List<Copy>> Listed(Uri at, string key, CancellationToken ct) =>
        JsonSerializer.Deserialize<Copies>(await Get(at, "api.php?r=backup_list", key, ct), plain)?.Files ?? [];
    static string Folder() => Path.Combine(Path.GetTempPath(), "HCOG Presenter restore " + Guid.NewGuid().ToString("N"));
    static void Clear(string folder) { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// Writes the files into the folder, each where its path puts it and nowhere outside.
    static async Task Fetch(Uri at, string key, IEnumerable<Copy> files, string folder, CancellationToken ct)
    {
        var list = files.ToList();
        if (new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace < list.Sum(f => f.N) + (50 << 20)) throw new IOException("There isn't enough free space on this PC.");
        foreach (var f in list)
        {
            var root = IsKept(f) ? ProPresenter.Kept : folder;
            var to = Path.GetFullPath(Path.Combine(root, f.P));
            if (!to.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) || f.P.Contains(':')) continue;
            var data = await Get(at, "api.php?r=backup_get&sha=" + Uri.EscapeDataString(f.S), key, ct);
            if (!Convert.ToHexString(SHA256.HashData(data)).Equals(f.S, StringComparison.OrdinalIgnoreCase)) throw new IOException($"{f.P} arrived damaged. Try again.");
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            await File.WriteAllBytesAsync(to, data, ct);
        }
    }

    static string[] KeptThemes() => Directory.Exists(Path.Combine(ProPresenter.Kept, "Themes")) ? [Path.Combine(ProPresenter.Kept, "Themes")] : [];

    /// Brings in the songs, pictures and themes of the planner's copy that this PC hasn't had yet, the songs a few at a
    /// time. One already here by name isn't doubled or changed, and one deleted here doesn't come back.
    async Task<(int Songs, int Themes)> BringSongs(Uri at, string key, CancellationToken ct)
    {
        await copying.WaitAsync(ct);
        try
        {
            var seen = NetAccess.Shared.PlannerCopied.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var all = (await Listed(at, key, ct)).Where(IsPart).ToList();
            int themes = 0;
            // Pictures first, so the songs find them. A theme comes whole when any of it is new.
            var kept = all.Where(f => IsKept(f) && !seen.Contains(f.Key)).ToList();
            if (kept.Count > 0)
            {
                Say($"Bringing in {kept.Count} pictures and theme files from the planner's copy of ProPresenter.");
                await Fetch(at, key, kept, ProPresenter.Kept, ct);
                if (kept.Any(f => f.P.StartsWith("Themes/")) && KeptThemes() is { Length: > 0 } t) themes = (await Importer.Run(t)).Themes.Count;
                seen.UnionWith(kept.Select(f => f.Key));
                NetAccess.SaveCopied(seen);
            }
            var files = all.Where(f => IsSong(f) && !seen.Contains(f.Key)).ToList();
            int added = 0;
            for (int i = 0; i < files.Count; i += 100)
            {
                var some = files.Skip(i).Take(100).ToList();
                if (files.Count > 100) Say($"Bringing in the songs of the planner's copy of ProPresenter: {i} of {files.Count}.");
                var folder = Folder();
                try
                {
                    await Fetch(at, key, some, folder, ct);
                    ct.ThrowIfCancellationRequested();
                    added += (await Importer.Run([folder])).Added.Count;
                }
                finally { Clear(folder); }
                seen.UnionWith(some.Select(f => f.Key));
                NetAccess.SaveCopied(seen);
            }
            // Services that were waiting for these songs get them.
            if (added > 0) again = true;
            return (added, themes);
        }
        finally { copying.Release(); }
    }

    /// The planner keeps a copy of the ProPresenter library. This brings all its songs and services in here, deleted ones too.
    public async Task<Importer.Result> Restore()
    {
        if (Address(NetAccess.Shared.PlannerAddress) is not { } at) throw new IOException("Connect to the planner first.");
        var key = NetAccess.Shared.PlannerKey();
        var folder = Folder();
        await copying.WaitAsync();
        try
        {
            var files = (await Listed(at, key, default)).Where(f => f.P == "Playlists/Library" || IsPart(f)).ToList();
            if (!files.Any(IsSong)) throw new IOException("The planner has no copy of a ProPresenter library.");
            // Pictures first, so the songs find them.
            await Fetch(at, key, files.OrderByDescending(IsKept), folder, default);
            var r = await Importer.Run([folder, .. KeptThemes()]);
            NetAccess.SaveCopied(NetAccess.Shared.PlannerCopied.Concat(files.Where(IsPart).Select(f => f.Key)));
            // Services that were waiting for these songs get them.
            again = true;
            return r;
        }
        catch (Exception e) when (IsExpected(e) && e is not IOException) { throw new IOException(Why(e, at), e); }
        finally { Clear(folder); copying.Release(); }
    }
}
