using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.Infrastructure;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

public partial class HashColliderDialog : ModalSheet, IModalContent
{
    private string root = "";
    private readonly ObservableCollection<HashResult> matches = [];
    private readonly ObservableCollection<HashDictionary> dictionaries = [];
    private HashOptions options = new() { Dictionaries = HashDictionary.Load() };
    private CancellationTokenSource? search;
    private readonly DispatcherTimer copyFeedback = new() { Interval = TimeSpan.FromSeconds(1.3) };
    private bool Wide => Algorithm.SelectedIndex == 1;

    public HashColliderDialog()
    {
        InitializeComponent();
        Algorithm.ItemsSource = new[] { "JOAAT", "Murmur64" };
        Algorithm.SelectedIndex = 0;
        SmoothScrolling.Attach(ResultsScroll);
        SmoothScrolling.Attach(DictionaryScroll);
        DictionaryList.ItemsSource = dictionaries;
        ClearResults();
        ValueHeader.Clicked += (_, _) => Sort(ValueHeader);
        SourceHeader.Clicked += (_, _) => Sort(SourceHeader);
        Dismiss.Click += (_, _) => Close();
        Closed += (_, _) =>
        {
            search?.Cancel();
            ClearCopyFeedback();
        };
        copyFeedback.Tick += (_, _) => ClearCopyFeedback();
        RunButton.Click += (_, _) => RunOrStop();
        Entry.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !SettingsPane.IsVisible)
            {
                e.Handled = true;
                RunOrStop();
            }
        };
        Entry.TextChanged += (_, _) =>
        {
            if (search == null)
                ClearResults();
        };
        Algorithm.SelectionChanged += (_, _) =>
        {
            options = options with { Collisions = false };
            ClearResults();
        };
        Gear.Click += (_, _) => ShowSettings(!SettingsPane.IsVisible);
        Defaults.Click += (_, _) => FillSettings(new());
        Cancel.Click += (_, _) => ShowSettings(false);
        Apply.Click += (_, _) => ApplySettings();
        Browse.Click += async (_, _) => await AddDictionaries();
        CopyAll.Click += async (_, _) => await Copy(string.Join(Environment.NewLine, Results.Items.OfType<HashResult>().Select(hit => hit.Value)));
    }

    internal void Open(Control anchor, string gameRoot)
    {
        if (IsOpen)
            return;
        if (root != gameRoot)
            ClearResults();
        root = gameRoot;
        Present(anchor);
        ShowSettings(false);
    }

    void IModalContent.RequestClose()
    {
        if (SettingsPane.IsVisible)
            ShowSettings(false);
        else if (search != null)
            search.Cancel();
        else
            Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SettingsPane.IsVisible && e.Source is FlatTextField)
        {
            ApplySettings();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private void ClearResults()
    {
        ClearCopyFeedback();
        matches.Clear();
        Results.ItemsSource = matches;
        ValueHeader.SortActive = SourceHeader.SortActive = false;
        Count.Text = "0 results";
        CopyAll.IsEnabled = false;
        ResultsScroll.ScrollToHome();
        Status.Text = "";
        Hint.IsVisible = true;
        Hint.Text = "Enter a hash or name to search.";
    }

    private void RunOrStop()
    {
        if (search != null)
            search.Cancel();
        else
            SearchTask = Search(root);
    }

    internal Task SearchTask { get; private set; } = Task.CompletedTask;

    private async Task Search(string gameRoot)
    {
        ClearResults();
        string input = Entry.Text?.Trim() ?? "";
        if (input.Length == 0)
        {
            Entry.Focus();
            return;
        }
        bool wide = Wide;
        HashOptions settings = options;
        using var source = new CancellationTokenSource();
        search = source;
        Entry.IsReadOnly = true;
        Headers.IsEnabled = Algorithm.IsEnabled = Gear.IsEnabled = false;
        RunButton.Text = "Stop";
        Hint.Text = "Searching…";
        try
        {
            // Dictionary loading and device creation are synchronous. Only the small result set goes to the UI.
            await Task.Run(async () =>
            {
                await foreach (HashResult hit in HashSearch.Run(input, wide, settings, gameRoot, source.Token))
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (source.IsCancellationRequested)
                            return;
                        matches.Add(hit);
                        Count.Text = matches.Count == 1 ? "1 result" : $"{matches.Count} results";
                        CopyAll.IsEnabled = true;
                        Hint.IsVisible = false;
                        Status.Text = "Searching…";
                    });
                }
            }, source.Token);
            Status.Text = settings.MaxResults > HashOptions.DefaultResults && matches.Count > 0
                && matches.Count < settings.MaxResults && HashSearch.TryTarget(input, wide, out _)
                ? "No more matches" : "";
            Hint.Text = settings.Collisions ? "No matches within the length limit." : "No matching names. Try adding a dictionary in settings.";
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            Status.Text = "Stopped";
            Hint.Text = "Search stopped.";
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "Hash search failed");
            if (matches.Count == 0)
                Hint.Text = error.Message;
            Status.Text = matches.Count == 0 ? "" : error.Message;
        }
        finally
        {
            search = null;
            Entry.IsReadOnly = false;
            Headers.IsEnabled = Algorithm.IsEnabled = Gear.IsEnabled = true;
            RunButton.Text = "Search";
        }
    }

    private void Sort(EntryTableHeaderCell header)
    {
        header.SortAscending = !header.SortActive || !header.SortAscending;
        ValueHeader.SortActive = header == ValueHeader;
        SourceHeader.SortActive = header == SourceHeader;
        string Key(HashResult row) => header == ValueHeader ? row.Value : row.Source;
        Results.ItemsSource = header.SortAscending
            ? matches.OrderBy(Key, StringComparer.OrdinalIgnoreCase).ToArray()
            : matches.OrderByDescending(Key, StringComparer.OrdinalIgnoreCase).ToArray();
        ResultsScroll.ScrollToHome();
    }

    private async void CopyRow(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HashResult row })
            await Copy(row.Value);
    }

    private async Task Copy(string text)
    {
        try
        {
            await AppServices.Clipboard.SetTextAsync(text);
            CopyNote.Text = "Copied";
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "Could not copy hash result");
            CopyNote.Text = "Copy failed";
        }
        copyFeedback.Stop();
        copyFeedback.Start();
    }

    private void ClearCopyFeedback()
    {
        copyFeedback.Stop();
        CopyNote.Text = "";
    }

    private void ShowSettings(bool visible)
    {
        SearchPane.IsVisible = SearchActions.IsVisible = RunButton.IsVisible = !visible;
        SettingsPane.IsVisible = SettingsActions.IsVisible = Apply.IsVisible = visible;
        Gear.Sunken = visible;
        Entry.IsReadOnly = visible || search != null;
        Algorithm.IsEnabled = !visible && search == null;
        if (visible)
        {
            FillSettings(options);
            MaxBytes.Focus();
        }
        else
            Entry.Focus();
    }

    private void FillSettings(HashOptions settings)
    {
        MaxBytes.Text = settings.MaxBytes.ToString(CultureInfo.InvariantCulture);
        MaxResults.Text = settings.MaxResults.ToString(CultureInfo.InvariantCulture);
        MaxBytes.Invalid = MaxResults.Invalid = false;
        Generate.IsChecked = settings.Collisions;
        // Checkboxes edit a draft. Cancel and Escape must leave the applied list untouched.
        dictionaries.Clear();
        foreach (var list in settings.Dictionaries)
            dictionaries.Add(list with { });
        DictionaryScroll.ScrollToHome();
        SettingsNote.Text = Wide ? "Generating 64-bit collisions can take a long time." : "One name per line, UTF-8.";
    }

    private void RemoveDictionary(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HashDictionary { Custom: true } list })
            dictionaries.Remove(list);
    }

    private async Task AddDictionaries()
    {
        try
        {
            var files = await AppServices.Dialogs.PickOpenFilesAsync("Add dictionaries",
                [new FileFilter("Name lists", ["*.txt", "*.lst"]), new FileFilter("All files", ["*"])], allowMultiple: true);
            int previous = dictionaries.Count(list => list.Custom);
            int insert = previous;
            foreach (string file in files)
            {
                if (dictionaries.Any(list => string.Equals(list.FilePath, file, StringComparison.OrdinalIgnoreCase)))
                    continue;
                dictionaries.Insert(insert++, HashSearch.FromFile(file));
            }
            if (insert > previous)
                Dispatcher.UIThread.Post(() => DictionaryList.ScrollIntoView(insert - 1), DispatcherPriority.Loaded);
        }
        catch (Exception error)
        {
            SettingsNote.Text = error.Message;
        }
    }

    private void ApplySettings()
    {
        MaxBytes.Invalid = !int.TryParse(MaxBytes.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int bytes)
            || bytes is < 1 or > 4096;
        MaxResults.Invalid = !int.TryParse(MaxResults.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int limit)
            || limit is < 1 or > 500;
        if (MaxBytes.Invalid || MaxResults.Invalid)
        {
            SettingsNote.Text = MaxBytes.Invalid ? "Enter 1 to 4096 bytes." : "Enter 1 to 500 results.";
            return;
        }
        if (!dictionaries.Any(list => list.Enabled) && Generate.IsChecked != true && root.Length == 0)
        {
            SettingsNote.Text = "Select a dictionary or enable collision generation.";
            return;
        }
        try
        {
            HashDictionary.Save(dictionaries);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            SettingsNote.Text = $"Could not save dictionaries: {error.Message}";
            return;
        }
        options = new(bytes, limit, Generate.IsChecked == true) { Dictionaries = [.. dictionaries] };
        ShowSettings(false);
        RunOrStop();
    }
}
