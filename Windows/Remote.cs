using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace CueScreens;

/// Who may connect from the network. Kept for this PC and not in the library, so a library someone shares can't open
/// the app to their network. Other computers are refused until the operator allows them.
public class NetAccess
{
    public static NetAccess Shared { get; private set; } = new();
    static string file = "";

    public bool AllowOthers { get; set; }
    /// With AllowOthers, only these addresses; empty is any on the network.
    public List<string> AllowedHosts { get; set; } = [];
    /// The only other devices heard over OSC and plain text, which have no password.
    [System.Text.Json.Serialization.JsonPropertyName("oscHosts")] public List<string> Equipment { get; set; } = [];
    /// Encrypted for this Windows account.
    public string Secret { get; set; } = "";
    string password = "", followPassword = "";
    public string Password() => password;
    /// Another computer running this app, whose slides this one shows. Empty is none.
    public string FollowAddress { get; set; } = "";
    public string FollowSecret { get; set; } = "";
    public string FollowPassword() => followPassword;

    /// The church's web planner. Empty is none.
    public string PlannerAddress { get; set; } = "";
    public string PlannerSecret { get; set; } = "";
    string plannerKey = "";
    public string PlannerKey() => plannerKey;
    /// The files of the planner's copy of ProPresenter already brought in, so a song deleted here doesn't come back.
    public List<string> PlannerCopied { get; set; } = [];

    static string Lock(string s) => s == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));
    static string Unlock(string s) => s == "" ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser));

    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HCOG Presenter", "access.json");

    /// Anything unreadable leaves the app closed to other computers.
    public static void Open(string path)
    {
        file = path;
        Shared = new();
        try
        {
            if (!File.Exists(file)) return;
            var a = Json.Read<NetAccess>(File.ReadAllText(file));
            a.password = Unlock(a.Secret); a.followPassword = Unlock(a.FollowSecret); a.plannerKey = Unlock(a.PlannerSecret);
            Shared = a;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException or CryptographicException) { Store.Shared.Problems.Add($"The remote's settings could not be read, so other computers can't connect: {e.Message}"); }
    }

    public static void Save(bool others, IEnumerable<string> hosts, string password)
    {
        var a = (NetAccess)Shared.MemberwiseClone();
        (a.AllowOthers, a.AllowedHosts, a.password, a.Secret) = (others, [.. hosts], password, Lock(password));
        Keep(a);
    }

    public static void SaveEquipment(IEnumerable<string> hosts)
    {
        var a = (NetAccess)Shared.MemberwiseClone();
        a.Equipment = [.. hosts];
        Keep(a);
    }

    public static void SaveFollow(string address, string password)
    {
        var a = (NetAccess)Shared.MemberwiseClone();
        (a.FollowAddress, a.followPassword, a.FollowSecret) = (address, password, Lock(password));
        Keep(a);
    }

    public static void SavePlanner(string address, string key)
    {
        var a = (NetAccess)Shared.MemberwiseClone();
        if (a.PlannerAddress != address) a.PlannerCopied = [];
        (a.PlannerAddress, a.plannerKey, a.PlannerSecret) = (address, key, Lock(key));
        Keep(a);
    }

    public static void SaveCopied(IEnumerable<string> files)
    {
        var a = (NetAccess)Shared.MemberwiseClone();
        a.PlannerCopied = [.. files.Distinct()];
        Keep(a);
    }

    static void Keep(NetAccess a)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, Json.Write(a));
        Shared = a;
    }

    static bool Lists(List<string> hosts, IPAddress from) => hosts.Any(h => IPAddress.TryParse(h, out var a) && Plain(a).Equals(from));
    public bool AllowsEquipment(IPAddress from) => IPAddress.IsLoopback(Plain(from)) || Lists(Equipment, Plain(from));

    /// The same address however it is written: ::ffff:192.168.1.20%4 is 192.168.1.20.
    public static IPAddress Plain(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : new(a.GetAddressBytes());

    /// `to` is the address it connected to: a computer reaching its own address is this PC.
    public bool Allows(IPAddress from, IPAddress to)
    {
        from = Plain(from);
        if (IPAddress.IsLoopback(from) || from.Equals(Plain(to))) return true;
        return AllowOthers && (AllowedHosts.Count == 0 || Lists(AllowedHosts, from));
    }

    public static bool IsThisPC(string host)
    {
        var name = host.Trim('[', ']');
        return name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(name, out var a) && (IPAddress.IsLoopback(Plain(a)) || a.Equals(IPAddress.Any) || Addresses().Contains(Plain(a).ToString()))
            || name.Split('.')[0].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
    }

    /// This PC's addresses on its networks, for typing into a phone.
    public static List<string> Addresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).Select(n => n.GetIPProperties()).Where(p => p.GatewayAddresses.Count > 0)
                .SelectMany(p => p.UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).Select(a => a.ToString()).Distinct().ToList();
        }
        catch (NetworkInformationException) { return []; }
    }
}

