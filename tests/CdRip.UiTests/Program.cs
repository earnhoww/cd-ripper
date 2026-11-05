using System.Net;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using CdRip.Core;
using CdRip.Desktop;
using CUETools.Codecs;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // Load the production resources without its StartupUri, so no window is opened.
        var resources = (ResourceDictionary)Application.LoadComponent(new Uri("/CdRip;component/Styles.xaml", UriKind.Relative));
        app.Resources = resources;
        int result = 1;
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await CheckNoDrive();
                await CheckManualAndRefresh();
                Console.WriteLine("WPF checks passed. Windows instantiated without showing a window; no hardware/network accessed.");
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        });
        app.Run();
        return result;
    }

    private static async Task CheckNoDrive()
    {
        var window = new MainWindow(new TestReader { HasDrive = false }, new HttpClient(new NotFound()), new Preferences());
        try
        {
            await window.RefreshAsync();
            True(((TextBlock)window.FindName("Status")).Text.Contains("No optical drive"));
            True(!((Button)window.FindName("Rip")).IsEnabled);
            True(((Button)window.FindName("Cancel")).IsEnabled == false);
            Console.WriteLine("PASS WPF no-drive state");
        }
        finally { window.Close(); }
    }

    private static async Task CheckManualAndRefresh()
    {
        var reader = new TestReader();
        var window = new MainWindow(reader, new HttpClient(new NotFound()), new Preferences());
        try
        {
            await window.RefreshAsync();
            True(((TextBlock)window.FindName("Status")).Text.Contains("No matching album"));
            True(((Button)window.FindName("Rip")).IsEnabled);
            var title = (TextBox)window.FindName("AlbumTitle");
            title.Text = "한국 東京 café"; title.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            var tracks = (DataGrid)window.FindName("Tracks");
            var rows = ((IEnumerable<TrackMetadata>)tracks.ItemsSource).ToArray();
            rows[0].Title = "Edited track";
            await window.RefreshAsync();
            True(title.Text == "한국 東京 café");
            True(((IEnumerable<TrackMetadata>)tracks.ItemsSource).First().Title == "Edited track");
            True(((TextBlock)window.FindName("Status")).Text.Contains("edits are kept"));
            // A failed refresh must invalidate the old disc and prevent stale ripping.
            reader.Fail = true; await window.RefreshAsync();
            True(!((Button)window.FindName("Rip")).IsEnabled);
            True(tracks.ItemsSource is null);
            Console.WriteLine("PASS WPF manual fallback, Unicode edits, unchanged-disc refresh and failed-refresh invalidation");
        }
        finally { window.Close(); }
    }
    private static void True(bool value) { if (!value) throw new Exception("WPF assertion failed."); }

    private sealed class NotFound : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
    private sealed class TestReader : IDiscReader, IDiscSession
    {
        public bool HasDrive { get; init; } = true;
        public bool Fail { get; set; }
        public DiscLayout Layout => new("ui-fixture", "1 1 375 150", 225, [new(1, 0, 225)]);
        public string Description => "UI fixture";
        public IReadOnlyList<string> Drives() => HasDrive ? ["D:"] : [];
        public IDiscSession Open(string drive, CancellationToken token, IProgress<RipProgress>? progress = null) => Fail ? throw new IOException("No disc") : this;
        public int Read(AudioBuffer buffer, int maxSamples) => throw new InvalidOperationException("UI tests do not extract audio.");
        public void CheckTrack(DiscTrack track) => throw new InvalidOperationException();
        public void Dispose() { }
    }
}
