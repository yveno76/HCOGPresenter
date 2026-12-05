using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace CueScreens;

/// New versions of the app, from the downloads folder on the church's planner server: <planner>/downloads/latest.json,
/// or the church's own server when no planner is connected. The list says each app's version, file, size and SHA-256.
/// Only an installed copy looks, and it only offers: nothing is downloaded or installed until the user says so.
public sealed class Updates
{
    public static readonly Updates Shared = new();
    public const string DefaultFeed = "https://portal.hcogw.org/service/cloud/downloads/";
    public static TimeSpan LookEvery = TimeSpan.FromHours(6);

    public sealed record Offer(Version Version, Uri File, string Sha256, long Size, string Notes);

    static readonly HttpClient web = new(new SocketsHttpHandler { UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromMinutes(20) };

    public Offer? Found { get; private set; }
    public event Action? Changed;
    CancellationTokenSource? stop;

    public static Version Mine
    {
        get { var v = typeof(Updates).Assembly.GetName().Version ?? new Version(0, 0, 0); return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
    }

    /// The copy the installer put in place, not one being built or tested.
    public static bool Installed =>
        Environment.ProcessPath is { } p && Path.GetDirectoryName(p) is { } d && string.Equals(Path.GetFullPath(d).TrimEnd('\\'),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", App.Title), StringComparison.OrdinalIgnoreCase);

    public static Uri Feed(string plannerAddress) => Planner.Address(plannerAddress) is { } u ? new Uri(u, "downloads/") : new Uri(DefaultFeed);

    /// The offer in a latest.json, when its HCOG Presenter is newer than this one.
    public static Offer? Read(string json, Uri feed, Version mine)
    {
        try
        {
            if (JsonNode.Parse(json)?["apps"]?["presenter"] is not JsonObject a) return null;
            if (!Version.TryParse((string?)a["version"], out var v) || v <= mine) return null;
            var file = (string?)a["file"] ?? "";
            var sha = ((string?)a["sha256"] ?? "").ToLowerInvariant();
            long size = (long?)a["size"] ?? 0;
            // Only a file in the same folder, so the list can't send the app somewhere else.
            if (file == "" || file.IndexOfAny(['/', '\\', ':', '?', '#']) >= 0 || !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || sha.Length != 64 || !sha.All(Uri.IsHexDigit) || size <= 0) return null;
            return new Offer(v, new Uri(feed, Uri.EscapeDataString(file)), sha, size, (string?)a["notes"] ?? "");
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public async Task<Offer?> Look(Uri feed, CancellationToken ct = default)
    {
        using var r = await web.GetAsync(new Uri(feed, "latest.json"), HttpCompletionOption.ResponseHeadersRead, ct);
        if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > 1 << 20) return null;
        var offer = Read(await r.Content.ReadAsStringAsync(ct), feed, Mine);
        if (offer?.Version != Found?.Version) { Found = offer; Changed?.Invoke(); }
        return offer;
    }

    /// Looks a little after the app opens, then every few hours. A server that doesn't answer is tried next time.
    public void Start()
    {
        if (!Installed) return;
        stop = new();
        var ct = stop.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                Clear();
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
                while (!ct.IsCancellationRequested)
                {
                    try { await Look(Feed(NetAccess.Shared.PlannerAddress), ct); }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { }
                    await Task.Delay(LookEvery, ct);
                }
            }
            catch (OperationCanceledException) { }
        });
    }

    public void Stop() => stop?.Cancel();

    public static string Folder => Path.Combine(Path.GetTempPath(), App.Title + " update");

    /// Left from an update that is done.
    static void Clear() { try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// Downloads the installer into the folder and checks it. Returns its path.
    public static async Task<string> Download(Offer o, string folder, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        if (free < o.Size + (20 << 20)) throw new IOException($"There isn't enough space on this PC for the update. It needs {(o.Size >> 20) + 20} MB, and {free >> 20} MB is free.");
        var to = Path.Combine(folder, Uri.UnescapeDataString(o.File.Segments[^1]));
        var part = to + ".part";
        using (var r = await web.GetAsync(o.File, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            r.EnsureSuccessStatusCode();
            await using var from = await r.Content.ReadAsStreamAsync(ct);
            await using var file = File.Create(part);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[1 << 16];
            long got = 0;
            for (int n; (n = await from.ReadAsync(buf, ct)) > 0;)
            {
                if ((got += n) > o.Size) throw new IOException("The update is bigger than it should be. It wasn't installed.");
                sha.AppendData(buf, 0, n);
                await file.WriteAsync(buf.AsMemory(0, n), ct);
                progress?.Report((int)(got * 100 / o.Size));
            }
            if (got != o.Size || Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant() != o.Sha256)
                throw new IOException("The update didn't arrive complete. It wasn't installed; try again later.");
        }
        File.Move(part, to, true);
        return to;
    }

    /// The installer waits for this app to close, puts the new version in place and opens it again.
    public static void Install(string setup)
    {
        Process.Start(new ProcessStartInfo(setup, $"/update {Environment.ProcessId}") { WorkingDirectory = Path.GetDirectoryName(setup)!, UseShellExecute = false });
    }
}