/// Five wrong passwords from one address within a minute lock that address out for a minute.
public class PasswordGuard
{
    readonly Dictionary<string, List<DateTime>> misses = [];
    readonly Dictionary<string, DateTime> locked = [];

    public bool IsLockedOut(string peer, DateTime now) => locked.TryGetValue(peer, out var until) && until > now;
    public void Failed(string peer, DateTime now)
    {
        foreach (var old in misses.Where(m => m.Value.All(t => t < now.AddMinutes(-1))).Select(m => m.Key).ToList()) misses.Remove(old);
        var mine = misses.TryGetValue(peer, out var l) ? l : misses[peer] = [];
        mine.RemoveAll(t => t < now.AddMinutes(-1));
        mine.Add(now);
        if (mine.Count < 5) return;
        misses.Remove(peer);
        locked[peer] = now.AddMinutes(1);
        Live.Shared.Log($"Remote: too many wrong passwords from {peer}; refused for a minute");
    }
    public void Succeeded(string peer) => misses.Remove(peer);
}

public record Request(string Method, string Path, Dictionary<string, string> Query, Dictionary<string, string> Headers, string Body, IPAddress Peer);
public record Response(int Status, string Type, byte[] Body)
{
    public static Response Of(object o, int status = 200) => new(status, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(o));
    public static Response Error(int status, string why) => Of(new { ok = false, error = why }, status);
}

/// A small web server: one request a connection, then close. Only this PC can reach it unless NetAccess allows others.
public static class RemoteServer
{
    const int MaxRequest = 1 << 20, MaxConnections = 64;
    static TcpListener? listener;
    static CancellationTokenSource stop = new();
    static int open;
    public static bool Running => listener != null;

    /// Starts, restarts or stops it to match the settings. Returns why it couldn't start.
    public static string? Apply()
    {
        Stop();
        var c = Store.Shared.Show.Control;
        if (!c.HttpEnabled) return null;
        if (c.HttpPort is < 1 or > 65535) return $"{c.HttpPort} isn't a port number.";
        // With other computers off, nothing is open to the network at all.
        var l = new TcpListener(NetAccess.Shared.AllowOthers ? IPAddress.Any : IPAddress.Loopback, c.HttpPort) { ExclusiveAddressUse = true };
        try { l.Start(); }
        catch (SocketException e)
        {
            var why = e.SocketErrorCode == SocketError.AddressAlreadyInUse ? $"Another app is using port {c.HttpPort}. Try another number." : $"Port {c.HttpPort} can't be opened: {e.Message}";
            Live.Shared.Log("Remote: " + why);
            return why;
        }
        listener = l;
        stop = new();
        _ = Accept(l, stop.Token);
        Live.Shared.Log($"Remote: listening on port {c.HttpPort}");
        return null;
    }

    /// Open connections end too.
    public static void Stop() { stop.Cancel(); listener?.Stop(); listener = null; }

    static bool IsNetError(Exception e) => e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException;

