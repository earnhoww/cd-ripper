using System.Security.Cryptography;
using CUETools.Codecs;
using CUETools.Codecs.Flake;

namespace CdRip.Core;

public sealed record Artwork(byte[] Bytes, string MimeType, string Extension)
{
    public const int MaxBytes = 20 * 1024 * 1024;
    public static Artwork FromBytes(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Artwork must be smaller than 20 MB.");
        if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}))
            return new(bytes, "image/png", ".png");
        if (bytes.Length >= 4 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255)
            return new(bytes, "image/jpeg", ".jpg");
        throw new InvalidDataException("Choose a JPEG or PNG image.");
    }
}

public static class AudioFiles
{
    public static readonly AudioPCMConfig CdPcm = new(16, 2, 44100);

    public static byte[] EncodeTrack(IDiscSession source, DiscTrack track, string path, CancellationToken token, Action<long>? progress = null)
    {
        // CreateNew prevents the encoder's default FileMode.Create from ever replacing a file.
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var encoder = new AudioEncoder(new EncoderSettings { PCM = CdPcm, EncoderMode = "5", DoMD5 = true, DoVerify = true }, path, output)
        { FinalSampleCount = track.Samples };
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var buffer = new AudioBuffer(CdPcm, 16384);
        long read = 0;
        try
        {
            while (read < track.Samples)
            {
                token.ThrowIfCancellationRequested();
                int count = source.Read(buffer, (int)Math.Min(16384, track.Samples - read));
                if (count <= 0 || count != buffer.Length || read + count > track.Samples)
                    throw new IOException($"Unexpected audio length while reading track {track.Number}.");
                hash.AppendData(buffer.Bytes, 0, buffer.ByteLength);
                encoder.Write(buffer);
                read += count;
                progress?.Invoke(read);
            }
            source.CheckTrack(track);
            encoder.Close();
            return hash.GetHashAndReset();
        }
        catch
        {
            // The caller owns this newly created file and removes it on failure.
            output.Dispose();
            throw;
        }
    }

    public static void WriteTags(string path, AlbumMetadata album, TrackMetadata track, string discId, Artwork? art)
    {
        using var file = TagLib.File.Create(path, "taglib/flac", TagLib.ReadStyle.Average);
        var tags = (TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph, true);
        foreach (var (name, value) in Fields(album, track, discId)) tags.SetField(name, value);
        if (art is not null)
            file.Tag.Pictures = [new TagLib.Picture(new TagLib.ByteVector(art.Bytes))
            { MimeType = art.MimeType, Type = TagLib.PictureType.FrontCover, Description = "Front cover" }];
        file.Save();
    }

    public static void ValidateTags(string path, AlbumMetadata album, TrackMetadata track, string discId, Artwork? art)
    {
        using var file = TagLib.File.Create(path, "taglib/flac", TagLib.ReadStyle.Average);
        var tags = (TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph);
        foreach (var (name, value) in Fields(album, track, discId))
            if (!tags.GetField(name).SequenceEqual(new[] {value})) throw new InvalidDataException($"Tag validation failed: {name}.");
        if (art is not null && !file.Tag.Pictures.Any(p => p.Type == TagLib.PictureType.FrontCover && p.Data.Data.SequenceEqual(art.Bytes)))
            throw new InvalidDataException("Embedded front cover validation failed.");
    }

    private static Dictionary<string, string> Fields(AlbumMetadata a, TrackMetadata t, string discId)
    {
        var fields = new Dictionary<string, string>
        {
            ["TITLE"] = t.Title, ["ARTIST"] = string.IsNullOrWhiteSpace(t.Artist) ? a.Artist : t.Artist,
            ["ALBUM"] = a.Title, ["ALBUMARTIST"] = a.Artist,
            ["TRACKNUMBER"] = t.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["TRACKTOTAL"] = a.Tracks.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["DISCNUMBER"] = a.DiscNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["DISCTOTAL"] = a.DiscTotal.ToString(System.Globalization.CultureInfo.InvariantCulture), ["MUSICBRAINZ_DISCID"] = discId
        };
        if (a.Date.Length > 0) fields["DATE"] = a.Date;
        if (a.ReleaseId.Length > 0) fields["MUSICBRAINZ_ALBUMID"] = a.ReleaseId;
        if (a.ReleaseGroupId.Length > 0) fields["MUSICBRAINZ_RELEASEGROUPID"] = a.ReleaseGroupId;
        if (t.RecordingId.Length > 0) fields["MUSICBRAINZ_TRACKID"] = t.RecordingId;
        if (t.TrackId.Length > 0) fields["MUSICBRAINZ_RELEASETRACKID"] = t.TrackId;
        return fields;
    }

    public static void ValidateFlac(string path, long expectedSamples, byte[] expectedPcmHash, CancellationToken token)
    {
        using (var input = File.OpenRead(path))
        {
            Span<byte> header = stackalloc byte[42];
            input.ReadExactly(header);
            if (!header[..4].SequenceEqual("fLaC"u8) || (header[4] & 127) != 0 || header[7] != 34)
                throw new InvalidDataException("Invalid FLAC STREAMINFO.");
            if (!header[26..42].SequenceEqual(expectedPcmHash)) throw new InvalidDataException("FLAC stored PCM checksum differs from extracted audio.");
        }
        var decoder = new AudioDecoder(new DecoderSettings(), path) { DoCRC = true };
        try
        {
            if (decoder.PCM.SampleRate != 44100 || decoder.PCM.BitsPerSample != 16 || decoder.PCM.ChannelCount != 2 || decoder.Length != expectedSamples)
                throw new InvalidDataException("FLAC audio format or duration differs from the disc.");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            var buffer = new AudioBuffer(CdPcm, 16384);
            long total = 0;
            while (decoder.Read(buffer, -1) > 0)
            {
                token.ThrowIfCancellationRequested();
                total += buffer.Length;
                hash.AppendData(buffer.Bytes, 0, buffer.ByteLength);
            }
            if (total != expectedSamples || !hash.GetHashAndReset().SequenceEqual(expectedPcmHash))
                throw new InvalidDataException("FLAC decoded PCM differs from extracted audio.");
        }
        finally { decoder.Close(); }
    }
}
