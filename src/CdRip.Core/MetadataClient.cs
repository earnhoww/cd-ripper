using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace CdRip.Core;

public sealed record ReleaseChoice(string Id, string Title, string Artist, string Country, string Date,
    string Label, string Catalogue, string Barcode, string Match, AlbumMetadata? Album = null)
{
    public string Edition => string.Join(" · ", new[] { Country, Date, Label, Catalogue, Barcode }.Where(s => s.Length > 0));
    public string Display => $"{Artist} — {Title}\n{Edition}\n{Match}";
}

/// <summary>Process-wide MusicBrainz pacing, bounded retries, cancellation and session caching.</summary>
public sealed class MetadataClient(HttpClient http)
{
    public const string UserAgent = "AccountFreeCdRip/0.1.0 (+https://github.com/earnhoww/cd-ripper)";
    // The discid resource includes medium disc IDs automatically and rejects an explicit
    // discids include. Release lookups need it to identify the matching medium.
    private const string DiscIncludes = "recordings+artist-credits+labels+release-groups";
    private const string ReleaseIncludes = DiscIncludes + "+discids";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static long lastRequest;
    private readonly Dictionary<string, byte[]?> cache = new(StringComparer.Ordinal);

    public static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    public async Task<IReadOnlyList<ReleaseChoice>> LookupAsync(DiscLayout disc, CancellationToken token)
    {
        byte[]? exact = await GetAsync($"https://musicbrainz.org/ws/2/discid/{Uri.EscapeDataString(disc.DiscId)}?inc={DiscIncludes}&cdstubs=no&fmt=json", true, token);
        if (exact is not null)
        {
            var choices = ParseDiscResponse(exact, disc, false);
            if (choices.Count > 0) return choices;
        }
        byte[]? fuzzy = await GetAsync($"https://musicbrainz.org/ws/2/discid/-?toc={Uri.EscapeDataString(disc.Toc)}&inc={DiscIncludes}&cdstubs=no&fmt=json", true, token);
        return fuzzy is null ? [] : ParseDiscResponse(fuzzy, disc, true);
    }

    public async Task<IReadOnlyList<ReleaseChoice>> SearchAsync(string album, string artist, CancellationToken token)
    {
        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var terms = new List<string>();
        if (!string.IsNullOrWhiteSpace(album)) terms.Add("release:" + Quote(album.Trim()));
        if (!string.IsNullOrWhiteSpace(artist)) terms.Add("artist:" + Quote(artist.Trim()));
        if (terms.Count == 0) throw new InvalidOperationException("Enter an album title or artist to search.");
        byte[]? bytes = await GetAsync("https://musicbrainz.org/ws/2/release/?query=" + Uri.EscapeDataString(string.Join(" AND ", terms)) + "&limit=25&fmt=json", true, token);
        if (bytes is null) return [];
        using var doc = JsonDocument.Parse(bytes);
        return JsonItems(doc.RootElement, "releases").Select(r => Summary(r, "Text search — select to compare tracks")).ToArray();
    }

    public async Task<IReadOnlyList<ReleaseChoice>> ReleaseAsync(string id, DiscLayout disc, CancellationToken token)
    {
        if (!Guid.TryParse(id, out _)) throw new InvalidDataException("Invalid MusicBrainz release identifier.");
        byte[]? bytes = await GetAsync($"https://musicbrainz.org/ws/2/release/{id}?inc={ReleaseIncludes}&fmt=json", true, token);
        if (bytes is null) return [];
        using var doc = JsonDocument.Parse(bytes);
        return MapRelease(doc.RootElement, disc, true, true);
    }

    public async Task<Artwork?> ArtworkAsync(string releaseId, CancellationToken token)
    {
        if (!Guid.TryParse(releaseId, out _)) return null;
        byte[]? bytes = await GetAsync($"https://coverartarchive.org/release/{releaseId}/front-500", false, token);
        return bytes is null ? null : Artwork.FromBytes(bytes);
    }

