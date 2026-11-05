using System.Text.Json;
using CdRip.Core;

Console.OutputEncoding = System.Text.Encoding.UTF8;
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    var reader = new CueDiscReader();
    if (args.Length == 0 || args is ["drives"])
    {
        var drives = reader.Drives();
        Console.WriteLine(drives.Count == 0 ? "No optical drives found." : string.Join(Environment.NewLine, drives));
        return drives.Count == 0 ? 2 : 0;
    }
    if (args.Length < 2 || (args[0] != "toc" && args[0] != "rip") || (args[0] == "rip" && args.Length != 3))
    {
        Console.Error.WriteLine("Usage: CdRip.Diagnostics drives | toc D: | rip D: <existing-destination-folder>\nCtrl+C cancels; completed tracks are retained.");
        return 1;
    }
    DiscLayout disc;
    using (var session = reader.Open(args[1], cancellation.Token))
    {
        disc = session.Layout;
        Console.WriteLine(session.Description);
        Console.WriteLine(JsonSerializer.Serialize(disc, new JsonSerializerOptions { WriteIndented = true }));
    }
    if (args[0] == "toc") return 0;
    var result = await new RipJob(reader).RunAsync(args[1], disc, AlbumMetadata.Manual(disc), null, args[2],
        new Progress<RipProgress>(p => Console.WriteLine($"{p.Fraction:P0} {p.Message}")), cancellation.Token);
    Console.WriteLine(result.Message);
    Console.WriteLine("Output: " + result.Folder);
    return result.Status == RipStatus.Completed ? 0 : result.Status == RipStatus.Cancelled ? 130 : 1;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 130; }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
