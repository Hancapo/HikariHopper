using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using HikariHopper.Core;
using HikariHopper.Views.Controls;
using T = HikariHopper.Ui.Theme;

namespace HikariHopper.Views;

/// <summary>
/// The app's changelog, as a sheet: each version with its date, its groups in the sheets' small caps, and their
/// entries, the whole app's first, then each game's under its name and mark, a step in. It is the repository's <c>CHANGELOG.md</c> (see <see cref="Infrastructure.ChangelogSource"/>):
/// shown at once from the last copy read, or the one built into the app, and brought up to date when the
/// repository's arrives.
/// </summary>
public sealed class ChangelogDialog : ModalSheet
{
    private static readonly Uri Source = new("avares://HikariHopper/Assets/CHANGELOG.md");

    private readonly StackPanel list = new();
    private string shown = "";

    /// <summary>The changelog this build shows, kept up to date from the repository.</summary>
    public ChangelogDialog() : this(Infrastructure.ChangelogSource.Newer(Infrastructure.ChangelogSource.Cached(), BuiltIn()))
    {
    }

    private ChangelogDialog(string markdown) : this(ForBuild(Changelog.Parse(markdown), Infrastructure.BuildInfo.IsRelease))
    {
        shown = markdown;
        Updated = Refresh();
    }

    public ChangelogDialog(IReadOnlyList<ChangelogRelease> releases)
    {
        Releases = releases;
        Heading = "CHANGELOG";
        WindowShare = new Size(0.45, 0.8);
        MinSize = new Size(460, 420);
        MaxSize = new Size(620, 760);
        Show(releases);
        var scroller = new ScrollViewer
        {
            Theme = Application.Current?.FindResource("QuietScrollViewer") as ControlTheme,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            // A background, so the wheel scrolls over the gaps between and beside the text too, not only over it.
            Content = new Border { Background = Brushes.Transparent, Padding = new Thickness(0, 0, 14, 8), Child = list },
        };
        SmoothScrolling.Attach(scroller);
        Content = scroller;
    }

    /// <summary>The versions shown, newest first.</summary>
    public IReadOnlyList<ChangelogRelease> Releases { get; private set; }

    /// <summary>Done once the repository's changelog has been read and, if it says anything new, shown.</summary>
    internal Task Updated { get; } = Task.CompletedTask;

    /// <summary>Shows the repository's changelog once it is read, if it differs from what is shown.</summary>
    private async Task Refresh()
    {
        string? latest = await Infrastructure.ChangelogSource.LatestAsync();
        if (latest is null || latest == shown)
            return;
        shown = latest;
        Show(ForBuild(Changelog.Parse(latest), Infrastructure.BuildInfo.IsRelease));
    }

    private void Show(IReadOnlyList<ChangelogRelease> releases)
    {
        Releases = releases;
        list.Children.Clear();
        for (int index = 0; index < releases.Count; index++)
            list.Children.Add(Release(releases[index], first: index == 0));
    }

    /// <summary>
    /// What a build shows: a release build only the versions released, a dev build the Unreleased changes too,
    /// so whoever tests it can see what is new.
    /// </summary>
    public static IReadOnlyList<ChangelogRelease> ForBuild(IReadOnlyList<ChangelogRelease> releases, bool release) =>
        release ? [.. releases.Where(entry => !entry.IsUnreleased)] : releases;

    /// <summary>The changelog built into the app; empty if it is missing.</summary>
    public static IReadOnlyList<ChangelogRelease> Load() => Changelog.Parse(BuiltIn());

    /// <summary>The text of the changelog built into the app; empty if it is missing.</summary>
    private static string BuiltIn()
    {
        try
        {
            using var reader = new StreamReader(AssetLoader.Open(Source));
            return reader.ReadToEnd();
        }
        catch (Exception error) when (error is IOException or FileNotFoundException or InvalidOperationException)
        {
            return "";
        }
    }

    private static Control Release(ChangelogRelease release, bool first)
    {
        var panel = new StackPanel();
        if (!first)
            panel.Children.Add(new DottedRule { Horizontal = true, Margin = new Thickness(0, 18, 0, 14) });
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 0, 0, 10) };
        title.Children.Add(new TextBlock
        {
            Text = release.Version, Foreground = T.Text, FontFamily = T.MonoFont, FontSize = 14, FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (release.Date.Length > 0)
            title.Children.Add(new TextBlock
            {
                Text = release.Date, Foreground = T.TextFaint, FontFamily = T.MonoFont, FontSize = T.SmallFontSize,
                VerticalAlignment = VerticalAlignment.Center,
            });
        panel.Children.Add(title);
        AddGroups(panel, release);
        return panel;
    }

    // How far a game's entries sit in from its group's: as far as an entry's text from its bullet.
    private const double GameIndent = 14;

    /// <summary>
    /// Adds a version's groups, in small caps, and their entries to <paramref name="panel"/>: the whole app's, then each
    /// game's, under its name and mark, a step in.
    /// </summary>
    internal static void AddGroups(Panel panel, ChangelogRelease release)
    {
        foreach (ChangelogGroup group in release.Groups)
        {
            panel.Children.Add(new TextBlock
            {
                Text = group.Name.ToUpperInvariant(), Foreground = T.TextFaint, FontFamily = T.MonoFont, FontSize = 9,
                FontWeight = FontWeight.Bold, LetterSpacing = 1.2, Margin = new Thickness(0, 6, 0, 6),
            });
            AddEntries(panel, group.Entries, 0);
            foreach (ChangelogGroup game in group.Games)
            {
                var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Margin = new Thickness(0, 4, 0, 6) };
                if (MarkOf(game.Name) is { } edition)
                    heading.Children.Add(new EditionMark { Edition = edition, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center });
                heading.Children.Add(new TextBlock
                {
                    Text = game.Name, Foreground = T.Text, FontFamily = T.UiFont, FontSize = T.FontSize, FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                panel.Children.Add(heading);
                AddEntries(panel, game.Entries, GameIndent);
            }
        }
    }

    private static void AddEntries(Panel panel, IReadOnlyList<string> entries, double indent)
    {
        foreach (string entry in entries)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("14,*"), Margin = new Thickness(indent, 0, 0, 6) };
            row.Children.Add(new TextBlock { Text = "•", Foreground = T.TextFaint, FontSize = T.FontSize, LineHeight = 18 });
            row.Children.Add(new TextBlock
            {
                Text = entry, Foreground = T.TextRow, FontFamily = T.UiFont, FontSize = T.FontSize, LineHeight = 18,
                TextWrapping = TextWrapping.Wrap, [Grid.ColumnProperty] = 1,
            });
            panel.Children.Add(row);
        }
    }

    // A game's mark by the name its heading gives it (its short title or its title): GTA V's V, RDR2's II; none for a
    // heading that names no game.
    private static string? MarkOf(string name) =>
        GameCatalog.Games.FirstOrDefault(game => name.Equals(game.ShortTitle, StringComparison.OrdinalIgnoreCase)
            || name.Equals(game.Title, StringComparison.OrdinalIgnoreCase))?.Id switch
        {
            GameCatalog.GtaV => GameSettings.EnhancedEdition,
            GameCatalog.Rdr2 => GameSettings.Rdr2Edition,
            _ => null,
        };
}
