using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using CdRip.Core;
using Microsoft.Win32;

namespace CdRip.Desktop;

public partial class MainWindow : Window
{
    private readonly IDiscReader reader;
    private readonly HttpClient http;
    private readonly MetadataClient metadata;
    private readonly Preferences preferences;
    private DiscLayout? disc;
    private AlbumMetadata? album;
    private Artwork? artwork;
    private CancellationTokenSource? operation;
    private bool loading, edited, refreshing, closing;
    private string? loadedDrive, resultFolder;

    public MainWindow() : this(new CueDiscReader(), MetadataClient.CreateHttpClient(), Preferences.Load()) { }

    internal MainWindow(IDiscReader reader, HttpClient http, Preferences preferences)
    {
        this.reader = reader; this.http = http; this.preferences = preferences;
        InitializeComponent();
        metadata = new(http);
        Destination.Text = preferences.Destination;
        Loaded += async (_, _) => await RefreshAsync();
        Closing += OnClosing;
        UpdateEnabled();
    }

    private void UpdateEnabled()
    {
        bool busy = operation is not null;
        DrivePanel.IsEnabled = !busy;
        ReviewPanel.IsEnabled = !busy && disc is not null;
        Tracks.IsEnabled = !busy && disc is not null;
        DestinationPanel.IsEnabled = !busy;
        Rip.IsEnabled = !busy && disc is not null && album is not null;
        Cancel.IsEnabled = busy;
        OpenFolder.IsEnabled = !busy && resultFolder is not null;
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (operation is not null) return;
        operation = new();
        UpdateEnabled();
        Progress.Value = 0;
        Progress.IsIndeterminate = true;
        try { await action(operation.Token); }
        catch (OperationCanceledException) { Status.Text = "Cancelled. You can continue reviewing or refresh the disc."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            operation.Dispose(); operation = null;
            Progress.IsIndeterminate = false;
            UpdateEnabled();
            if (closing) Close();
        }
    }

