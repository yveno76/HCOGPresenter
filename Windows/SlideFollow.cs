using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Data;

namespace CueScreens;

/// Four times a second, asks something else which slide it has up and puts the same one up here when the library has it.
/// The other side is only read. When it clears its slide, the one put up for it comes down.
public abstract class SlideFollow : INotifyPropertyChanged
{
    /// Thrown to look for it afresh.
    protected class Lost(string why) : InvalidOperationException(why);

    /// Where it was found; or what to tell the operator, and how long to wait before looking again (0 is never).
    protected record Found(Uri? At, string Trouble = "", int Wait = 2000);

    protected abstract string Name { get; }
    /// The settings it runs with. Null when it is off.
    protected abstract string? Wanted { get; }
    protected abstract Task<Found> Look(CancellationToken ct);
    protected abstract Task<(ProPresenterMirror.Up? Up, string? Text)> Read(Uri at, CancellationToken ct);
    protected abstract Task<ProPresenterMirror.Song?> Load(Uri at, ProPresenterMirror.Up up, CancellationToken ct);

    public event PropertyChangedEventHandler? PropertyChanged;
    /// What it is doing, for the operator.
    public string Status { get; private set; } = "Off";
    void Say(string connection, string? song = null)
    {
        var s = song == null ? connection : connection + "\n" + song;
        if (s == Status) return;
        Status = s;
        PropertyChanged?.Invoke(this, new(nameof(Status)));
    }
    /// Keeps a label showing the status.
    public void Show(System.Windows.Controls.TextBlock t) => t.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(Status)) { Source = this });

    // Straight to it: no proxy, and no being sent on elsewhere.
    static readonly HttpClient web = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(1.5), MaxResponseContentBufferSize = 8 << 20 };
    protected static Store Lib => Store.Shared;
    static Live Now => Live.Shared;

    CancellationTokenSource? running;
    string? runningWith, warned;
    Live.Cue? shown;

    /// Starts or stops to match the settings.
    public void Apply()
    {
        var with = Wanted;
        if (running != null && with == runningWith) return;
        Stop();
        if (with == null) return;
        runningWith = with;
        running = new();
        Say("Looking for " + Name);
        _ = Run(running.Token);
    }

    public void Stop()
    {
        running?.Cancel();
        running = null; runningWith = null; shown = null; warned = null;
        Say("Off");
    }

    protected static bool IsNetError(Exception e) => e is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidOperationException;

    /// Null for an empty answer. Anything but a good answer throws, so trouble is never taken for a cleared screen.
    protected static async Task<JsonNode?> Get(Uri at, string path, CancellationToken ct, string password = "")
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, new Uri(at, "/" + path));
        if (password != "") ask.Headers.Add("X-Password", password);
        using var r = await web.SendAsync(ask, ct);
        r.EnsureSuccessStatusCode();
        var body = await r.Content.ReadAsStringAsync(ct);
        ct.ThrowIfCancellationRequested();
        return body.Trim() == "" ? null : JsonNode.Parse(body);
    }

    async Task Run(CancellationToken ct)
    {
        Uri? at = null;
        int failures = 0;
        (ProPresenterMirror.Up?, string?)? last = null;
        var songs = new Dictionary<string, (ProPresenterMirror.Song Song, DateTime At)>();
        string connection = "";
        while (!ct.IsCancellationRequested)
        {
            int wait = 250;
            try
            {
                if (at == null)
                {
                    var found = await Look(ct);
                    ct.ThrowIfCancellationRequested();
                    at = found.At;
                    if (at == null)
                    {
                        Say(found.Trouble);
                        // Saving the settings again starts it again.
                        if (found.Wait == 0) { running = null; return; }
                        wait = found.Wait;
                    }
                    else
                    {
                        last = null; failures = 0;
                        Say(connection = $"Following {Name} at {at.Host}:{at.Port}");
                        Now.Log(connection);
                    }
                }
                if (at != null)
                {
                    var (up, text) = await Read(at, ct);
                    if (last != (up, text))
                    {
                        if (up == null) { Cleared(); Say(connection); }
                        else
                        {
                            if (!songs.TryGetValue(up.Uuid, out var s) || s.At < DateTime.Now.AddSeconds(-30))
                            {
                                ProPresenterMirror.Song? song = null;
                                try { song = await Load(at, up, ct); }
                                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { }
                                s = song != null ? (song, DateTime.Now) : default;
                                if (s.Song != null) songs[up.Uuid] = s;
                            }
                            if (s.Song != null) Say(connection, Match(up, text, s.Song));
                        }
                        last = (up, text);
                    }
                    failures = 0;
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                if (!IsNetError(e)) Now.Log($"{Name}: {e}");
                // The slide stays up while it is looked for. A refused password isn't tried over and over.
                if (++failures >= 8 || e is Lost or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests }) { at = null; Say($"Lost {Name}. Looking again."); }
            }
            catch (OperationCanceledException) { return; }
            try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// Anything the operator put up since stays.
    void Cleared()
    {
        if (shown != null && Now.Slide == shown) Now.Perform(SwiftEnum.Of("clear", "slide"));
        shown = null;
    }

    /// Puts up the slide that matches. Returns what it found.
    string Match(ProPresenterMirror.Up up, string? text, ProPresenterMirror.Song song)
    {
        var name = song.Name != "" ? song.Name : up.Name;
        var want = ProPresenterMirror.LooseName(name);
        // The service's own songs first, for a name the library has twice.
        // A copied library keeps its songs' ids.
        var p = (Guid.TryParse(up.Uuid, out var id) ? Lib.Presentation(id) : null) ?? (Lib.CurrentPlaylist?.Items ?? []).Select(i => Lib.Presentation(i.PresentationID)).OfType<Presentation>().Concat(Lib.Presentations).FirstOrDefault(x => want != "" && ProPresenterMirror.LooseName(x.Name) == want);
        if (p == null)
        {
            if (warned != name) { warned = name; Now.Log($"{Name}: {name} isn't in this library, so nothing follows it"); }
            return $"{name} isn't in this library";
        }
        var slide = ProPresenterMirror.LiveSlide(song, up.Index, text);
        var ours = p.Ordered();
        int count = (song.ArrangementChosen ? song.Arranged : song.Flat).Count;
        if (slide == null || ProPresenterMirror.Pick(slide, Math.Min(up.Index, Math.Max(0, count - 1)), count, ours) is not { } i) return $"{p.Name}: no slide like the one there";
        bool Up() => Now.Slide is { } s && s.PresentationID == p.Id && s.Index == i;
        if (!Up()) Now.Perform(Commands.Slide(p, i + 1));
        shown = Up() ? Now.Slide : null;
        return $"{p.Name}, {ours[i].Group.Name} slide {ours[i].SlideIndex + 1}";
    }
}
