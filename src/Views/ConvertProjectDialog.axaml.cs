using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Hikari;
using HikariHopper.Core;
using HikariHopper.Infrastructure;

namespace HikariHopper.Views;

/// <summary>
/// Makes a project for the other edition of its game: asks for the folder it goes to, converts it while it's up, and lists
/// the files that couldn't be. The converted project is opened by who asked.
/// </summary>
public partial class ConvertProjectDialog : DialogSheet
{
    private const double RowHeight = 26;
    private const int VisibleRows = 8;

    // The button's, with the longer of its names.
    private const double OpenWidth = 104;

    private readonly Project? project;
    private readonly ProjectSettings settings;
    private readonly GameEditionInfo to;
    private readonly MapFormat? format;
    private readonly TaskCompletionSource<string?> done = new();
    private readonly CancellationTokenSource stop = new();
    private bool working;
    private string? made;

    /// <summary>An empty one, for the XAML loader and previews.</summary>
    public ConvertProjectDialog() : this(null, new(), GameCatalog.Editions[0], null, "")
    {
    }

    internal ConvertProjectDialog(Project? project, ProjectSettings settings, GameEditionInfo to, MapFormat? format, string place)
    {
        (this.project, this.settings, this.to, this.format) = (project, settings, to, format);
        InitializeComponent();
        Heading = $"CONVERT TO {to.Title.ToUpperInvariant()}";
        PlaceField.Text = place;
        ListScroller.MaxHeight = VisibleRows * RowHeight;
        // As it's typed: TextChanged comes later, and Enter could be before it.
        PlaceField.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Refresh();
        };
        BrowseButton.Click += (_, _) => _ = Browse();
        CancelButton.Click += (_, _) => Close();
        ConvertButton.Click += (_, _) => _ = Act();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !ConvertButton.IsEnabled || e.Source is ChromeToolButton)
                return;
            e.Handled = true;
            _ = Act();
        };
        // Closed while it's converting, it stops, and takes back what it made.
        Closed += (_, _) =>
        {
            stop.Cancel();
            done.TrySetResult(null);
        };
        Refresh();
    }

    /// <summary>What's said to be wrong; empty for nothing.</summary>
    internal string Wrong => WrongText.IsVisible ? WrongText.Text ?? "" : "";

    /// <summary>The converting under way, or the last; for tests.</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>Shows it over the window <paramref name="anchor"/> is in; the folder of the converted project to open, or null.</summary>
    internal static Task<string?> Ask(Control anchor, Project project, ProjectSettings settings, GameEditionInfo from, GameEditionInfo to, MapFormat format)
    {
        if (TopLevel.GetTopLevel(anchor) is not { } top || ModalOverlay.IsOpen(top))
            return Task.FromResult<string?>(null);
        var dialog = new ConvertProjectDialog(project, settings, to, format, ProjectConversion.PlaceFor(project, from, to));
        dialog.Present(anchor);
        return dialog.IsOpen ? dialog.done.Task : Task.FromResult<string?>(null);
    }

    // Converts, and then opens what was made.
    private Task Act()
    {
        if (made is null)
            return Working = Convert();
        Answer();
        return Task.CompletedTask;
    }

    private void Answer()
    {
        done.TrySetResult(made);
        Close();
    }

    private async Task Convert()
    {
        if (working || project is null || format is null)
            return;
        string folder = PlaceField.Text!.Trim();
        working = true;
        Progress.Value = 0;
        Refresh();
        try
        {
            var progress = new Progress<double>(value => Progress.Value = Math.Max(Progress.Value, value));
            ProjectConverted result = await Task.Run(() => ProjectConversion.Run(project, settings, folder, to, format, progress, stop.Token));
            made = folder;
            if (result.Failed.Count == 0)
                Answer();
            else
                List(result);
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }
        catch (Exception error) when (OperationErrors.IsExpected(error))
        {
            Serilog.Log.Error(error, "Couldn't convert the project");
            working = false;
            Refresh();
            (WrongText.Text, WrongText.IsVisible) = (error.Message, true);
        }
    }

    private void List(ProjectConverted result)
    {
        int left = result.Failed.Count;
        Heading = $"CONVERTED TO {to.Title.ToUpperInvariant()}";
        LeftText.Text = $"{Files(result.Converted)} converted, {result.Copied:N0} copied. {left:N0} could not be converted and {(left == 1 ? "is" : "are")} left out:";
        foreach ((ProjectFile file, string problem) in result.Failed)
            LeftRows.Children.Add(Row(file, problem, LeftRows.Children.Count > 0));
        (Asked.IsVisible, Left.IsVisible) = (false, true);
        CancelButton.Text = "Close";
        (ConvertButton.Text, ConvertButton.Width, ConvertButton.IsEnabled) = ("Open project", OpenWidth, true);
        ConvertButton.Focus(NavigationMethod.Pointer);

        static string Files(int count) => count == 1 ? "1 file" : $"{count:N0} files";
    }

    private static Border Row(ProjectFile file, string problem, bool seam)
    {
        var icon = new LucideIcon { IconName = MapsPanel.IconOf(file.Kind), Width = 14, Height = 14, Stroke = MapsPanel.InkOf(file.Kind), VerticalAlignment = VerticalAlignment.Center };
        TextBlock name = InspectorParts.Line(Hikari.Theme.MonoFont, Hikari.Theme.SmallFontSize, Hikari.Theme.Text, text: ProjectFile.LeafOf(file.Path));
        TextBlock why = InspectorParts.Line(Hikari.Theme.UiFont, Hikari.Theme.FontSize, Hikari.Theme.Error, text: problem);
        why.Margin = new Thickness(12, 0, 0, 0);
        why.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(name, 2);
        Grid.SetColumn(why, 3);
        var row = new Border
        {
            Height = RowHeight,
            BorderBrush = Hikari.Theme.BorderHard,
            BorderThickness = new Thickness(0, seam ? 1 : 0, 0, 0),
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("14,8,Auto,*"), Margin = new Thickness(6, 0), Background = Brushes.Transparent, Children = { icon, name, why } },
        };
        ThemedToolTip.Set(row, $"{ProjectFile.LeafOf(file.Path)}: {problem}");
        return row;
    }

    private async Task Browse()
    {
        string now = PlaceField.Text?.Trim() ?? "";
        if (await AppServices.Dialogs.PickFolderAsync("Where the converted project goes", Path.IsPathFullyQualified(now) ? Path.GetDirectoryName(now) : null) is { Length: > 0 } folder)
            PlaceField.Text = folder;
    }

    private void Refresh()
    {
        string place = PlaceField.Text?.Trim() ?? "";
        string? wrong = working || place.Length == 0 || project is null ? null : ProjectConversion.ProblemWith(project, place);
        (WrongText.Text, WrongText.IsVisible) = (wrong, wrong is not null);
        ConvertButton.IsEnabled = !working && wrong is null && place.Length > 0;
        PlaceField.IsEnabled = BrowseButton.IsEnabled = !working;
        Progress.IsVisible = working;
    }
}
