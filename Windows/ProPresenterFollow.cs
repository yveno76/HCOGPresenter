using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Data;

namespace CueScreens;

/// Four times a second, asks ProPresenter which slide it has up and puts the same one up here when the library has it.
/// ProPresenter is only read, never changed. When it clears its slide, the one put up for it comes down.
public class ProPresenterFollow : INotifyPropertyChanged
{
    public static ProPresenterFollow Shared { get; } = new();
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
    public static void Show(System.Windows.Controls.TextBlock t) => t.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding(nameof(Status)) { Source = Shared });

    // Straight to it: no proxy, and no being sent on elsewhere.
    static readonly HttpClient web = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(1.5), MaxResponseContentBufferSize = 8 << 20 };
    static Store Lib => Store.Shared;
    static Live Now => Live.Shared;

    CancellationTokenSource? running;
    string? runningWith, warned;
    Live.Cue? shown;

    /// Starts or stops to match the settings.
    public void Apply()
    {
        var c = Lib.Show.Control;
        var with = c.ProPresenterFollow ? c.ProPresenterFollowAddress.Trim() : null;
        if (with == runningWith) return;
        Stop();
        if (with == null) return;
        runningWith = with;
        running = new();
        Say("Looking for ProPresenter");
        _ = Run(with, running.Token);
    }

    public void Stop()
    {
        running?.Cancel();
        running = null; runningWith = null; shown = null; warned = null;
        Say("Off");
    }

    /// What is typed for another computer: its address and port. Null when it isn't one.
    public static Uri? Address(string s)
    {
        s = s.Trim();
        return Uri.TryCreate(s.Contains("://") ? s : "http://" + s, UriKind.Absolute, out var u) && u.Scheme == "http" && u.Host != "" && System.Text.RegularExpressions.Regex.IsMatch(s, @":\d+/?$") ? u : null;
    }

    /// The address typed, or any port ProPresenter listens on here: it can change each time ProPresenter opens.
    public static async Task<Uri?> Find(string address, CancellationToken ct, string process = "ProPresenter")
    {
        IEnumerable<Uri> tries = address == "" ? (await Task.Run(() => Ports(process), ct)).Select(p => new Uri($"http://127.0.0.1:{p}")) : Address(address) is { } u ? [u] : [];
        foreach (var t in tries)
        {
            try
            {
                // This app's Mac version answers the same questions, and isn't ProPresenter.
                if (ProPresenterMirror.Version(await Get(t, "version", ct)) is { } v && v.Contains("ProPresenter") && !v.Contains("CueScreens") && !v.Contains("Churchfront Screens")) return t;
            }
            catch (Exception e) when (!ct.IsCancellationRequested && IsNetError(e)) { }
        }
        return null;
    }

    static bool IsNetError(Exception e) => e is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidOperationException;

    /// Null for an empty answer. Anything but a good answer throws, so trouble is never taken for a cleared screen.
    static async Task<JsonNode?> Get(Uri at, string path, CancellationToken ct)
    {
        using var r = await web.GetAsync(new Uri(at, "/" + path), ct);
        r.EnsureSuccessStatusCode();
        var body = await r.Content.ReadAsStringAsync(ct);
        ct.ThrowIfCancellationRequested();
        return body.Trim() == "" ? null : JsonNode.Parse(body);
    }

    async Task Run(string address, CancellationToken ct)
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
                    at = await Find(address, ct);
                    ct.ThrowIfCancellationRequested();
                    if (at == null)
                    {
                        Say(address == "" ? "ProPresenter isn't answering on this PC. Open it, and turn on Enable Network in its Network settings." : $"ProPresenter isn't answering at {address}");
                        wait = 2000;
                    }
                    else
                    {
                        last = null; failures = 0;
                        Say(connection = $"Following ProPresenter at {at.Host}:{at.Port}");
                        Now.Log("ProPresenter: " + connection);
                    }
                }
                if (at != null)
                {
                    var up = ProPresenterMirror.Live(await Get(at, "v1/presentation/slide_index", ct));
                    var text = ProPresenterMirror.CurrentText(await Get(at, "v1/status/slide", ct));
                    if (last != (up, text))
                    {
                        if (up == null) { Cleared(); Say(connection); }
                        else
                        {
                            if (!songs.TryGetValue(up.Uuid, out var s) || s.At < DateTime.Now.AddSeconds(-30))
                            {
                                JsonNode? answer = null;
                                try { answer = await Get(at, "v1/presentation/" + Uri.EscapeDataString(up.Uuid), ct); }
                                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { }
                                s = ProPresenterMirror.Presentation(answer) is { } song ? (song, DateTime.Now) : default;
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
                if (!IsNetError(e)) Now.Log("ProPresenter: " + e);
                // The slide stays up while it is looked for.
                if (++failures >= 8) { at = null; Say("Lost ProPresenter. Looking again."); }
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
        var p = (Lib.CurrentPlaylist?.Items ?? []).Select(i => Lib.Presentation(i.PresentationID)).OfType<Presentation>().Concat(Lib.Presentations).FirstOrDefault(x => want != "" && ProPresenterMirror.LooseName(x.Name) == want);
        if (p == null)
        {
            if (warned != name) { warned = name; Now.Log($"ProPresenter: {name} isn't in this library, so nothing follows it"); }
            return $"{name} isn't in this library";
        }
        var slide = ProPresenterMirror.LiveSlide(song, up.Index, text);
        var ours = p.Ordered();
        int count = (song.ArrangementChosen ? song.Arranged : song.Flat).Count;
        if (slide == null || ProPresenterMirror.Pick(slide, Math.Min(up.Index, Math.Max(0, count - 1)), count, ours) is not { } i) return $"{p.Name}: no slide like the one in ProPresenter";
        bool Up() => Now.Slide is { } s && s.PresentationID == p.Id && s.Index == i;
        if (!Up()) Now.Perform(Commands.Slide(p, i + 1));
        shown = Up() ? Now.Slide : null;
        return $"{p.Name}, {ours[i].Group.Name} slide {ours[i].SlideIndex + 1}";
    }

    // Which ports a program listens on, from Windows' own list

    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(byte[]? table, ref int size, bool order, int family, int kind, uint reserved);

    public static List<int> Ports(string process)
    {
        var ids = new HashSet<int>();
        foreach (var p in Process.GetProcesses()) using (p) if (p.ProcessName.StartsWith(process, StringComparison.OrdinalIgnoreCase)) ids.Add(p.Id);
        var found = new SortedSet<int>();
        if (ids.Count == 0) return [];
        // IPv4 then IPv6: each row's length, and where its port and process are.
        foreach (var (family, row, port, owner) in new[] { (2, 24, 8, 20), (23, 56, 20, 52) })
        {
            int size = 0;
            GetExtendedTcpTable(null, ref size, false, family, 3, 0);
            var t = new byte[size += 4096];                                             // room for ones opened in between
            if (GetExtendedTcpTable(t, ref size, false, family, 3, 0) != 0) continue;
            for (int i = 0, n = BitConverter.ToInt32(t, 0); i < n; i++)
            {
                int at = 4 + i * row;
                if (ids.Contains(BitConverter.ToInt32(t, at + owner))) found.Add(t[at + port] << 8 | t[at + port + 1]);
            }
        }
        return [.. found];
    }
}
