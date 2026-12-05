using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CueScreens;

/// Follows ProPresenter through its published network API.
public class ProPresenterFollow : SlideFollow
{
    public static ProPresenterFollow Shared { get; } = new();
    protected override string Name => "ProPresenter";
    protected override string? Wanted => Lib.Show.Control is { ProPresenterFollow: true } c ? c.ProPresenterFollowAddress.Trim() : null;

    /// What is typed for another computer: its address and port. Null when it isn't one.
    public static Uri? Address(string s)
    {
        s = s.Trim();
        return Uri.TryCreate(s.Contains("://") ? s : "http://" + s, UriKind.Absolute, out var u) && u.Scheme == "http" && u.Host != "" && System.Text.RegularExpressions.Regex.IsMatch(s, @":\d+/?$") ? u : null;
    }

    protected override async Task<Found> Look(CancellationToken ct)
    {
        var address = Lib.Show.Control.ProPresenterFollowAddress.Trim();
        return new(await Find(address, ct), address == "" ? "ProPresenter isn't answering on this PC. Open it, and turn on Enable Network in its Network settings." : $"ProPresenter isn't answering at {address}");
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

    protected override async Task<(ProPresenterMirror.Up?, string?)> Read(Uri at, CancellationToken ct) =>
        (ProPresenterMirror.Live(await Get(at, "v1/presentation/slide_index", ct)), ProPresenterMirror.CurrentText(await Get(at, "v1/status/slide", ct)));

    protected override async Task<ProPresenterMirror.Song?> Load(Uri at, ProPresenterMirror.Up up, CancellationToken ct) =>
        ProPresenterMirror.Presentation(await Get(at, "v1/presentation/" + Uri.EscapeDataString(up.Uuid), ct));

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
