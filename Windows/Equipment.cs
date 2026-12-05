using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace CueScreens;

/// Runs the slides from lighting desks, switchers and button surfaces: OSC over UDP, and plain text commands over TCP and
/// UDP. None of these has a password, so another device is heard only when its own address is listed.
public static class Equipment
{
    const int MaxLine = 4096, MaxConnections = 64;
    static CancellationTokenSource stop = new();
    static readonly HashSet<string> refused = [];
    static int connected;

    /// The last thing that arrived, for setting it up.
    public static string Heard { get; private set; } = "Nothing heard yet";
    public static event EventHandler? HeardChanged;
    static void Say(string s) { Heard = s; HeardChanged?.Invoke(null, EventArgs.Empty); }

    /// Starts, restarts or stops each kind to match the settings. Returns why any couldn't start.
    public static string? Apply()
    {
        Stop();
        stop = new();
        var ct = stop.Token;
        var c = Store.Shared.Show.Control;
        // With no device listed, nothing is open to the network at all.
        var on = NetAccess.Shared.Equipment.Count > 0 ? IPAddress.Any : IPAddress.Loopback;
        string? Open(string name, bool wanted, int port, Action<IPEndPoint> start)
        {
            if (!wanted) return null;
            string? why = null;
            if (port is < 1 or > 65535) why = $"{port} isn't a port number.";
            else
                try { start(new(on, port)); }
                catch (SocketException e) { why = e.SocketErrorCode == SocketError.AddressAlreadyInUse ? $"Another app is using port {port}. Try another number." : $"Port {port} can't be opened: {e.Message}"; }
            Live.Shared.Log($"{name}: {why ?? $"listening on port {port}"}");
            return why == null ? null : $"{name}: {why}";
        }
        var problems = new[]
        {
            Open("OSC", c.OscEnabled, c.OscPort, at => Udp(at, TakeOsc, ct)),
            Open("Text over TCP", c.TcpEnabled, c.TcpPort, at => Tcp(at, ct)),
            Open("Text over UDP", c.UdpEnabled, c.UdpPort, at => Udp(at, TakeText, ct)),
        }.OfType<string>().ToList();
        return problems.Count == 0 ? null : string.Join("\n", problems);
    }

    /// Open connections end too.
    public static void Stop() { stop.Cancel(); refused.Clear(); }

    static bool IsNetError(Exception e) => e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException;

    /// One at a time from each, so a flood waits there and not in front of the operator's clicks.
    static async Task<T> OnScreen<T>(Func<T> f, CancellationToken ct) => await (Application.Current ?? throw new OperationCanceledException()).Dispatcher.InvokeAsync(() => { ct.ThrowIfCancellationRequested(); return f(); });

    // UDP

