using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace CueScreens;

/// Follows another computer running this app, through its web remote. Set for this PC and not in the library, so a
/// library copied to both computers doesn't have each following the other.
public class ComputerFollow : SlideFollow
{
    public static ComputerFollow Shared { get; } = new();
    const int UsualPort = 57133;
    static NetAccess Net => NetAccess.Shared;
    protected override string Name => "the other computer";
    protected override string? Wanted => Net.FollowAddress == "" ? null : Net.FollowAddress + "\n" + Net.FollowPassword();

    /// As the other computer's Remote window shows it, with or without the parts around the address. Null when it isn't one.
    public static Uri? Address(string s)
    {
        s = s.Trim();
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = s[7..];
        s = s.Split('/')[0];
        if (!s.Contains(':')) s += ":" + UsualPort;
        return Uri.TryCreate("http://" + s, UriKind.Absolute, out var u) && u.Host != "" && u.UserInfo == "" && !s.Any(char.IsWhiteSpace) ? u : null;
    }

    static int Port => Store.Shared.Show.Control.HttpPort;
    public static bool IsSelf(Uri u) => u.Port == Port && NetAccess.IsThisPC(u.Host);

    static Task<JsonNode?> Ask(Uri at, string path, CancellationToken ct) => Get(at, path, ct, Net.FollowPassword());

    protected override async Task<Found> Look(CancellationToken ct)
    {
        if (Address(Net.FollowAddress) is not { } at || IsSelf(at)) return new(null, "That isn't another computer's address.", 0);
        try
        {
            if (await Ask(at, "api/status", ct) is not JsonObject s || s["slideIndex"] == null) return new(null, $"Something else is answering at {at.Host}:{at.Port}");
            // Two that follow each other would pull each other back.
            return (bool?)s["following"] == true ? new(null, "That computer is following another one. Follow that one instead.", 5000) : new(at);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized) { return new(null, "The other computer didn't accept the password. Use the one set in its Remote window.", 0); }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.TooManyRequests) { return new(null, "The other computer had too many wrong passwords. Trying again in a minute.", 61000); }
        catch (Exception e) when (!ct.IsCancellationRequested && IsNetError(e)) { return new(null, $"Nothing is answering at {at.Host}:{at.Port}. On the other computer, turn on the remote and let other computers connect."); }
    }

    protected override async Task<(ProPresenterMirror.Up?, string?)> Read(Uri at, CancellationToken ct)
    {
        var s = await Ask(at, "api/status", ct) as JsonObject ?? throw new InvalidOperationException("no status");
        if ((bool?)s["following"] == true) throw new Lost("it began following another");
        int i = (int?)s["slideIndex"] ?? -1;
        return i < 0 ? (null, null) : (new((string?)s["presentationID"] ?? "", (string?)s["presentation"] ?? "", i), (string?)s["current"]);
    }

    protected override async Task<ProPresenterMirror.Song?> Load(Uri at, ProPresenterMirror.Up up, CancellationToken ct)
    {
        if (await Ask(at, "api/presentation?id=" + Uri.EscapeDataString(up.Uuid), ct) is not JsonObject p || p["slides"] is not JsonArray slides) return null;
        var all = slides.OfType<JsonObject>().Select(s => new ProPresenterMirror.PPSlide((string?)s["group"] ?? "", (int?)s["slideInGroup"] ?? 0, (string?)s["text"] ?? "")).ToList();
        return new((string?)p["name"] ?? "", all, all, true);
    }
}
