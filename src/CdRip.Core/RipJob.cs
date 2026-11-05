using System.Text.Json;

namespace CdRip.Core;

public sealed class RipJob(IDiscReader reader)
{
    public Task<RipResult> RunAsync(string drive, DiscLayout expectedDisc, AlbumMetadata metadata, Artwork? artwork,
        string destination, IProgress<RipProgress>? progress, CancellationToken token)
    {
        // Freeze editable data before starting background work.
        var album = metadata.Copy();
        album.Validate(expectedDisc);
        return Task.Run(() => Run(drive, expectedDisc, album, artwork, destination, progress, token), CancellationToken.None);
    }

    private RipResult Run(string drive, DiscLayout expected, AlbumMetadata album, Artwork? artwork, string destination,
        IProgress<RipProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string albumBase = OutputPaths.AlbumBase(destination, album);
        string root = Path.GetFullPath(destination);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Choose an existing destination folder.");
        var volume = new DriveInfo(Path.GetPathRoot(root)!);
        long required = expected.Samples * 4 + 64L * 1024 * 1024;
        if (volume.IsReady && volume.AvailableFreeSpace < required) throw new IOException("Not enough free space. Allow space for the uncompressed disc plus 64 MB.");
        string staging = Path.Combine(root, $".cd-rip-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        var log = new List<string> { $"CD Rip 0.1.0 | {DateTimeOffset.Now:O}", $"Disc ID: {expected.DiscId}", $"TOC: {expected.Toc}",
            $"Release: {album.ReleaseId}; medium {album.DiscNumber}/{album.DiscTotal}",
            "Gap policy: contiguous INDEX 01 to next INDEX 01; inter-track INDEX 00 audio appended to preceding track.",
            "No normalization, resampling or effects. No AccurateRip/CTDB verification performed. Drive offset is uncalibrated." };
        int completed = 0;
        RipStatus status;
        string message;
        string? partial = null;
        string? cleanupWarning = null;
        try
        {
            File.WriteAllText(Path.Combine(staging, "metadata.json"), JsonSerializer.Serialize(album, new JsonSerializerOptions { WriteIndented = true }));
            if (artwork is not null) File.WriteAllBytes(Path.Combine(staging, "cover" + artwork.Extension), artwork.Bytes);
            using var source = reader.Open(drive, token, progress);
            if (!expected.SameDisc(source.Layout)) throw new IOException("The disc changed after review. Refresh and review the inserted CD again.");
            log.Add("Engine: " + source.Description);
            string tracksFolder = album.DiscTotal > 1 ? Path.Combine(staging, $"Disc {album.DiscNumber:00}") : staging;
            Directory.CreateDirectory(tracksFolder);
            long samplesDone = 0;
            foreach (var track in expected.Tracks)
            {
                token.ThrowIfCancellationRequested();
                var tags = album.Tracks[track.Number - 1];
                string filename = $"{track.Number:00} - {OutputPaths.SafeName(tags.Title, 64)}.flac";
                string final = Path.Combine(tracksFolder, filename);
                partial = final + ".partial";
                long before = samplesDone;
                byte[] pcmHash = AudioFiles.EncodeTrack(source, track, partial, token, n =>
                    progress?.Report(new((double)(before + n) / expected.Samples, $"Reading track {track.Number}/{expected.Tracks.Count}: {tags.Title}")));
                token.ThrowIfCancellationRequested();
                // TagLib chooses the format from the file extension; give it the explicit FLAC MIME type below.
                AudioFiles.WriteTags(partial, album, tags, expected.DiscId, artwork);
                AudioFiles.ValidateTags(partial, album, tags, expected.DiscId, artwork);
                progress?.Report(new((double)(before + track.Samples) / expected.Samples, $"Checking FLAC integrity: track {track.Number}"));
                AudioFiles.ValidateFlac(partial, track.Samples, pcmHash, token);
                token.ThrowIfCancellationRequested();
                File.Move(partial, final);
                partial = null;
                completed++;
                samplesDone += track.Samples;
                log.Add($"Track {track.Number:00}: {track.Samples} samples; secure read completed; FLAC decoded PCM/MD5, CRC and tags checked; {filename}");
            }
            status = RipStatus.Completed;
            message = $"Saved {completed} tracks. FLAC integrity checked. No external checksum verification performed.";
        }
        catch (OperationCanceledException) { status = RipStatus.Cancelled; message = $"Cancelled. Kept {completed} completed tracks."; }
        catch (Exception ex) { status = RipStatus.Failed; message = $"Rip failed: {ex.Message} Kept {completed} completed tracks."; }
        finally
        {
            if (partial is not null && File.Exists(partial))
            {
                try { File.Delete(partial); }
                catch (Exception ex) { cleanupWarning = "Incomplete file could not be removed: " + partial + ": " + ex.Message; }
            }
        }
        if (cleanupWarning is not null) { status = RipStatus.Failed; message += " " + cleanupWarning; log.Add(cleanupWarning); }
        log.Add($"Result: {status}; {message}");
        try { File.WriteAllLines(Path.Combine(staging, "rip.log"), log); }
        catch (Exception ex) { status = RipStatus.Failed; message += " Could not write rip log: " + ex.Message; }
        string folder;
        try { folder = OutputPaths.Publish(staging, albumBase); }
        catch (Exception ex) { return new(RipStatus.Failed, staging, completed, message + " Could not finalize folder: " + ex.Message); }
        return new(status, folder, completed, message);
    }
}