    static async Task Accept(TcpListener l, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (SocketException) when (!ct.IsCancellationRequested) { await Task.Delay(50, CancellationToken.None).ConfigureAwait(false); continue; }   // that one caller gave up
            catch (Exception e) when (IsNetError(e)) { return; }
            _ = Task.Run(() => Serve(c, ct), CancellationToken.None);
        }
    }

    static async Task Serve(TcpClient c, CancellationToken ct)
    {
        using var client = c;
        using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
        time.CancelAfter(TimeSpan.FromSeconds(15));                                     // slow or idle callers
        bool counted = Interlocked.Increment(ref open) <= MaxConnections;
        try
        {
            var peer = ((IPEndPoint)c.Client.RemoteEndPoint!).Address;
            // Refused before a byte is read.
            if (!counted || !NetAccess.Shared.Allows(peer, ((IPEndPoint)c.Client.LocalEndPoint!).Address)) return;
            var s = c.GetStream();
            var (req, problem) = await Read(s, NetAccess.Plain(peer), time.Token).ConfigureAwait(false);
            if (req == null && problem == null) return;
            var r = problem ?? await Application.Current.Dispatcher.InvokeAsync(() => Answer(req!));
            var head = $"HTTP/1.1 {r.Status} {(r.Status == 200 ? "OK" : "Error")}\r\nContent-Type: {r.Type}\r\nContent-Length: {r.Body.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n"
                // Another site can't show the remote inside its own page and trick someone into pressing its buttons.
                + "X-Frame-Options: DENY\r\nContent-Security-Policy: frame-ancestors 'none'\r\nConnection: close\r\n\r\n";
            await s.WriteAsync(Encoding.ASCII.GetBytes(head), time.Token).ConfigureAwait(false);
            if (req?.Method != "HEAD") await s.WriteAsync(r.Body, time.Token).ConfigureAwait(false);
            c.Client.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (IsNetError(e)) { }                                    // the caller left
        finally { Interlocked.Decrement(ref open); }
    }

    static Response Answer(Request r)
    {
        try { return RemoteApi.Respond(r); }
        catch (Exception e) { Live.Shared.Log("Remote: " + e); return Response.Error(500, "that didn't work"); }      // the screens stay up
    }

    static async Task<(Request?, Response?)> Read(NetworkStream s, IPAddress peer, CancellationToken ct)
    {
        var data = new MemoryStream();
        var buf = new byte[16384];
        int head = -1, length = 0;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string[] first = [];
        while (head < 0 || data.Length < head + length)
        {
            int n = await s.ReadAsync(buf, ct).ConfigureAwait(false);
            if (n == 0) return (null, null);
            data.Write(buf, 0, n);
            if (data.Length > MaxRequest) return (null, Response.Error(413, "request too large"));
            if (head >= 0) continue;
            int end = data.GetBuffer().AsSpan(0, (int)data.Length).IndexOf("\r\n\r\n"u8);
            if (end < 0) continue;
            head = end + 4;
            var lines = Encoding.Latin1.GetString(data.GetBuffer(), 0, end).Split("\r\n");
            first = lines[0].Split(' ');
            foreach (var l in lines.Skip(1)) if (l.IndexOf(':') is > 0 and var i) headers[l[..i].Trim()] = l[(i + 1)..].Trim();
            if (first.Length < 2 || !int.TryParse(headers.GetValueOrDefault("content-length", "0"), out length) || length is < 0 or > MaxRequest) return (null, Response.Error(400, "bad request"));
        }
        var parts = first[1].Split('?', 2);
        var query = new Dictionary<string, string>();
        foreach (var kv in (parts.Length > 1 ? parts[1] : "").Split('&').Select(p => p.Split('=', 2)).Where(kv => kv[0] != "")) query[WebUtility.UrlDecode(kv[0])] = kv.Length > 1 ? WebUtility.UrlDecode(kv[1]) : "";
        return (new(first[0].ToUpperInvariant(), Uri.UnescapeDataString(parts[0]), query, headers, Encoding.UTF8.GetString(data.GetBuffer(), head, length), peer), null);
    }
}

