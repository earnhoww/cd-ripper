using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CdRip.Core;
using CUETools.CDImage;
using CUETools.Codecs;
using CUETools.Ripper.SCSI;
using System.Reflection;

// Explicit opt-in: exercise production requests against MusicBrainz without a drive.
// Keep ordinary CI tests deterministic and offline.
if (args is ["--live-metadata"])
{
    using var http = MetadataClient.CreateHttpClient();
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    var client = new MetadataClient(http);
    var toc = new CDImageLayout("0 22617 41737 58167 71952 91225 104502 115230 132015 143782 159720 174447 267107");
    var disc = new DiscLayout(toc.MusicBrainzId, toc.MusicBrainzTOC, (int)toc.Leadout,
        Enumerable.Range(1, toc.TrackCount).Select(i => new DiscTrack(i, (int)toc[i].Start, (int)toc[i].Length)).ToArray());
    try
    {
        var exact = await client.LookupAsync(disc, timeout.Token);
        True(exact.Count > 0);
        Console.WriteLine($"PASS Live Disc ID lookup: {exact.Count} matching editions.");
        var fuzzy = await client.LookupAsync(disc with { DiscId = new string('A', 27) + "-" }, timeout.Token);
        True(fuzzy.Count > 0);
        Console.WriteLine($"PASS Live TOC fallback: {fuzzy.Count} matching editions.");
        var release = await client.ReleaseAsync(exact[0].Id, disc, timeout.Token);
        True(release.Count > 0);
        Console.WriteLine("PASS Live release details: matching medium and track list received.");
        return 0;
    }
    catch (Exception ex) { Console.Error.WriteLine("FAIL Live metadata: " + ex.Message); return 1; }
}

