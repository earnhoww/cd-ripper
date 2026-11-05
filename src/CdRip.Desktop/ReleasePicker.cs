using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CdRip.Core;

namespace CdRip.Desktop;

/// <summary>One reusable dialog for editions, search results and matching media.</summary>
public sealed class ReleasePicker : Window
{
    public ReleaseChoice? Selected { get; private set; }
    private readonly ListBox releases = new();
    private readonly ComboBox media = new() { Margin = new(0, 8, 0, 8), DisplayMemberPath = "Match" };
    private readonly TextBlock detail = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 8) };
    private readonly Image image = new() { Height = 170, Margin = new(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Button choose = new() { Content = "Use this edition", IsEnabled = false };
    private CancellationTokenSource? selection;

    public ReleasePicker(IReadOnlyList<ReleaseChoice> choices, MetadataClient client, DiscLayout disc, CancellationToken token)
    {
        Title = "Choose the album edition"; Width = 900; Height = 620; MinWidth = 750; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var grid = new Grid { Margin = new(20) };
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto }); grid.RowDefinitions.Add(new()); grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1.2, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new());
        var intro = new TextBlock { Text = "Compare the edition and disc before applying its information.", TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 14) };
        Grid.SetColumnSpan(intro, 2); grid.Children.Add(intro);
        releases.Margin = new(0, 0, 20, 0); releases.ItemsSource = choices;
        var template = new DataTemplate();
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetBinding(TextBlock.TextProperty, new Binding("Display")); factory.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap); factory.SetValue(MarginProperty, new Thickness(6));
        template.VisualTree = factory; releases.ItemTemplate = template;
        releases.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        Grid.SetRow(releases, 1); grid.Children.Add(releases);
        var right = new StackPanel(); right.Children.Add(image); right.Children.Add(media); right.Children.Add(detail); right.Children.Add(status);
        var scroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1); Grid.SetColumn(scroll, 1); grid.Children.Add(scroll);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
        var cancel = new Button { Content = "Keep my preview", IsCancel = true }; cancel.Click += (_, _) => Close();
        buttons.Children.Add(cancel); buttons.Children.Add(choose); Grid.SetRow(buttons, 2); Grid.SetColumnSpan(buttons, 2); grid.Children.Add(buttons);
        Content = grid;
        choose.Click += (_, _) => { Selected = media.SelectedItem as ReleaseChoice; DialogResult = true; };
        media.SelectionChanged += (_, _) =>
        {
            if (media.SelectedItem is not ReleaseChoice { Album: not null } choice) { choose.IsEnabled = false; return; }
            detail.Text = choice.Edition + "\n\n" + string.Join("\n", choice.Album.Tracks.Select(t => $"{t.Number:00}  {t.Title}  ({t.Duration})"));
            choose.IsEnabled = true;
        };
        releases.SelectionChanged += async (_, _) =>
        {
            selection?.Cancel(); selection?.Dispose();
            selection = CancellationTokenSource.CreateLinkedTokenSource(token);
            var current = selection;
            choose.IsEnabled = false; image.Source = null; media.ItemsSource = null; detail.Text = "";
            if (releases.SelectedItem is not ReleaseChoice release) return;
            status.Text = "Loading edition details…";
            try
            {
                var matching = release.Album is not null ? new[] { release } : await client.ReleaseAsync(release.Id, disc, current.Token);
                current.Token.ThrowIfCancellationRequested();
                media.ItemsSource = matching; media.SelectedIndex = matching.Count == 1 ? 0 : -1;
                status.Text = matching.Count == 0 ? "No medium matches this disc's count, order and known durations. Choose another edition or enter information manually."
                    : matching.Count > 1 ? "Choose the matching disc above; several media have compatible tracks." : "Track count, order and available durations compared. Review this edition.";
                try
                {
                    var cover = await client.ArtworkAsync(release.Id, current.Token);
                    current.Token.ThrowIfCancellationRequested();
                    if (cover is not null) image.Source = MainWindow.DecodeImage(cover.Bytes);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { status.Text += " Artwork unavailable; you can choose a local image later."; }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (ReferenceEquals(selection, current)) status.Text = ex.Message; }
        };
        Closed += (_, _) => { selection?.Cancel(); selection?.Dispose(); selection = null; };
    }
}
