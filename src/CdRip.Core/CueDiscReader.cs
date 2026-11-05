using CUETools.Codecs;
using CUETools.Ripper;
using CUETools.Ripper.SCSI;

namespace CdRip.Core;

public sealed class CueDiscReader : IDiscReader
{
    public IReadOnlyList<string> Drives() => CDDrivesList.DrivesAvailable().Select(c => $"{c}:").ToArray();

    public IDiscSession Open(string drive, CancellationToken token, IProgress<RipProgress>? progress = null)
    {
        if (drive.Length != 2 || !char.IsAsciiLetter(drive[0]) || drive[1] != ':')
            throw new ArgumentException("Select an optical drive, for example D:.");
        token.ThrowIfCancellationRequested();
        var reader = CreateReader();
        reader.ReadProgress += (_, e) =>
        {
            token.ThrowIfCancellationRequested();
            double fraction = reader.TOC is { AudioLength: > 0 } layout ? Math.Clamp(e.Position / (double)layout.AudioLength, 0, 1) : 0;
            progress?.Report(new(fraction, $"{e.Action} (read pass {e.Pass + 1}; retry errors {e.ErrorsCount})"));
        };
        try
        {
            reader.Open(char.ToUpperInvariant(drive[0]));
            // This setter requires the retry array initialized by Open/Position.
            reader.CorrectionQuality = 1;
            token.ThrowIfCancellationRequested();
            var toc = reader.TOC;
            if (toc.AudioTracks == 0) throw new InvalidOperationException("This disc contains no audio tracks.");
            if (toc.AudioTracks != toc.TrackCount || toc.FirstAudio != 1)
                throw new NotSupportedException("Mixed-mode discs are not supported in this version. Use an audio-only CD.");
            if (toc[1].Start != 0 || toc[1].Pregap != 0)
                throw new NotSupportedException("This disc has hidden audio before track 1. This version cannot preserve that layout.");
            var tracks = Enumerable.Range(1, toc.TrackCount).Select(i =>
            {
                if (toc[i].PreEmphasis) throw new NotSupportedException("This CD uses pre-emphasis. De-emphasis playback support is outside this version's scope.");
                return new DiscTrack(i, checked((int)toc[i].Start), checked((int)toc[i].Length));
            }).ToArray();
            if (tracks.Any(t => t.SectorCount <= 0) || tracks.Zip(tracks.Skip(1)).Any(p => p.First.StartSector + p.First.SectorCount != p.Second.StartSector))
                throw new NotSupportedException("This disc has unsupported non-contiguous audio boundaries.");
            var layout = new DiscLayout(toc.MusicBrainzId, toc.MusicBrainzTOC, checked((int)toc.Leadout), tracks);
            return new Session(reader, layout, token);
        }
        catch { reader.Dispose(); throw; }
    }

    internal static CDDriveReader CreateReader() => new() { Timeout = 10, DriveOffset = 0, DriveC2ErrorMode = 0 };

    private sealed class Session(CDDriveReader reader, DiscLayout layout, CancellationToken token) : IDiscSession
    {
        public DiscLayout Layout => layout;
        public string Description => $"{reader.RipperVersion}; {reader.ARName}; secure quality=1; C2 disabled; applied offset=0 samples (uncalibrated)";
        public int Read(AudioBuffer buffer, int maxSamples)
        {
            token.ThrowIfCancellationRequested();
            return reader.Read(buffer, maxSamples);
        }
        public void CheckTrack(DiscTrack track)
        {
            // FailedSectors is cached by CUETools; later prefetches do not invalidate it.
            // Read the live retry state so later-track errors cannot inherit a clean first-track snapshot.
            int exhausted = (16 << reader.CorrectionQuality) + 1;
            for (int s = track.StartSector; s < track.StartSector + track.SectorCount; s++)
                if (reader.RetryCount[s] == exhausted) throw new IOException($"Track {track.Number} has an unrecoverable read error at sector {s}. It was not saved.");
        }
        public void Dispose() => reader.Dispose();
    }
}
