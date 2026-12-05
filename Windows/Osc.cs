using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace CueScreens;

/// One OSC 1.0 message. An argument is an int, long, float, double, string, bool, byte[] or null.
public record OscMessage(string Address, List<object?> Args)
{
    /// Every message in a packet, with bundles opened out in order. From damaged ones, what could be read.
    public static List<OscMessage> Read(ReadOnlySpan<byte> b, int depth = 0)
    {
        var all = new List<OscMessage>();
        if (depth > 7) return all;
        if (b.StartsWith("#bundle\0"u8))
        {
            for (int at = 16; at + 4 <= b.Length;)                                      // past the name and the time
            {
                int size = BinaryPrimitives.ReadInt32BigEndian(b[at..]);
                at += 4;
                if (size <= 0 || size > b.Length - at) break;
                all.AddRange(Read(b.Slice(at, size), depth + 1));
                at += size;
            }
            return all;
        }
        int i = 0;
        if (Text(b, ref i) is not { } address || !address.StartsWith('/')) return all;
        var args = new List<object?>();
        all.Add(new(address, args));
        if (Text(b, ref i) is not { } kinds || !kinds.StartsWith(',')) return all;      // old senders leave these out
        foreach (char k in kinds.AsSpan(1))
        {
            int need = k switch { 'i' or 'f' or 'c' or 'r' or 'm' or 'b' => 4, 'h' or 't' or 'd' => 8, _ => 0 };
            if (i > b.Length - need) return all;
            var v = b[i..];
            i += need;
            switch (k)
            {
                case 'i' or 'r' or 'm': args.Add(BinaryPrimitives.ReadInt32BigEndian(v)); break;
                case 'f': args.Add(BinaryPrimitives.ReadSingleBigEndian(v)); break;
                case 'h' or 't': args.Add(BinaryPrimitives.ReadInt64BigEndian(v)); break;
                case 'd': args.Add(BinaryPrimitives.ReadDoubleBigEndian(v)); break;
                case 'c': args.Add(Rune.TryCreate(BinaryPrimitives.ReadInt32BigEndian(v), out var rune) ? rune.ToString() : " "); break;
                case 's' or 'S': if (Text(b, ref i) is { } s) args.Add(s); else return all; break;
                case 'b':
                    int n = BinaryPrimitives.ReadInt32BigEndian(v);
                    if (n < 0 || n > b.Length - i) return all;
                    args.Add(b.Slice(i, n).ToArray());
                    i = Math.Min(b.Length, i + (n + 3) / 4 * 4);
                    break;
                case 'T': args.Add(true); break;
                case 'F': args.Add(false); break;
                case 'N' or 'I': args.Add(null); break;
            }
        }
        return all;
    }

    static string? Text(ReadOnlySpan<byte> b, ref int i)
    {
        if (i >= b.Length) return null;
        int n = b[i..].IndexOf((byte)0);
        if (n < 0) return null;
        var s = Encoding.UTF8.GetString(b.Slice(i, n));
        i = Math.Min(b.Length, i + (n + 4) / 4 * 4);
        return s;
    }

