using CUETools.Codecs;

namespace CdRip.Core;

public sealed record DiscTrack(int Number, int StartSector, int SectorCount)
{
    public long Samples => (long)SectorCount * 588;
    public int Milliseconds => (int)((long)SectorCount * 1000 / 75);
    public string Duration => TimeSpan.FromMilliseconds(Milliseconds).ToString(@"mm\:ss");
}

public sealed record DiscLayout(string DiscId, string Toc, int LeadOutSector, IReadOnlyList<DiscTrack> Tracks)
{
    public long Samples => Tracks.Sum(t => t.Samples);
    public bool SameDisc(DiscLayout other) => DiscId == other.DiscId && Toc == other.Toc && Tracks.SequenceEqual(other.Tracks);
}

public sealed class TrackMetadata
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string RecordingId { get; set; } = "";
    public string TrackId { get; set; } = "";
    public string Duration { get; set; } = "";
    public TrackMetadata Copy() => (TrackMetadata)MemberwiseClone();
}

public sealed class AlbumMetadata
{
    public string Title { get; set; } = "Unknown Album";
    public string Artist { get; set; } = "Unknown Artist";
    public string Date { get; set; } = "";
    public int DiscNumber { get; set; } = 1;
    public int DiscTotal { get; set; } = 1;
    public string ReleaseId { get; set; } = "";
    public string ReleaseGroupId { get; set; } = "";
    public List<TrackMetadata> Tracks { get; set; } = [];
    public AlbumMetadata Copy() => new()
    {
        Title = Title, Artist = Artist, Date = Date, DiscNumber = DiscNumber, DiscTotal = DiscTotal,
        ReleaseId = ReleaseId, ReleaseGroupId = ReleaseGroupId, Tracks = Tracks.Select(t => t.Copy()).ToList()
    };
    public static AlbumMetadata Manual(DiscLayout disc) => new()
    {
        Tracks = disc.Tracks.Select(t => new TrackMetadata { Number = t.Number, Title = $"Track {t.Number:00}", Duration = t.Duration }).ToList()
    };
    public void Validate(DiscLayout disc)
    {
        if (string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Artist))
            throw new InvalidOperationException("Enter an album title and album artist.");
        if (DiscNumber < 1 || DiscTotal < DiscNumber || DiscTotal > 999)
            throw new InvalidOperationException("Disc number and total must be between 1 and 999; total must include this disc.");
        if (Tracks.Count != disc.Tracks.Count || !Tracks.Select(t => t.Number).SequenceEqual(disc.Tracks.Select(t => t.Number)))
            throw new InvalidOperationException("Metadata track order does not match the inserted disc.");
        if (Tracks.Any(t => string.IsNullOrWhiteSpace(t.Title))) throw new InvalidOperationException("Enter a title for every track.");
    }
}

public interface IDiscReader
{
    IReadOnlyList<string> Drives();
    IDiscSession Open(string drive, CancellationToken token, IProgress<RipProgress>? progress = null);
}

public interface IDiscSession : IDisposable
{
    DiscLayout Layout { get; }
    string Description { get; }
    int Read(AudioBuffer buffer, int maxSamples);
    void CheckTrack(DiscTrack track);
}

public sealed record RipProgress(double Fraction, string Message);
public enum RipStatus { Completed, Cancelled, Failed }
public sealed record RipResult(RipStatus Status, string Folder, int CompletedTracks, string Message);