int failures = 0;
await Test("Real adapter constructs its reader before drive initialization", () =>
{
    using var reader = CueDiscReader.CreateReader();
    Equal(1, reader.CorrectionQuality); Equal(0, reader.DriveOffset); Equal(0, reader.DriveC2ErrorMode); Equal(10, reader.Timeout);
    return Task.CompletedTask;
});
await Test("Windows filenames and Unicode", () =>
{
    Equal("_CON", OutputPaths.SafeName("CON"));
    Equal("_Lpt1.txt", OutputPaths.SafeName("Lpt1.txt"));
    Equal("_COM¹", OutputPaths.SafeName("COM¹"));
    Equal("a_b_c", OutputPaths.SafeName("a/b:c"));
    Equal("Untitled", OutputPaths.SafeName(".. "));
    Equal("東京 한국 café", OutputPaths.SafeName("東京 한국 café"));
    Equal("a", OutputPaths.SafeName("a🎵", 2));
    True(!OutputPaths.SafeName("../escape").Contains('/'));
    return Task.CompletedTask;
});
await Test("Established Disc ID implementation matches documented vector", () =>
{
    // Official MusicBrainz API example TOC; CUETools takes sector offsets without +150.
    var toc = new CDImageLayout("0 22617 41737 58167 71952 91225 104502 115230 132015 143782 159720 174447 267107");
    Equal("I5l9cCSFccLKFEKS.7wqSZAorPU-", toc.MusicBrainzId);
    return Task.CompletedTask;
});
await Test("Tagged FLAC round trip, artwork, contiguous boundaries and collisions", async () =>
{
    using var temp = new TempFolder();
    var disc = Fixture.Disc;
    var album = Fixture.Album;
    var artwork = Artwork.FromBytes(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aG1sAAAAASUVORK5CYII="));
    var job = new RipJob(new FakeReader());
    var first = await job.RunAsync("D:", disc, album, artwork, temp.Path, null, default);
    Equal(RipStatus.Completed, first.Status, first.Message);
    Equal(2, first.CompletedTracks);
    True(File.Exists(System.IO.Path.Combine(first.Folder, "cover.png")));
    var files = Directory.GetFiles(first.Folder, "*.flac").OrderBy(p => p).ToArray();
    Equal(2, files.Length);
    long position = 0;
    foreach (var (track, index) in disc.Tracks.Select((t, i) => (t, i)))
    {
        byte[] expected = FakeReader.Bytes(position, (int)track.Samples);
        AudioFiles.ValidateFlac(files[index], track.Samples, MD5.HashData(expected), default);
        AudioFiles.ValidateTags(files[index], album, album.Tracks[index], disc.DiscId, artwork);
        position += track.Samples;
    }
    byte[] before = File.ReadAllBytes(files[0]);
    var second = await job.RunAsync("D:", disc, album, artwork, temp.Path, null, default);
    Equal(RipStatus.Completed, second.Status, second.Message);
    True(first.Folder != second.Folder);
    True(before.SequenceEqual(File.ReadAllBytes(files[0])));
    True(!Directory.EnumerateDirectories(temp.Path, ".cd-rip-*", SearchOption.TopDirectoryOnly).Any());
});
await Test("Cancellation preserves completed tracks and removes incomplete audio", async () =>
{
    using var temp = new TempFolder();
    using var cts = new CancellationTokenSource();
    var reader = new FakeReader { OnRead = n => { if (n > Fixture.Disc.Tracks[0].Samples + 1000) cts.Cancel(); } };
    var result = await new RipJob(reader).RunAsync("D:", Fixture.Disc, Fixture.Album, null, temp.Path, null, cts.Token);
    Equal(RipStatus.Cancelled, result.Status, result.Message);
    Equal(1, result.CompletedTracks);
    Equal(1, Directory.GetFiles(result.Folder, "*.flac", SearchOption.AllDirectories).Length);
    Equal(0, Directory.GetFiles(result.Folder, "*.partial", SearchOption.AllDirectories).Length);
    True(reader.Disposed);
});
await Test("Read errors never finalize the failed track", async () =>
{
    using var temp = new TempFolder();
    var reader = new FakeReader { FailTrack = 2 };
    var result = await new RipJob(reader).RunAsync("D:", Fixture.Disc, Fixture.Album, null, temp.Path, null, default);
    Equal(RipStatus.Failed, result.Status);
    Equal(1, result.CompletedTracks);
    Equal(0, Directory.GetFiles(result.Folder, "*.partial", SearchOption.AllDirectories).Length);
    True(reader.Disposed);
});
await Test("Real adapter detects later-track errors after a clean first track", () =>
{
    // Inject only TOC/retry state. No drive is opened and no native I/O is performed.
    using var reader = new CDDriveReader();
    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
    typeof(CDDriveReader).GetField("_toc", flags)!.SetValue(reader, new CDImageLayout("0 225 450"));
    var retries = new byte[450];
    typeof(CDDriveReader).GetField("m_retryCount", flags)!.SetValue(reader, retries);
    var sessionType = typeof(CueDiscReader).GetNestedType("Session", BindingFlags.NonPublic)!;
    using var session = (IDiscSession)Activator.CreateInstance(sessionType, reader, Fixture.Disc, CancellationToken.None)!;
    session.CheckTrack(Fixture.Disc.Tracks[0]);
    retries[300] = (byte)((16 << reader.CorrectionQuality) + 1);
    Throws(() => session.CheckTrack(Fixture.Disc.Tracks[1]));
    return Task.CompletedTask;
});
await Test("Disc swap stops extraction", async () =>
{
    using var temp = new TempFolder();
    var reader = new FakeReader { Layout = Fixture.Disc with { DiscId = "changed" } };
    var result = await new RipJob(reader).RunAsync("D:", Fixture.Disc, Fixture.Album, null, temp.Path, null, default);
    Equal(RipStatus.Failed, result.Status);
    Equal(0, result.CompletedTracks);
    Equal(0L, reader.Position);
});
await Test("Log-write failure returns retained tracks and a recovery folder", async () =>
{
    using var temp = new TempFolder();
    FileStream? lockedLog = null;
    var reader = new FakeReader { OnRead = _ =>
    {
        if (lockedLog is null)
        {
            string stage = Directory.GetDirectories(temp.Path, ".cd-rip-*").Single();
            lockedLog = new FileStream(System.IO.Path.Combine(stage, "rip.log"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        }
    } };
    try
    {
        var result = await new RipJob(reader).RunAsync("D:", Fixture.Disc, Fixture.Album, null, temp.Path, null, default);
        Equal(RipStatus.Failed, result.Status); Equal(2, result.CompletedTracks);
        True(result.Message.Contains("Could not write rip log")); True(Directory.Exists(result.Folder));
        Equal(2, Directory.GetFiles(result.Folder, "*.flac", SearchOption.AllDirectories).Length);
    }
    finally { lockedLog?.Dispose(); }
});
await Test("Cleanup failure is visible and keeps a recovery folder", async () =>
{
    using var temp = new TempFolder(); using var cts = new CancellationTokenSource();
    FileStream? lockedPartial = null;
    var reader = new FakeReader
    {
        OnRead = n => { if (n > Fixture.Disc.Tracks[0].Samples + 1000) cts.Cancel(); },
        OnDispose = () =>
        {
            string stage = Directory.GetDirectories(temp.Path, ".cd-rip-*").Single();
            string partial = Directory.GetFiles(stage, "*.partial", SearchOption.AllDirectories).Single();
            lockedPartial = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
    };
    try
    {
        var result = await new RipJob(reader).RunAsync("D:", Fixture.Disc, Fixture.Album, null, temp.Path, null, cts.Token);
        Equal(RipStatus.Failed, result.Status); Equal(1, result.CompletedTracks);
        True(result.Message.Contains("Incomplete file could not be removed")); True(Directory.Exists(result.Folder));
        Equal(1, Directory.GetFiles(result.Folder, "*.flac", SearchOption.AllDirectories).Length);
    }
    finally { lockedPartial?.Dispose(); }
});
await Test("Publication collision with a file keeps staging accessible", async () =>
{
    using var temp = new TempFolder();
    string blockingFile = System.IO.Path.Combine(temp.Path, OutputPaths.SafeName(Fixture.Album.Artist, 48));
    File.WriteAllText(blockingFile, "pre-existing file");
    var result = await new RipJob(new FakeReader()).RunAsync("D:", Fixture.Disc, Fixture.Album, null, temp.Path, null, default);
    Equal(RipStatus.Failed, result.Status); Equal(2, result.CompletedTracks);
    True(Directory.Exists(result.Folder)); True(result.Message.Contains("Could not finalize folder"));
    Equal("pre-existing file", File.ReadAllText(blockingFile));
});
await Test("Corrupted FLAC fails validation", async () =>
{
    using var temp = new TempFolder();
    var result = await new RipJob(new FakeReader()).RunAsync("D:", Fixture.Disc, Fixture.Album, null, temp.Path, null, default);
    var file = Directory.GetFiles(result.Folder, "*.flac")[0];
    using (var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite))
    { stream.Position = stream.Length - 12; int value = stream.ReadByte(); stream.Position--; stream.WriteByte((byte)(value ^ 0x5a)); }
    Throws(() => AudioFiles.ValidateFlac(file, Fixture.Disc.Tracks[0].Samples, MD5.HashData(FakeReader.Bytes(0, (int)Fixture.Disc.Tracks[0].Samples)), default));
});
await Test("Multi-disc output keeps its medium number", async () =>
{
    using var temp = new TempFolder();
    var album = Fixture.Album; album.DiscNumber = 2; album.DiscTotal = 3;
    var result = await new RipJob(new FakeReader()).RunAsync("D:", Fixture.Disc, album, null, temp.Path, null, default);
    Equal(RipStatus.Completed, result.Status, result.Message);
    Equal(2, Directory.GetFiles(System.IO.Path.Combine(result.Folder, "Disc 02"), "*.flac").Length);
});

await Test("Disc matching selects the right medium and keeps ambiguous editions", () =>
{
    var choices = MetadataClient.ParseDiscResponse(Fixture.MetadataJson, Fixture.Disc, false);
    Equal(2, choices.Count);
    var album = choices[0].Album!;
    Equal(2, album.DiscNumber); Equal(2, album.DiscTotal); Equal(2, album.Tracks.Count);
    Equal("한국 노래", album.Tracks[0].Title); Equal("가수 & 歌手", album.Tracks[0].Artist);
    Equal("Track Artist", album.Tracks[1].Artist); Equal("Various Artists", album.Artist);
    Equal("CAT-001", choices[0].Catalogue); Equal("1234567890", choices[0].Barcode);
    return Task.CompletedTask;
});
await Test("Wrong track order, duration, mixed media and unknown fuzzy lengths are rejected", () =>
{
    foreach (string kind in new[] { "order", "length", "data", "unknown" })
    {
        var json = JsonNode.Parse(Fixture.MetadataJson)!;
        foreach (var release in json["releases"]!.AsArray())
            foreach (var medium in release!["media"]!.AsArray())
            {
                if (kind == "order") medium!["tracks"]![0]!["position"] = 2;
                if (kind == "length") medium!["tracks"]![0]!["length"] = 90000;
                if (kind == "data") medium!["data-tracks"] = new JsonArray(new JsonObject { ["position"] = 3 });
                if (kind == "unknown") medium!["tracks"]![0]!["length"] = null;
            }
        Equal(0, MetadataClient.ParseDiscResponse(Encoding.UTF8.GetBytes(json.ToJsonString()), Fixture.Disc, kind == "unknown").Count, kind);
    }
    return Task.CompletedTask;
});
await Test("TOC fuzzy matches are visibly approximate", () =>
{
    var choices = MetadataClient.ParseDiscResponse(Fixture.MetadataJson, Fixture.Disc with { DiscId = "unknown" }, true);
    Equal(2, choices.Count); True(choices.All(c => c.Match.StartsWith("Approximate")));
    return Task.CompletedTask;
});
await Test("HTTP retry, process-wide pacing, identification and session cache", async () =>
{
    var handler = new StubHttp(
        new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
        new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Fixture.MetadataJson) });
    using var http = new HttpClient(handler);
    var client = new MetadataClient(http);
    Equal(2, (await client.LookupAsync(Fixture.Disc, default)).Count);
    Equal(2, (await client.LookupAsync(Fixture.Disc, default)).Count);
    Equal(2, handler.Times.Count);
    True(handler.Times[1] - handler.Times[0] >= TimeSpan.FromSeconds(1));
    True(handler.Agents.All(a => a.Contains("AccountFreeCdRip/0.1.0") && a.Contains("github.com/earnhoww/cd-ripper")));
});
await Test("404 performs labelled TOC fallback and artwork 404 is unavailable", async () =>
{
    var handler = new StubHttp(
        new HttpResponseMessage(HttpStatusCode.NotFound),
        new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Fixture.MetadataJson) },
        new HttpResponseMessage(HttpStatusCode.NotFound));
    using var http = new HttpClient(handler);
    var client = new MetadataClient(http);
    var result = await client.LookupAsync(Fixture.Disc with { DiscId = "unknown" }, default);
    Equal(2, result.Count); True(result.All(c => c.Match.StartsWith("Approximate")));
    True(handler.Urls[1].Contains("discid/-?toc="));
    True(handler.Urls.Take(2).All(url => !QueryIncludes(url).Contains("discids")));
    True(await client.ArtworkAsync("11111111-1111-1111-1111-111111111111", default) is null);
});
await Test("Disc ID and release lookups use resource-specific include options", async () =>
{
    using var fixture = JsonDocument.Parse(Fixture.MetadataJson);
    var handler = new StubHttp(
        new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Fixture.MetadataJson) },
        new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(fixture.RootElement.GetProperty("releases")[0].GetRawText()) });
    using var http = new HttpClient(handler);
    var client = new MetadataClient(http);
    var exact = await client.LookupAsync(Fixture.Disc, default);
    Equal(2, exact.Count);
    True(!QueryIncludes(handler.Urls[0]).Contains("discids"));
    var release = await client.ReleaseAsync(exact[0].Id, Fixture.Disc, default);
    Equal(1, release.Count); Equal(2, release[0].Album!.DiscNumber);
    True(QueryIncludes(handler.Urls[1]).Contains("discids"));
    foreach (var url in handler.Urls)
        True(new[] { "recordings", "artist-credits", "labels", "release-groups" }.All(include => QueryIncludes(url).Contains(include)));
});
await Test("HTTP service failure has bounded retries, not a false no-match", async () =>
{
    var handler = new StubHttp(Enumerable.Range(0, 3).Select(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)).ToArray());
    using var http = new HttpClient(handler);
    bool failed = false;
    try { await new MetadataClient(http).LookupAsync(Fixture.Disc, default); }
    catch (IOException) { failed = true; }
    True(failed); Equal(3, handler.Times.Count);
});
await Test("Cancellation interrupts HTTP pacing", async () =>
{
    var handler = new StubHttp(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Fixture.MetadataJson) });
    using var http = new HttpClient(handler);
    using var cts = new CancellationTokenSource(); cts.Cancel();
    bool cancelled = false;
    try { await new MetadataClient(http).LookupAsync(Fixture.Disc, cts.Token); }
    catch (OperationCanceledException) { cancelled = true; }
    True(cancelled); Equal(0, handler.Times.Count);
});

