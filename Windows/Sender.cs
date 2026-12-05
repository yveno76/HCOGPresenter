using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace CueScreens;

/// Sends OSC, plain text and RossTalk to other equipment, for macros and slides. Nothing waits for it, and trouble is
/// only logged.
public static class Sender
{
    static readonly Dictionary<string, (IPAddress At, DateTime Found)> names = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, SemaphoreSlim> turns = new(StringComparer.OrdinalIgnoreCase);

    /// How it went, in words.
    public static async Task<(bool Ok, string Said)> Send(SwiftEnum a)
    {
        string host = a.Str("host").Trim();
        int port = a.Int("port");
        if (a.Case == "sendRossTalk" && port <= 0) port = 7788;
        (bool Ok, string Said) went;
        try
        {
            bool udp = a.Case is "sendOSC" or "sendUDP";
            if (host == "" || port is < 1 or > 65535) went = (false, "Not sent: that isn't an address.");
            else if (ComesBack(host, port, udp)) went = (false, "Not sent: it would come back to this app.");
            else if (udp)
            {
                await Udp(host, port, a.Case == "sendOSC" ? OscMessage.Write(a.Str("address"), a.As<List<string>>("args") ?? []) : Encoding.UTF8.GetBytes(a.Str("text")));
                went = (true, "Sent. It doesn't say whether it arrived, so check the equipment.");
            }
            else went = await Tcp(host, port, Encoding.UTF8.GetBytes(a.Str(a.Case == "sendRossTalk" ? "command" : "text") + "\r\n"));
        }
        catch (OperationCanceledException) { went = (false, "Not sent: no answer in 5 seconds."); }
        catch (Exception e) when (e is SocketException or IOException or InvalidOperationException or ArgumentException or JsonException) { went = (false, "Not sent: " + e.Message); }
        if (!went.Ok) Live.Shared.Log($"{Steps.Tag(a)} to {host}:{port}: {went.Said}");
        return went;
    }

    /// A macro that sends to this app could start itself again for ever.
    static bool ComesBack(string host, int port, bool udp)
    {
        var c = Store.Shared.Show.Control;
        (bool On, int Port)[] mine = udp ? [(c.OscEnabled, c.OscPort), (c.UdpEnabled, c.UdpPort)] : [(c.TcpEnabled, c.TcpPort), (c.HttpEnabled, c.HttpPort)];
        return mine.Contains((true, port)) && NetAccess.IsThisPC(host);
    }

    /// An address goes at once, so several in a row arrive in order. So does a name, once it has been found.
    static async Task Udp(string host, int port, byte[] data)
    {
        void Now(IPAddress to)
        {
            using var s = new UdpClient(to.AddressFamily);
            if (to.AddressFamily == AddressFamily.InterNetwork) s.EnableBroadcast = true;
            s.Send(data, new IPEndPoint(to, port));
        }
        if (IPAddress.TryParse(host, out var ip)) { Now(ip); return; }
        bool known = names.TryGetValue(host, out var had);
        if (known) Now(had.At);
        if (known && had.Found > DateTime.Now.AddMinutes(-1)) return;
        var found = await Dns.GetHostAddressesAsync(host);
        ip = found.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork) ?? found.First();
        names[host] = (ip, DateTime.Now);
        if (!known) Now(ip);
    }

    static async Task<(bool, string)> Tcp(string host, int port, byte[] data)
    {
        // The five seconds include waiting for a turn, so a cue for equipment that was off never arrives long after its moment.
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var key = $"{host}:{port}";
        if (!turns.TryGetValue(key, out var turn)) turn = turns[key] = new(1);
        using var c = new TcpClient();
        NetworkStream s;
        await turn.WaitAsync(time.Token);
        try
        {
            await c.ConnectAsync(host, port, time.Token);
            s = c.GetStream();                          // it can't be asked for after the shutdown
            await s.WriteAsync(data, time.Token);
            c.Client.Shutdown(SocketShutdown.Send);
        }
        finally { turn.Release(); }
        // Hanging up on an answer could undo what was sent, so it is heard out.
        var buf = new byte[1024];
        var said = "";
        using var listen = new CancellationTokenSource(700);
        try { while (said.Length < 4096 && await s.ReadAsync(buf, listen.Token) is > 0 and var n) said += Encoding.UTF8.GetString(buf, 0, n); }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException) { }
        said = string.Concat(said.Split('\n')[0].Where(ch => !char.IsControl(ch))).Trim();
        return (true, said == "" ? "Sent." : $"Sent. It answered: {(said.Length > 100 ? said[..100] + "…" : said)}");
    }
}
