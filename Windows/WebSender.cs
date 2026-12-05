using System.Net;
using System.Net.Http;
using System.Text;

namespace CueScreens;

/// Sends web requests for macros and slides, to equipment and services that are controlled that way. Nothing waits for
/// the answer, and trouble is only logged.
public static class WebSender
{
    // It isn't sent on to another address: that could be one on this PC which only trusts this PC.
    static readonly HttpClient web = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromSeconds(10) };

    public static readonly string[] Methods = ["GET", "POST", "PUT"];

    public static Uri? Address(string s) => Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host != "" ? u : null;

    /// Where it goes, without the part that may hold a key.
    public static string Place(string url) => Address(url)?.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.SafeUnescaped) ?? url;

    /// How it went, in words.
    public static async Task<(bool Ok, string Said)> Send(SwiftEnum a)
    {
        var said = await Try(a);
        if (!said.Ok) Live.Shared.Log($"Web request to {Place(a.Str("url"))}: {said.Said}");
        return said;
    }

    static async Task<(bool Ok, string Said)> Try(SwiftEnum a)
    {
        if (Address(a.Str("url")) is not { } to) return (false, "Not sent: that isn't a web address.");
        // A macro that asks this app's remote to run it would never end.
        var c = Store.Shared.Show.Control;
        if (c.HttpEnabled && to.Port == c.HttpPort && NetAccess.IsThisPC(to.Host)) return (false, "Not sent: it would come back to this app.");
        var method = a.Str("method").Trim().ToUpperInvariant();
        string body = a.Str("body"), start = body.TrimStart();
        try
        {
            using var r = new HttpRequestMessage(new(method == "" ? "GET" : method), to);
            if (body != "" && method is not ("" or "GET" or "HEAD")) r.Content = new StringContent(body, new UTF8Encoding(false), start.StartsWith('{') || start.StartsWith('[') ? "application/json" : "text/plain");
            using var answer = await web.SendAsync(r, HttpCompletionOption.ResponseHeadersRead);
            int code = (int)answer.StatusCode;
            return (code < 400 && answer.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.PermanentRedirect),
                $"It answered {code} {answer.ReasonPhrase}".Trim() + (answer.Headers.Location is { } at && code is >= 300 and < 400 ? $", and points to {Place(new Uri(to, at).ToString())}" : "."));
        }
        catch (OperationCanceledException) { return (false, "No answer in 10 seconds."); }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or FormatException or ArgumentException) { return (false, "It couldn't be reached: " + e.Message); }
    }
}