    internal async Task RefreshAsync() => await RunAsync(async token =>
    {
        Status.Text = "Reading disc…";
        string? selected = Drives.SelectedItem as string;
        var available = await Task.Run(reader.Drives, token);
        refreshing = true;
        try { Drives.ItemsSource = available; Drives.SelectedItem = available.Contains(selected) ? selected : available.FirstOrDefault(); }
        finally { refreshing = false; }
        if (Drives.SelectedItem is not string drive)
        {
            ClearDisc(); Status.Text = "No optical drive found. Connect a CD drive and select Refresh disc."; return;
        }
        var previous = disc;
        disc = null;
        DiscLayout current;
        try
        {
            current = await Task.Run(() => { using var session = reader.Open(drive, token); return session.Layout; }, token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { ClearDisc(); Status.Text = "No audio CD could be read. Insert an audio CD and refresh. " + ex.Message; return; }
        disc = current;
        DiscInfo.Text = $"{current.Tracks.Count} tracks · {TimeSpan.FromSeconds(current.Samples / 44100d).ToString(@"mm\:ss")} · 44.1 kHz / 16-bit stereo";
        bool same = previous is not null && previous.SameDisc(current) && loadedDrive == drive;
        loadedDrive = drive;
        if (same && album is not null)
        { Status.Text = edited ? "Disc unchanged. Your edits are kept. Use Reload metadata to look up editions again." : "Disc unchanged. Preview kept. Use Reload metadata to look up editions again."; return; }
        SetAlbum(AlbumMetadata.Manual(current), null, "Manual information — you can edit every title and artist.");
        await LookupAsync(token);
    });

    private async Task LookupAsync(CancellationToken token)
    {
        if (disc is null) return;
        Status.Text = "Fetching album information from MusicBrainz…";
        try
        {
            var choices = await metadata.LookupAsync(disc, token);
            if (choices.Count == 0)
            { Status.Text = "No matching album found. Search by title / artist, or enter information manually and rip offline."; return; }
            ReleaseChoice? choice;
            if (choices.Count == 1) choice = choices[0];
            else
            {
                var picker = new ReleasePicker(choices, metadata, disc, token) { Owner = this };
                picker.ShowDialog(); choice = picker.Selected;
            }
            if (choice?.Album is null) { Status.Text = "No edition selected. Manual information is ready for review."; return; }
            await ApplyChoiceAsync(choice, token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Status.Text = ex.Message + " Your preview is kept; manual ripping works offline."; }
    }

    private async Task ApplyChoiceAsync(ReleaseChoice choice, CancellationToken token)
    {
        SetAlbum(choice.Album!.Copy(), null, choice.Edition + " · " + choice.Match);
        Status.Text = "Album information loaded. Fetching front artwork…";
        try
        {
            SetArtwork(await metadata.ArtworkAsync(choice.Id, token));
            Status.Text = artwork is null ? "Ready for review. No front artwork found; you can choose a local image." : "Ready for review. Check the edition, titles and artists, then choose a destination and rip.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Status.Text = "Album information is ready. Artwork unavailable: " + ex.Message + " You can choose a local image."; }
    }

    private void SetAlbum(AlbumMetadata value, Artwork? image, string edition)
    {
        loading = true;
        try { album = value; ReviewPanel.DataContext = album; Tracks.ItemsSource = album.Tracks; Edition.Text = edition; SetArtwork(image); edited = false; }
        finally { loading = false; }
    }
    private void ClearDisc()
    {
        disc = null; album = null; loadedDrive = null;
        loading = true;
        try { ReviewPanel.DataContext = null; Tracks.ItemsSource = null; SetArtwork(null); Edition.Text = ""; DiscInfo.Text = ""; edited = false; }
        finally { loading = false; }
    }
    private void SetArtwork(Artwork? value)
    {
        // Decode before replacing valid artwork; a broken image never clears the current cover.
        BitmapImage? image = value is null ? null : DecodeImage(value.Bytes);
        artwork = value; Cover.Source = image; NoCover.Visibility = value is null ? Visibility.Visible : Visibility.Collapsed;
    }
    internal static BitmapImage DecodeImage(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 500; image.StreamSource = stream; image.EndInit(); image.Freeze(); return image;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void Reload_Click(object sender, RoutedEventArgs e) => await RunAsync(LookupAsync);
    private async void Search_Click(object sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        if (disc is null || album is null) return;
        Status.Text = "Searching MusicBrainz (up to 25 editions)…";
        var choices = await metadata.SearchAsync(album.Title == "Unknown Album" ? "" : album.Title, album.Artist == "Unknown Artist" ? "" : album.Artist, token);
        if (choices.Count == 0) { Status.Text = "No search results. Try another title or artist, or enter information manually."; return; }
        var picker = new ReleasePicker(choices, metadata, disc, token) { Owner = this };
        picker.ShowDialog();
        if (picker.Selected is { Album: not null } choice) await ApplyChoiceAsync(choice, token);
        else Status.Text = "Search closed. Your preview is kept.";
    });
    private void Manual_Click(object sender, RoutedEventArgs e)
    {
        if (disc is null) return;
        SetAlbum(AlbumMetadata.Manual(disc), null, "Manual information — blank track artists use the album artist.");
        Status.Text = "Enter album and track information. No internet connection is needed to rip.";
    }
    private void Drives_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (refreshing || !IsLoaded) return;
        ClearDisc(); UpdateEnabled(); Status.Text = "Select Refresh disc to read this drive.";
    }
    private void Metadata_Changed(object sender, TextChangedEventArgs e) { if (!loading && album is not null) edited = true; }
    private void Tracks_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e) { if (!loading && e.EditAction == DataGridEditAction.Commit) edited = true; }

    private void ChooseImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "JPEG or PNG|*.jpg;*.jpeg;*.png", Title = "Choose front artwork" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > Artwork.MaxBytes) throw new IOException("Artwork must be smaller than 20 MB.");
            SetArtwork(Artwork.FromBytes(File.ReadAllBytes(dialog.FileName))); edited = true;
        }
        catch (Exception ex) { Status.Text = "Could not load artwork: " + ex.Message; }
    }
    private void RemoveImage_Click(object sender, RoutedEventArgs e) { SetArtwork(null); edited = true; }
    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a destination for the album", Multiselect = false };
        if (Directory.Exists(Destination.Text)) dialog.InitialDirectory = Destination.Text;
        if (dialog.ShowDialog(this) == true) Destination.Text = dialog.FolderName;
    }
    private async void Rip_Click(object sender, RoutedEventArgs e)
    {
        Tracks.CommitEdit(DataGridEditingUnit.Cell, true); Tracks.CommitEdit(DataGridEditingUnit.Row, true);
        if (HasValidationError(ReviewPanel)) { Status.Text = "Correct the disc number and total before ripping."; return; }
        await RunAsync(async token =>
        {
            if (disc is null || album is null || loadedDrive is null) return;
            album.Validate(disc);
            string destination = Destination.Text.Trim();
            Progress.IsIndeterminate = false;
            resultFolder = null;
            Status.Text = "Starting secure extraction…";
            var progress = new Progress<RipProgress>(p => { Progress.Value = p.Fraction; Status.Text = p.Message; });
            var result = await new RipJob(reader).RunAsync(loadedDrive, disc, album, artwork, destination, progress, token);
            resultFolder = result.Folder;
            Status.Text = result.Message + "\n" + result.Folder;
            Progress.Value = result.Status == RipStatus.Completed ? 1 : Progress.Value;
            preferences.Destination = destination;
            try { preferences.Save(); } catch (Exception ex) { Status.Text += " Preferences could not be saved: " + ex.Message; }
        });
    }
    private static bool HasValidationError(DependencyObject element)
    {
        if (Validation.GetHasError(element)) return true;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
            if (HasValidationError(System.Windows.Media.VisualTreeHelper.GetChild(element, i))) return true;
        return false;
    }
    private void Cancel_Click(object sender, RoutedEventArgs e)
    { operation?.Cancel(); Cancel.IsEnabled = false; Status.Text = "Cancelling… Waiting for the current drive command to return."; }
    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try { if (resultFolder is not null) Process.Start(new ProcessStartInfo(resultFolder) { UseShellExecute = true }); }
        catch (Exception ex) { Status.Text = "Could not open folder: " + ex.Message; }
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (operation is not null) { e.Cancel = true; closing = true; operation.Cancel(); Status.Text = "Stopping the active operation before closing…"; }
        else http.Dispose();
    }
}