    /// The message as it goes over the network. Text that reads as a number is sent as one.
    public static byte[] Write(string address, IEnumerable<string> args)
    {
        var kinds = ",";
        var values = new List<byte>();
        static byte[] Padded(string s) { var b = Encoding.UTF8.GetBytes(s); Array.Resize(ref b, (b.Length + 4) / 4 * 4); return b; }
        foreach (var a in args)
        {
            var n = new byte[4];
            if (int.TryParse(a, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int i)) { kinds += "i"; BinaryPrimitives.WriteInt32BigEndian(n, i); }
            else if (a != "" && (char.IsAsciiDigit(a[0]) || a[0] is '-' or '+' or '.') && float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f)) { kinds += "f"; BinaryPrimitives.WriteSingleBigEndian(n, f); }
            else { kinds += "s"; n = Padded(a); }
            values.AddRange(n);
        }
        return [.. Padded(address.StartsWith('/') ? address : "/" + address), .. Padded(kinds), .. values];
    }

    static double? Number(object? a) => a switch { int v => v, long v => v, float v => v, double v => v, bool v => v ? 1 : 0, _ => null };
    static string Say(object? a) => a switch { string s => s, _ => Number(a)?.ToString(CultureInfo.InvariantCulture) ?? "" };

    /// Buttons send 1 when pressed and 0 when let go.
    public bool Released => Args.Count > 0 && Args.All(a => Number(a) == 0);

    /// The text commands it could mean, best first: /look/Worship is "look Worship", and /slide with 3 is "slide 3".
    public List<string> Commands()
    {
        var parts = Address.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        if (parts.Count > 0 && parts[0].ToLowerInvariant() is "cuescreens" or "cuescreen" or "screen" or "presenter") parts.RemoveAt(0);
        if (parts.Count == 0) return [];
        var alone = string.Join(' ', parts);
        var with = (alone + " " + string.Join(' ', Args.Select(Say).Where(s => s != ""))).Trim();
        // A touch surface's button sends the decimal 1.0, which is a press and not part of a name.
        List<string> all = Args is [1f] && parts.Count > 1 ? [alone, with] : [with, alone];
        return [.. all.Concat(all.Select(s => s.Replace('_', ' '))).Distinct()];
    }
}

/// Runs the slides from lighting desks, sound desks and button surfaces that send OSC over UDP. OSC has no password, so
/// another device is heard only when its own address is listed.
public static class OscServer
{
    static UdpClient? socket;
    static readonly HashSet<string> refused = [];

    /// The last thing that arrived, for setting it up.
    public static string Heard { get; private set; } = "Nothing heard yet";
    public static event EventHandler? HeardChanged;
    static void Say(string s) { Heard = s; HeardChanged?.Invoke(null, EventArgs.Empty); }

    /// Starts, restarts or stops it to match the settings. Returns why it couldn't start.
    public static string? Apply()
    {
        Stop();
        var c = Store.Shared.Show.Control;
        if (!c.OscEnabled) return null;
        if (c.OscPort is < 1 or > 65535) return $"{c.OscPort} isn't a port number.";
        var s = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = true };
        // With no device listed, nothing is open to the network at all.
        try { s.Client.Bind(new IPEndPoint(NetAccess.Shared.OscHosts.Count > 0 ? IPAddress.Any : IPAddress.Loopback, c.OscPort)); }
        catch (SocketException e)
        {
            s.Dispose();
            var why = e.SocketErrorCode == SocketError.AddressAlreadyInUse ? $"Another app is using OSC port {c.OscPort}. Try another number." : $"OSC port {c.OscPort} can't be opened: {e.Message}";
            Live.Shared.Log("OSC: " + why);
            return why;
        }
        socket = s;
        _ = Task.Run(() => Listen(s));
        Live.Shared.Log($"OSC: listening on port {c.OscPort}");
        return null;
    }

    public static void Stop() { socket?.Dispose(); socket = null; refused.Clear(); }

    static async Task Listen(UdpClient s)
    {
        while (true)
        {
            UdpReceiveResult r;
            try { r = await s.ReceiveAsync().ConfigureAwait(false); }
            catch (SocketException) when (socket == s) { await Task.Delay(50).ConfigureAwait(false); continue; }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
            // One at a time, so a flood waits here and not in front of the operator's clicks.
            try { await Application.Current.Dispatcher.InvokeAsync(() => { if (socket == s) Take(r.Buffer, r.RemoteEndPoint.Address); }); }
            catch (Exception e) when (e is TaskCanceledException or NullReferenceException) { return; }      // the app is closing
        }
    }

    public static void Take(byte[] data, IPAddress from)
    {
        if (!NetAccess.Shared.AllowsOsc(from))
        {
            if (refused.Count < 100 && refused.Add(from.ToString())) { Say($"Refused {from}, which isn't listed"); Live.Shared.Log("OSC: " + Heard); }
            return;
        }
        foreach (var m in OscMessage.Read(data))
        {
            if (m.Released) continue;
            bool done = false;
            try { done = Do(m); }
            catch (Exception e) { Live.Shared.Log("OSC: " + e); }                        // the screens stay up
            Say($"{m.Address} from {from}" + (done ? "" : ": not understood"));
            if (!done) Live.Shared.Log("OSC: unknown address " + m.Address);
        }
    }

    /// An address the library gives its own action first, then the address as a text command.
    static bool Do(OscMessage m)
    {
        var mine = Mapped(m.Address);
        if (mine.Count == 0) mine = [.. m.Commands().Select(Commands.Parse).FirstOrDefault(a => a.Length > 0) ?? []];
        foreach (var a in mine) Live.Shared.Perform(a);
        return mine.Count > 0;
    }

    /// Triggers set up in the Mac app. One that can't be read is passed over.
    static List<SwiftEnum> Mapped(string address)
    {
        var found = new List<SwiftEnum>();
        if (Store.Shared.Show.Extra?.TryGetValue("mappings", out var all) != true || all.ValueKind != JsonValueKind.Array) return found;
        foreach (var m in all.EnumerateArray())
        {
            try
            {
                if (m.TryGetProperty("enabled", out var on) && on.ValueKind == JsonValueKind.False) continue;
                if (m.GetProperty("trigger").TryGetProperty("osc", out var t) && t.GetProperty("_0").GetString() == address) found.Add(Json.Read<SwiftEnum>(m.GetProperty("action").GetRawText()));
            }
            catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or JsonException) { }
        }
        return found;
    }
}