    static void Udp(IPEndPoint at, Action<byte[], IPAddress> take, CancellationToken ct)
    {
        var s = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = true };
        try { s.Client.Bind(at); } catch { s.Dispose(); throw; }
        ct.Register(s.Dispose);
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var r = await s.ReceiveAsync(ct).ConfigureAwait(false);
                    await OnScreen(() => { take(r.Buffer, r.RemoteEndPoint.Address); return true; }, ct).ConfigureAwait(false);
                }
                catch (SocketException) when (!ct.IsCancellationRequested) { await Task.Delay(50, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception e) when (IsNetError(e)) { return; }
            }
        }, CancellationToken.None);
    }

    static bool Allowed(IPAddress from)
    {
        if (NetAccess.Shared.AllowsEquipment(from)) return true;
        if (refused.Count < 100 && refused.Add(from.ToString())) { Say($"Refused {NetAccess.Plain(from)}, which isn't listed"); Live.Shared.Log("Equipment: " + Heard); }
        return false;
    }

    public static void TakeOsc(byte[] data, IPAddress from)
    {
        if (!Allowed(from)) return;
        foreach (var m in OscMessage.Read(data).Where(m => !m.Released)) Do("osc", m.Address, m.Commands(), from);
    }

    public static void TakeText(byte[] data, IPAddress from)
    {
        if (!Allowed(from)) return;
        data = data.AsSpan().TrimEnd((byte)0).ToArray();                                // some equipment ends its text with these
        if (data.Contains((byte)0)) return;                                             // not text
        foreach (var l in Encoding.UTF8.GetString(data).Split('\n', '\r')) Text(l, from);
    }

    // TCP: a command on each line, answered OK or ERR

    static void Tcp(IPEndPoint at, CancellationToken ct)
    {
        var l = new TcpListener(at) { ExclusiveAddressUse = true };
        l.Start();
        ct.Register(l.Stop);
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try { _ = Talk(await l.AcceptTcpClientAsync(ct).ConfigureAwait(false), ct); }
                catch (SocketException) when (!ct.IsCancellationRequested) { await Task.Delay(50, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception e) when (IsNetError(e)) { return; }
            }
        }, CancellationToken.None);
    }

    static async Task Talk(TcpClient c, CancellationToken ct)
    {
        using var client = c;
        try
        {
            if (Interlocked.Increment(ref connected) > MaxConnections) return;
            var from = ((IPEndPoint)c.Client.RemoteEndPoint!).Address;
            // Refused before a byte is read.
            if (!await OnScreen(() => Allowed(from), ct).ConfigureAwait(false)) return;
            c.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);      // equipment stays connected, and may be unplugged
            var s = c.GetStream();
            var buf = new byte[4096];
            var line = new List<byte>();
            while (true)
            {
                int n = await s.ReadAsync(buf, ct).ConfigureAwait(false);
                foreach (var b in n == 0 ? [(byte)'\n'] : buf[..n])
                {
                    // A web page can make a browser on this PC connect here and send whatever it likes after the browser's
                    // own opening, so anything that isn't plain text commands from the start ends the connection.
                    if (b == 0 || line.Count > MaxLine) return;
                    if (b is not ((byte)'\n' or (byte)'\r')) { line.Add(b); continue; }
                    var said = Encoding.UTF8.GetString([.. line]);
                    line.Clear();
                    if (Regex.IsMatch(said, @"\bHTTP/\d")) return;
                    if (await OnScreen(() => Text(said, from), ct).ConfigureAwait(false) is { } ok) await s.WriteAsync(ok ? "OK\r\n"u8.ToArray() : "ERR unknown command\r\n"u8.ToArray(), ct).ConfigureAwait(false);
                }
                if (n == 0) return;
            }
        }
        catch (Exception e) when (IsNetError(e)) { }                                    // it left
        finally { Interlocked.Decrement(ref connected); }
    }

    // What to do

    /// Null for an empty line.
    static bool? Text(string line, IPAddress from)
    {
        // Telnet's own signals and other stray characters aren't part of the command.
        line = string.Concat(line.Where(ch => !char.IsControl(ch) && ch != '�')).Trim();
        return line == "" ? null : Do("text", line, [line], from);
    }

    /// A trigger the library has for it first, then the first text command that means something.
    static bool Do(string kind, string said, List<string> commands, IPAddress from)
    {
        bool done = false;
        try
        {
            var mine = Mapped(kind, said);
            if (mine.Count == 0) mine = [.. commands.Select(Commands.Parse).FirstOrDefault(a => a.Length > 0) ?? []];
            foreach (var a in mine) Live.Shared.Perform(a);
            done = mine.Count > 0;
        }
        catch (Exception e) { Live.Shared.Log("Equipment: " + e); }                      // the screens stay up
        Say($"{said} from {NetAccess.Plain(from)}" + (done ? "" : ": not understood"));
        if (!done) Live.Shared.Log("Equipment: " + Heard);
        return done;
    }

    /// Triggers set up in the Mac app. One that can't be read is passed over.
    static List<SwiftEnum> Mapped(string kind, string said)
    {
        var found = new List<SwiftEnum>();
        if (Store.Shared.Show.Extra?.TryGetValue("mappings", out var all) != true || all.ValueKind != JsonValueKind.Array) return found;
        foreach (var m in all.EnumerateArray())
        {
            try
            {
                if (m.TryGetProperty("enabled", out var on) && on.ValueKind == JsonValueKind.False) continue;
                if (m.GetProperty("trigger").TryGetProperty(kind, out var t) && t.GetProperty("_0").GetString() is { } want
                    && (kind == "osc" ? want == said : want.Trim().Equals(said, StringComparison.OrdinalIgnoreCase))) found.Add(Json.Read<SwiftEnum>(m.GetProperty("action").GetRawText()));
            }
            catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException) { }
        }
        return found;
    }
}