Console.WriteLine(failures == 0 ? "All checks passed. Synthetic audio only; no optical hardware tested." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

async Task Test(string name, Func<Task> action)
{
    try { await action(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures++; Console.Error.WriteLine("FAIL " + name + ": " + ex); }
}
static void True(bool value) { if (!value) throw new Exception("Expected true."); }
static void Equal<T>(T expected, T actual, string? detail = null)
{ if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}; got {actual}. {detail}"); }
static void Throws(Action action) { try { action(); } catch { return; } throw new Exception("Expected an exception."); }
static string[] QueryIncludes(string url)
{
    string value = new Uri(url).Query.TrimStart('?').Split('&').Single(part => part.StartsWith("inc=", StringComparison.Ordinal))[4..];
    return Uri.UnescapeDataString(value.Replace('+', ' ')).Split(' ');
}

internal static class Fixture
{
    public static byte[] MetadataJson => File.ReadAllBytes(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "discid.json"));
    public static DiscLayout Disc => new("fixture-disc", "1 2 600 150 375", 450,
        [new(1, 0, 225), new(2, 225, 225)]);
    public static AlbumMetadata Album => new()
    {
        Title = "앨범 東京", Artist = "Various Artists", Date = "2024-03-02", ReleaseId = "release-id", ReleaseGroupId = "group-id",
        Tracks = [new() { Number = 1, Title = "a/b", Artist = "한국 가수", RecordingId = "recording-1", TrackId = "track-1" },
                  new() { Number = 2, Title = "a:b", Artist = "歌手 café", RecordingId = "recording-2", TrackId = "track-2" }]
    };
}
internal sealed class StubHttp(params HttpResponseMessage[] responses) : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> pending = new(responses);
    public List<DateTimeOffset> Times { get; } = [];
    public List<string> Agents { get; } = [];
    public List<string> Urls { get; } = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); Times.Add(DateTimeOffset.UtcNow);
        Agents.Add(request.Headers.UserAgent.ToString()); Urls.Add(request.RequestUri!.ToString());
        if (pending.Count == 0) throw new Exception("Unexpected HTTP request.");
        return Task.FromResult(pending.Dequeue());
    }
}
internal sealed class FakeReader : IDiscReader, IDiscSession
{
    public DiscLayout Layout { get; init; } = Fixture.Disc;
    public string Description => "Synthetic fixture; no drive hardware";
    public bool Disposed { get; private set; }
    public long Position { get; private set; }
    public int FailTrack { get; init; }
    public Action<long>? OnRead { get; init; }
    public Action? OnDispose { get; init; }
    private CancellationToken token;
    public IReadOnlyList<string> Drives() => ["D:"];
    public IDiscSession Open(string drive, CancellationToken cancellation, IProgress<RipProgress>? progress = null)
    { token = cancellation; Position = 0; Disposed = false; return this; }
    public int Read(AudioBuffer buffer, int maxSamples)
    {
        token.ThrowIfCancellationRequested();
        int count = (int)Math.Min(maxSamples, Layout.Samples - Position);
        buffer.Prepare(Bytes(Position, count), count);
        Position += count;
        OnRead?.Invoke(Position);
        return count;
    }
    public static byte[] Bytes(long position, int count)
    {
        var data = new byte[count * 4];
        for (int i = 0; i < count * 2; i++)
        {
            short sample = (short)(((position * 2 + i) * 37) % 65536 - 32768);
            data[2 * i] = (byte)sample; data[2 * i + 1] = (byte)(sample >> 8);
        }
        return data;
    }
    public void CheckTrack(DiscTrack track) { if (track.Number == FailTrack) throw new IOException("Unrecoverable read error"); }
    public void Dispose() { Disposed = true; OnDispose?.Invoke(); }
}
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cdr-" + Guid.NewGuid().ToString("N")[..8]);
    public TempFolder() => Directory.CreateDirectory(Path);
    public void Dispose() => Directory.Delete(Path, true);
}