/// Sends OSC to lighting and other equipment, for macros and slides. Nothing waits for it, and trouble is only logged.
public static class OscSender
{
    static readonly Dictionary<string, (IPAddress At, DateTime Found)> names = new(StringComparer.OrdinalIgnoreCase);

    public static async void Send(SwiftEnum a)
    {
        string host = a.Str("host").Trim(), to = $"{host}:{a.Int("port")}";
        try
        {
            int port = a.Int("port");
            if (host == "" || port is < 1 or > 65535) { Live.Shared.Log($"OSC: \"{to}\" isn't an address, so nothing was sent"); return; }
            var data = OscMessage.Write(a.Str("address"), a.As<List<string>>("args") ?? []);
            // An address goes at once, so several in a row arrive in order. So does a name, once it has been found.
            if (IPAddress.TryParse(host, out var ip)) { Send(data, ip, port); return; }
            bool known = names.TryGetValue(host, out var had);
            if (known) Send(data, had.At, port);
            if (known && had.Found > DateTime.Now.AddMinutes(-1)) return;
            var found = await Dns.GetHostAddressesAsync(host);
            ip = found.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork) ?? found.First();
            names[host] = (ip, DateTime.Now);
            if (!known) Send(data, ip, port);
        }
        catch (Exception e) when (e is SocketException or InvalidOperationException or ArgumentException or JsonException) { Live.Shared.Log($"OSC: nothing sent to {to}: {e.Message}"); }
    }

    static void Send(byte[] data, IPAddress to, int port)
    {
        // A macro that sends to this app could start itself again for ever.
        var c = Store.Shared.Show.Control;
        if (c.OscEnabled && port == c.OscPort && (IPAddress.IsLoopback(to) || NetAccess.Addresses().Contains(to.ToString()))) { Live.Shared.Log("OSC: not sent, because it would come back to this app"); return; }
        using var s = new UdpClient(to.AddressFamily);
        if (to.AddressFamily == AddressFamily.InterNetwork) s.EnableBroadcast = true;
        s.Send(data, new IPEndPoint(to, port));
    }
}