    private async Task<byte[]?> GetAsync(string url, bool musicBrainz, CancellationToken token)
    {
        // The gate also protects the cache. Artwork uses the same gate to avoid cache races.
        await Gate.WaitAsync(token);
        try
        {
            if (cache.TryGetValue(url, out var saved)) return saved;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (musicBrainz && lastRequest != 0)
                {
                    var wait = TimeSpan.FromSeconds(1.05) - Stopwatch.GetElapsedTime(lastRequest);
                    if (wait > TimeSpan.Zero) await Task.Delay(wait, token);
                }
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.UserAgent.ParseAdd(UserAgent);
                    if (musicBrainz) lastRequest = Stopwatch.GetTimestamp();
                    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                    if (response.StatusCode == HttpStatusCode.NotFound) { cache[url] = null; return null; }
                    bool retryable = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500;
                    if (retryable && attempt < 2)
                    {
                        var retryAfter = response.Headers.RetryAfter;
                        var delay = retryAfter?.Delta ?? (retryAfter?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(1 << attempt);
                        if (delay > TimeSpan.FromSeconds(30)) throw new IOException("Metadata provider is busy. Retry later or enter information manually.");
                        await Task.Delay(delay < TimeSpan.Zero ? TimeSpan.Zero : delay, token);
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    int max = musicBrainz ? 8 * 1024 * 1024 : Artwork.MaxBytes;
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(25));
                    await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                    using var output = new MemoryStream();
                    var buffer = new byte[8192];
                    int count;
                    while ((count = await stream.ReadAsync(buffer, timeout.Token)) > 0)
                    {
                        if (output.Length + count > max) throw new InvalidDataException("Metadata provider returned an oversized response.");
                        output.Write(buffer, 0, count);
                    }
                    // Keep the in-memory cache bounded; no personal data is stored remotely.
                    if (cache.Count >= 100) cache.Clear();
                    return cache[url] = output.ToArray();
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    if (attempt == 2) throw new IOException("Metadata request timed out. You can retry or enter information manually.");
                    await Task.Delay(TimeSpan.FromSeconds(1 << attempt), token);
                }
                catch (HttpRequestException ex)
                {
                    if (attempt == 2 || ex.StatusCode is not null) throw new IOException("Could not retrieve metadata: " + ex.Message, ex);
                    await Task.Delay(TimeSpan.FromSeconds(1 << attempt), token);
                }
            }
            throw new IOException("Metadata provider did not respond.");
        }
        finally { Gate.Release(); }
    }

    public static IReadOnlyList<ReleaseChoice> ParseDiscResponse(byte[] json, DiscLayout disc, bool approximate)
    {
        using var doc = JsonDocument.Parse(json);
        return JsonItems(doc.RootElement, "releases").SelectMany(r => MapRelease(r, disc, approximate, false)).ToArray();
    }

    private static IReadOnlyList<ReleaseChoice> MapRelease(JsonElement release, DiscLayout disc, bool approximate, bool manualSearch)
    {
        var matches = new List<ReleaseChoice>();
        var media = JsonItems(release, "media").ToArray();
        foreach (var medium in media)
        {
            var tracks = JsonItems(medium, "tracks").ToArray();
            if (tracks.Length != disc.Tracks.Count || JsonItems(medium, "data-tracks").Any()) continue;
            bool exactId = JsonItems(medium, "discs").Any(d => Text(d, "id") == disc.DiscId);
            if (!approximate && !exactId) continue;
            bool badOrder = false, badLength = false, unknownLength = false;
            for (int i = 0; i < tracks.Length; i++)
            {
                if (Number(tracks[i], "position") != disc.Tracks[i].Number) badOrder = true;
                int length = Number(tracks[i], "length");
                if (length <= 0) unknownLength = true;
                else if (Math.Abs((long)length - disc.Tracks[i].Milliseconds) > 2000) badLength = true;
            }
            if (badOrder || badLength || (approximate && unknownLength && !manualSearch)) continue;
            string artist = Credits(release);
            var album = new AlbumMetadata
            {
                Title = Text(release, "title"), Artist = artist, Date = Text(release, "date"),
                DiscNumber = Number(medium, "position"), DiscTotal = media.Max(m => Number(m, "position")),
                ReleaseId = Text(release, "id"), ReleaseGroupId = Text(Object(release, "release-group"), "id"),
                Tracks = tracks.Select((t, i) => new TrackMetadata
                {
                    Number = disc.Tracks[i].Number, Title = Text(t, "title"), Artist = Credits(t) is { Length: > 0 } credit ? credit : Credits(Object(t, "recording")),
                    RecordingId = Text(Object(t, "recording"), "id"), TrackId = Text(t, "id"), Duration = disc.Tracks[i].Duration
                }).ToList()
            };
            if (album.DiscNumber < 1 || album.DiscTotal < album.DiscNumber) continue;
            string match = exactId ? "Disc ID match — review edition" : "Approximate match — compare this edition";
            if (unknownLength) match += "; some durations unavailable";
            match += $" · Disc {album.DiscNumber}/{album.DiscTotal}";
            matches.Add(Summary(release, match) with { Album = album });
        }
        return matches;
    }

    private static ReleaseChoice Summary(JsonElement r, string match)
    {
        var labels = JsonItems(r, "label-info").ToArray();
        return new(Text(r, "id"), Text(r, "title"), Credits(r), Text(r, "country"), Text(r, "date"),
            string.Join(", ", labels.Select(l => Text(Object(l, "label"), "name")).Where(s => s.Length > 0).Distinct()),
            string.Join(", ", labels.Select(l => Text(l, "catalog-number")).Where(s => s.Length > 0).Distinct()), Text(r, "barcode"), match);
    }

    private static string Credits(JsonElement parent) => string.Concat(JsonItems(parent, "artist-credit").Select(c =>
        (Text(c, "name") is { Length: > 0 } name ? name : Text(Object(c, "artist"), "name")) + Text(c, "joinphrase")));
    private static JsonElement Object(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var value) ? value : default;
    private static string Text(JsonElement e, string key) => Object(e, key) is var value && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    private static int Number(JsonElement e, string key) => Object(e, key) is var value && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n : 0;
    private static IEnumerable<JsonElement> JsonItems(JsonElement e, string key) => Object(e, key) is var a && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];
}
