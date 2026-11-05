using System.Text;

namespace CdRip.Core;

public static class OutputPaths
{
    public static string SafeName(string value, int maxLength = 64)
    {
        var invalid = "<>:\"/\\|?*";
        var builder = new StringBuilder();
        foreach (var rune in value.EnumerateRunes())
        {
            string text = rune.Value < 32 || invalid.Contains(rune.ToString(), StringComparison.Ordinal) ? "_" : rune.ToString();
            if (builder.Length + text.Length > maxLength) break;
            builder.Append(text);
        }
        string name = builder.ToString().Trim().TrimEnd('.', ' ');
        if (name.Length == 0) name = "Untitled";
        string stem = name.Split('.')[0];
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || System.Text.RegularExpressions.Regex.IsMatch(stem, @"^(COM|LPT)[1-9¹²³]$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            name = "_" + name;
        return name;
    }

    public static string AlbumBase(string root, AlbumMetadata album)
    {
        string path = Path.Combine(Path.GetFullPath(root), SafeName(album.Artist, 48), SafeName(album.Title, 48));
        // Leave room for a numbered directory, disc directory, file and staging suffix.
        if (path.Length > 140) throw new IOException("Choose a shorter destination path (the album path must be at most 140 characters).");
        return path;
    }

    public static string Publish(string staging, string albumBase)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(albumBase)!);
        for (int n = 0; n < 10000; n++)
        {
            string target = n == 0 ? albumBase : $"{albumBase} ({n + 1})";
            if (Directory.Exists(target) || File.Exists(target)) continue;
            try { Directory.Move(staging, target); return target; }
            catch (IOException) when (Directory.Exists(target) || File.Exists(target)) { }
        }
        throw new IOException("Could not allocate a fresh album folder. Completed files remain in staging.");
    }
}