/// What the remote page, and controllers such as Companion, ask for. The same addresses and answers as the Mac app's.
public static class RemoteApi
{
    static Store Lib => Store.Shared;
    static Live Now => Live.Shared;
    static string Id(Guid? g) => g?.ToString().ToUpperInvariant() ?? "";
    static double Unix(DateTime d) => (d.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds;
    static readonly PasswordGuard guard = new();

    static readonly Lazy<byte[]> page = Page("remote.html"), stage = Page("stage.html");
    static Lazy<byte[]> Page(string name) => new(() =>
    {
        using var s = typeof(RemoteApi).Assembly.GetManifestResourceStream(name)!;
        var b = new byte[s.Length];
        s.ReadExactly(b);
        return b;
    });

    public static Response Respond(Request r)
    {
        var path = r.Path.Length > 1 ? r.Path.TrimEnd('/') : r.Path;
        bool get = r.Method is "GET" or "HEAD";
        // The pages hold nothing private; what they ask for needs the password.
        if ((path is "/" or "" or "/index.html" or "/remote" ? page : path == "/stage" ? stage : null) is { } html) return get ? new(200, "text/html; charset=utf-8", html.Value) : Response.Error(405, "method not allowed");
        if (!path.StartsWith("/api/")) return Response.Error(404, "not found");
        if ((Browser(r) ?? Password(r)) is { } refused) return refused;
        if (!get && r.Method != "POST") return Response.Error(405, "method not allowed");

        switch (path)
        {
            case "/api/command":
                var text = r.Query.GetValueOrDefault("c") ?? r.Query.GetValueOrDefault("command") ?? r.Body;
                var lines = text.Split('\n', '\r').Where(l => l.Trim() != "").ToList();
                if (lines.Count == 0) return Response.Error(400, "no command");
                bool ok = true;
                foreach (var l in lines) ok &= Commands.Run(l, "Remote");
                return ok ? Response.Of(new { ok }) : Response.Error(400, "unknown command");
            case "/api/trigger":
                if (Find(r, "presentation") is not { } p) return Response.Error(404, "no such presentation");
                if (!int.TryParse(r.Query.GetValueOrDefault("slide", "1"), out int n) || n < 1 || n > p.Ordered().Count) return Response.Error(400, "no such slide");
                Now.Perform(Commands.Slide(p, n));
                return Response.Of(new { ok = true });
        }
        if (!get) return Response.Error(405, "method not allowed");
        switch (path)
        {
            case "/api/status": return Response.Of(Status());
            case "/api/presentations": return Response.Of(Lib.Presentations.Select(p => new { id = Id(p.Id), name = p.Name, kind = p.Kind, slideCount = p.Ordered().Count }));
            case "/api/presentation":
                return (r.Query.ContainsKey("id") ? Find(r, "id") : Lib.Presentation(Now.Slide?.PresentationID ?? Now.FocusPresentation)) is { } shown ? Response.Of(Slides(shown)) : Response.Error(404, "no such presentation");
            case "/api/playlists": return Response.Of(Enumerable.Reverse(Lib.Show.Playlists).Select((pl, i) => new { id = Id(pl.Id), name = pl.Name, number = i + 1, items = pl.Items.Select(Item) }));      // newest is 1
            case "/api/looks": return Response.Of(Lib.Show.Looks.Select(l => new { id = Id(l.Id), name = l.Name, active = l.Id == Lib.CurrentLook.Id }));
            case "/api/macros": return Response.Of(Lib.Show.Macros.Select(m => new { id = Id(m.Id), name = m.Name, color = m.Color.HexString }));
        }
        return Response.Error(404, "not found");
    }

    static Presentation? Find(Request r, string key) => Guid.TryParse(r.Query.GetValueOrDefault(key), out var id) ? Lib.Presentation(id) : null;

    /// Refuses what only a web browser would send for another site, so no web page anywhere can read or drive this.
    /// Controllers send none of these headers.
    static Response? Browser(Request r)
    {
        var host = r.Headers.GetValueOrDefault("host", "").ToLowerInvariant();
        // A site's own name pointed at this PC still arrives with that name.
        var name = host.StartsWith('[') ? host[1..].Split(']')[0] : host.Split(':')[0];
        if (name != "" && name != "localhost" && !name.EndsWith(".local") && name != Environment.MachineName.ToLowerInvariant() && !IPAddress.TryParse(name, out _)) return Response.Error(403, "unexpected host");
        if (r.Headers.TryGetValue("origin", out var origin) && !origin.Equals("http://" + host, StringComparison.OrdinalIgnoreCase)) return Response.Error(403, "cross-site request refused");
        return r.Headers.GetValueOrDefault("sec-fetch-site", "").ToLowerInvariant() is "cross-site" or "same-site" ? Response.Error(403, "cross-site request refused") : null;
    }

    /// Always needed from another computer; from this PC only when one is set.
    static Response? Password(Request r)
    {
        var password = NetAccess.Shared.Password();
        if (password == "") return IPAddress.IsLoopback(r.Peer) ? null : Response.Error(401, "set a remote password to use the remote from another computer");
        var peer = r.Peer.ToString();
        if (guard.IsLockedOut(peer, DateTime.Now)) return Response.Error(429, "too many wrong passwords; try again in a minute");
        var given = r.Headers.GetValueOrDefault("x-password", "");
        if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(password))) { guard.Succeeded(peer); return null; }
        if (given != "") guard.Failed(peer, DateTime.Now);                              // asking without one is how the page learns it needs one
        return Response.Error(401, "password required");
    }

    static object Status()
    {
        Presentation? live = Lib.Presentation(Now.Slide?.PresentationID), shown = live ?? Lib.Presentation(Now.FocusPresentation);
        PlaySlide? cur = Now.CurrentSlide, next = Now.PlaySlide(Now.NextCue);
        var pl = Lib.Playlist(Now.Slide?.PlaylistID ?? Now.FocusPlaylist);
        return new
        {
            presentation = live?.Name ?? "", presentationID = Id(live?.Id), focusPresentationID = Id(Now.FocusPresentation), shownPresentationID = Id(shown?.Id), shownModified = shown == null ? 0 : Unix(shown.Modified),
            slideIndex = Now.Slide?.Index ?? -1, slideNumber = Now.Slide?.Index + 1 ?? 0, slideCount = live?.Ordered().Count ?? 0,
            current = cur?.Slide.PlainText ?? "", next = next?.Slide.PlainText ?? "", group = cur?.Group.Name ?? "", groupColor = cur?.Group.Color.HexString ?? "", nextGroup = next?.Group.Name ?? "", notes = cur?.Slide.Notes ?? "",
            look = Lib.CurrentLook.Name, lookID = Id(Lib.CurrentLook.Id), stageMessage = Now.StageMessage ?? "", message = Now.Message?.Text ?? "", logo = Now.Logo,
            announcement = Lib.Presentation(Now.Announcement?.PresentationID)?.Name ?? "", media = Now.Media?.Ref.Name ?? "", video = Now.VideoRemaining is { } left ? Live.Format(left) : "", props = Lib.Show.Props.Where(p => Now.Props.Contains(p.Id)).Select(p => p.Name),
            timers = Lib.Show.Timers.Select(t => new { id = Id(t.Id), name = t.Name, value = Live.Format(Now.TimerValue(t)), seconds = Now.TimerValue(t), running = Now.Timers.GetValueOrDefault(t.Id)?.Running ?? false }),
            playlist = pl?.Name ?? "", playlistID = Id(pl?.Id), itemIndex = Now.Slide?.ItemIndex ?? Now.FocusItem ?? -1, following = NetAccess.Shared.FollowAddress != "",
        };
    }

    static object Slides(Presentation p) => new
    {
        id = Id(p.Id), name = p.Name, kind = p.Kind, modified = Unix(p.Modified), author = p.Ccli.Author,
        groups = p.Ordered().Select(s => s.Group).Distinct().Select(g => new { id = Id(g.Id), name = g.Name, color = g.Color.HexString }),
        slides = p.Ordered().Select(s => new { index = s.Index, number = s.Index + 1, group = s.Group.Name, slideInGroup = s.SlideIndex, color = s.Group.Color.HexString, label = s.Slide.Label, text = s.Slide.PlainText, enabled = s.Slide.Enabled }),
    };

    static object Item(PlaylistItem i, int n) => new
    {
        index = n, number = n + 1, id = Id(i.Id), kind = i.Kind.Case, presentationID = Id(i.PresentationID),
        name = i.Kind.Case switch { "presentation" => Lib.Presentation(i.PresentationID)?.Name ?? "Missing presentation", "media" => i.Kind.As<MediaRef>()?.Name ?? "", _ => i.Kind.Str() },
    };
}
