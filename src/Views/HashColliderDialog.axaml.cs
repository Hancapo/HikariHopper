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
    private readonly ItemCollection<HashResult> matches = [];
    private readonly ObservableCollection<HashDictionary> dictionaries = [];
    private HashOptions options = new() { Dictionaries = HashDictionary.Load() };
    private CancellationTokenSource? search;
    private readonly DispatcherTimer copyFeedback = new() { Interval = TimeSpan.FromSeconds(1.3) };
    private HashSearchControl? control;
    // Hashes pasted together or added with + are a list, which stays one until it's empty.
    private bool Batched => Batch.Entries.Count > 0;
    private bool Wide => Algorithm.SelectedIndex == 1;

    // Each row's boxes, in the order of the flags they stand for.
    private SquareCheckBox[] FirstWordCases => [FirstWordAsIs, FirstWordLower, FirstWordFirst, FirstWordUpper];
    private SquareCheckBox[] NextWordsCases => [NextWordsAsIs, NextWordsLower, NextWordsFirst, NextWordsUpper];

    public HashColliderDialog()
    {
        InitializeComponent();
        Algorithm.ItemsSource = new[] { "JOAAT", "Murmur64" };
        Algorithm.SelectedIndex = 0;
        Mode.SideRequested += (_, side) => Mode.SelectedIndex = side;
        Mode.PropertyChanged += (_, e) =>
        {
            if (e.Property == SegmentedSwitch.SelectedIndexProperty)
                UpdateMode();
        };
        Generate.IsCheckedChanged += (_, _) => UpdateNote();
        MatchCase.IsCheckedChanged += (_, _) =>
        {
            // Without matching case every name is hashed in lower case, so no case is left to choose.
            if (!choosingCases && MatchCase.IsChecked != true)
                ShowCases(false, WordCases.AsIs, WordCases.AsIs);
            UpdateNote();
        };
        foreach (var boxes in new[] { FirstWordCases, NextWordsCases })
        {
            string[] tips = ["Case as written in the dictionary", "All lower case", "First letter in upper case, the rest as written", "All upper case"];
            foreach (var (box, tip) in boxes.Zip(tips))
            {
                ThemedToolTip.Set(box, tip);
                box.IsCheckedChanged += (_, _) =>
                {
                    if (!choosingCases && (Cases(FirstWordCases), Cases(NextWordsCases)) != (WordCases.AsIs, WordCases.AsIs))
                        MatchCase.IsChecked = true;
                    UpdateNote();
                };
            }
        }
        Exact.IsCheckedChanged += (_, _) =>
        {
            bool exact = Exact.IsChecked == true;
            MinBytes.IsVisible = RangeTo.IsVisible = !exact;
            Grid.SetColumn(MaxBytes, exact ? 1 : 3);
            Grid.SetColumnSpan(MaxBytes, exact ? 3 : 1);
        };
        foreach (FlatTextField field in new[] { MinBytes, MaxBytes, MaxResults, MinWords, MaxWords, Alphabet, Exclude })
            field.PropertyChanged += (_, e) =>
            {
                if (e.Property != TextBox.TextProperty || !field.Invalid)
                    return;
                field.Invalid = false;
                UpdateNote();
            };
        Pause.Click += (_, _) => TogglePause();
        ThemedToolTip.Set(Generate, "Brute-force search over a–z, 0–9 and _, by increasing length, for hashes with no name found. "
            + "Results are hash collisions, rarely the original name.");
        ThemedToolTip.Set(MaxResults, "Leave blank for unlimited results");
        ThemedToolTip.Set(Exact, "Only strings of this length, prefixes and suffixes included");
        ThemedToolTip.Set(AlsoJoined, "Also try joining words without a separator");
        ThemedToolTip.Set(Separators, "Separate alternatives with commas");
        ThemedToolTip.Set(MatchCase, "Distinguish upper and lower case. Otherwise, names are hashed in lower case.");
        ThemedToolTip.Set(PrefixOptional, "Also try names without a prefix");
        ThemedToolTip.Set(SuffixOptional, "Also try names without a suffix");
        ThemedToolTip.Set(Prefixes, "Separate alternatives with commas");
        ThemedToolTip.Set(Suffixes, "Separate alternatives with commas");
        ThemedToolTip.Set(Exclude, "Skip names and words with any of these characters. Prefixes, suffixes and separators are not affected.");
        ThemedToolTip.Set(Browse, "Add text files with one name per line");
        SmoothScrolling.Attach(ResultsScroll);
        SmoothScrolling.Attach(DictionaryScroll);
        SmoothScrolling.Attach(OptionsScroll);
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
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            // In a list, Enter adds what was typed; on an empty field it searches.
            if (Batched && search == null && AddHash.IsEnabled)
                AddTyped();
            else
                RunOrStop();
        };
        Entry.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                RefreshAdd();
        };
        AddHash.Click += (_, _) => AddTyped();
        ThemedToolTip.Set(AddHash, "Add to a list, to search several hashes at once");
        Entry.TextChanged += (_, _) =>
        {
            if (search == null && !Batched)
                ClearResults();
        };
        Entry.AddHandler(TextBox.PastingFromClipboardEvent, async (_, e) =>
        {
            e.Handled = true;
            await Paste();
        });
        Batch.Changed += RefreshBatch;
        Batch.CopyAsked += async text => await Copy(text);
        ClearBatch.Click += (_, _) =>
        {
            Batch.Clear();
            Entry.Focus();
        };
        Algorithm.SelectionChanged += (_, _) =>
        {
            options = options with { Collisions = false };
            Generate.IsChecked = false;
            UpdateNote();
            ClearResults();
        };
        Gear.Click += (_, _) => ShowSettings(!SettingsPane.IsVisible);
        Defaults.Click += (_, _) => FillSettings(new());
        Cancel.Click += (_, _) => ShowSettings(false);
        Apply.Click += (_, _) =>
        {
            if (ApplySettings())
                ShowSettings(false);
        };
        Browse.Click += async (_, _) => await AddDictionaries();
        CopyAll.Click += async (_, _) => await Copy(Batched ? Batch.Text : string.Join(Environment.NewLine, Results.Items.OfType<HashResult>().Select(hit => hit.Value)));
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
            RunOrStop();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private void TogglePause()
    {
        if (control == null)
            return;
        if (control.Paused)
            control.Resume();
        else
            control.Pause();
        Pause.Text = control.Paused ? "Resume" : "Pause";
        Status.Text = control.Paused ? "Paused" : "Searching…";
        if (matches.Count == 0)
            Hint.Text = Status.Text;
    }

    private void ClearResults()
    {
        ClearCopyFeedback();
        if (Batched)
            Batch.Reset();
        matches.Clear();
        Results.ItemsSource = matches;
        ValueHeader.SortActive = SourceHeader.SortActive = false;
        RefreshCount();
        ResultsScroll.ScrollToHome();
        Status.Text = "";
        Hint.IsVisible = true;
        Hint.Text = "Enter a hash or name to search.";
        ListHint.IsVisible = true;
    }

    private void RunOrStop()
    {
        if (search != null)
        {
            search.Cancel();
            return;
        }
        // Searching from the settings uses them as they are now.
        if (SettingsPane.IsVisible)
        {
            if (!ApplySettings())
                return;
            ShowSettings(false);
        }
        SearchTask = Search(root);
    }

    internal Task SearchTask { get; private set; } = Task.CompletedTask;

    private async Task Search(string gameRoot)
    {
        bool wide = Wide;
        string input = Entry.Text?.Trim() ?? "";
        // Hashes typed in a row are a list too, and with one open, what's typed is for it.
        if (input.Length > 0 && input[0] != '"' && (Batched || HashList.Parse(input, wide).Hashes.Count > 1) && !AddToBatch(input))
        {
            Status.Text = "Enter a valid hash.";
            return;
        }
        ClearResults();
        ulong[]? targets = Batched ? Batch.Targets(wide) : null;
        if (targets is { Length: 0 })
            return;
        if (targets == null && input.Length == 0)
        {
            Entry.Focus();
            return;
        }
        HashOptions settings = options;
        using var source = new CancellationTokenSource();
        using var gate = new HashSearchControl(source.Token, message => Dispatcher.UIThread.Post(() =>
        {
            if (search == source && control?.Paused == false && !source.IsCancellationRequested)
                Status.Text = message;
        }));
        control = gate;
        Pause.Text = "Pause";
        Pause.IsVisible = true;
        search = source;
        Entry.IsReadOnly = true;
        Headers.IsEnabled = Batch.Headers.IsEnabled = Algorithm.IsEnabled = Gear.IsEnabled = ClearBatch.IsEnabled = false;
        RunButton.Text = "Stop";
        (RunButton.Primary, RunButton.Raised) = (false, true);
        Hint.Text = "Searching…";
        ListHint.IsVisible = false;
        RefreshAdd();
        try
        {
            // Batch dense results, but show the first match without waiting for a full batch.
            await Task.Run(async () =>
            {
                var batch = new List<(ulong Target, HashResult Name)>(256);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                async Task Flush()
                {
                    if (batch.Count == 0)
                        return;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (source.IsCancellationRequested)
                            return;
                        if (targets != null)
                            Batch.AddNames(batch);
                        else
                        {
                            matches.InsertRange(matches.Count, [.. batch.Select(hit => hit.Name)]);
                            RefreshCount();
                        }
                        if (string.IsNullOrEmpty(Status.Text))
                            Status.Text = "Searching…";
                    });
                    batch.Clear();
                    clock.Restart();
                }

                bool first = true;
                var hits = targets != null ? HashSearch.Find(targets, wide, settings, gameRoot, source.Token, gate)
                    : HashSearch.Run(input, wide, settings, gameRoot, source.Token, gate).Select(hit => (Target: 0UL, Name: hit));
                await foreach (var hit in hits)
                {
                    gate.Checkpoint();
                    batch.Add(hit);
                    if (first || batch.Count >= 256 || clock.ElapsedMilliseconds >= 50)
                        await Flush();
                    first = false;
                }
                await Flush();
            }, source.Token);
            if (targets != null)
                Batch.Finish();
            Status.Text = targets == null && settings.MaxResults > HashOptions.DefaultResults && matches.Count > 0
                && matches.Count < settings.MaxResults && HashSearch.TryTarget(input, wide, out _)
                ? "No more matches" : "";
            Hint.Text = "No matching names. Check the search settings.";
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
            Status.Text = matches.Count == 0 && targets == null ? "" : error.Message;
        }
        finally
        {
            control = null;
            Pause.IsVisible = false;
            search = null;
            Entry.IsReadOnly = false;
            Headers.IsEnabled = Batch.Headers.IsEnabled = Algorithm.IsEnabled = Gear.IsEnabled = ClearBatch.IsEnabled = true;
            RunButton.Text = "Search";
            (RunButton.Primary, RunButton.Raised) = (true, false);
            RefreshAdd();
        }
    }

    private void Sort(EntryTableHeaderCell header)
    {
        header.SortAscending = !header.SortActive || !header.SortAscending;
        ValueHeader.SortActive = header == ValueHeader;
        SourceHeader.SortActive = header == SourceHeader;
        string Key(HashResult row) => header == ValueHeader ? row.Value : row.Source;
        matches.ResetItems(header.SortAscending
            ? matches.OrderBy(Key, StringComparer.OrdinalIgnoreCase).ToArray()
            : matches.OrderByDescending(Key, StringComparer.OrdinalIgnoreCase).ToArray());
        ResultsScroll.ScrollToHome();
    }

    private void RefreshBatch()
    {
        if (Batched == Single.IsVisible)
        {
            Single.IsVisible = !Batched;
            Batch.IsVisible = ClearBatch.IsVisible = Batched;
            Entry.PlaceholderText = Batched ? "Add more hashes" : "Hash or name";
            if (!Batched)
            {
                search?.Cancel();
                ClearResults();
            }
        }
        RefreshCount();
    }

    /// <summary>Puts the hashes of a text in the list and empties the field; false when it has none.</summary>
    private bool AddToBatch(string text)
    {
        var (hashes, skipped) = HashList.Parse(text, Wide);
        if (hashes.Count == 0)
            return false;
        Batch.Add(hashes);
        Entry.Text = "";
        Status.Text = skipped == 0 ? "" : skipped == 1 ? "1 line had no hash" : $"{skipped:N0} lines had no hash";
        return true;
    }

    private void AddTyped()
    {
        if (SettingsPane.IsVisible)
            ShowSettings(false);
        AddToBatch(Entry.Text ?? "");
        Entry.Focus();
    }

    private void RefreshAdd() => AddHash.IsEnabled = search == null && HashList.Parse(Entry.Text ?? "", Wide).Hashes.Count > 0;

    private async Task Paste()
    {
        try
        {
            string text = (await AppServices.Clipboard.GetTextAsync())?.Trim() ?? "";
            if (text.Length == 0 || Entry.IsReadOnly)
                return;
            // What was typed before the paste goes first.
            string typed = Entry.Text ?? "";
            int start = Math.Min(Entry.SelectionStart, Entry.SelectionEnd), end = Math.Max(Entry.SelectionStart, Entry.SelectionEnd);
            string whole = typed[..Math.Min(start, typed.Length)] + typed[Math.Min(end, typed.Length)..] + "\n" + text;
            if (HashList.Parse(text, Wide).Hashes.Count > (Batched ? 0 : 1))
            {
                if (SettingsPane.IsVisible)
                    ShowSettings(false);
                AddToBatch(whole.Trim());
            }
            else
                Entry.SelectedText = text.Split('\n', '\r')[0];
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "Could not paste hashes");
        }
    }

    private void RefreshCount()
    {
        if (Batched)
        {
            int found = Batch.Found, all = Batch.Entries.Count;
            Count.Text = found > 0 || search != null || Batch.Entries.Any(entry => entry.Note.Length > 0) ? $"{found:N0} of {all:N0} found"
                : all == 1 ? "1 hash" : $"{all:N0} hashes";
            CopyAll.IsEnabled = found > 0;
            return;
        }
        Count.Text = matches.Count == 1 ? "1 result" : $"{matches.Count:N0} results";
        CopyAll.IsEnabled = matches.Count != 0;
        Hint.IsVisible = matches.Count == 0;
    }

    private void DiscardRow(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HashResult row } && matches.Remove(row))
        {
            RefreshCount();
            if (matches.Count == 0)
                Hint.Text = search == null ? "No results left." : "Searching…";
        }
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
        SearchPane.IsVisible = SearchActions.IsVisible = !visible;
        SettingsPane.IsVisible = SettingsActions.IsVisible = visible;
        // A mark in the field, not a button on it: its ink alone says the settings are open.
        if (visible)
            Gear.Foreground = ObjectFilterButton.Ink;
        else
            Gear.ClearValue(ForegroundProperty);
        if (visible)
        {
            FillSettings(options);
            Mode.Focus();
        }
        else
            Entry.Focus();
    }

    private void FillSettings(HashOptions settings)
    {
        MaxBytes.Text = settings.MaxBytes.ToString(CultureInfo.InvariantCulture);
        MinBytes.Text = settings.MinBytes.ToString(CultureInfo.InvariantCulture);
        MaxResults.Text = settings.MaxResults == int.MaxValue ? "" : settings.MaxResults.ToString(CultureInfo.InvariantCulture);
        Exact.IsChecked = settings.MinBytes == settings.MaxBytes;
        Mode.SelectedIndex = (int)settings.Mode;
        MinWords.Text = settings.MinWords.ToString(CultureInfo.InvariantCulture);
        MaxWords.Text = settings.MaxWords.ToString(CultureInfo.InvariantCulture);
        Prefixes.Text = settings.Prefixes;
        Suffixes.Text = settings.Suffixes;
        Separators.Text = settings.Separators;
        Alphabet.Text = settings.Alphabet;
        Alphabet.CaretIndex = 0;
        AlsoJoined.IsChecked = settings.AlsoJoined;
        PrefixOptional.IsChecked = settings.PrefixOptional;
        SuffixOptional.IsChecked = settings.SuffixOptional;
        ShowCases(settings.CaseSensitive, settings.FirstWord, settings.NextWords);
        Exclude.Text = settings.Exclude;
        MinBytes.Invalid = Exclude.Invalid = MinWords.Invalid = MaxWords.Invalid = Alphabet.Invalid = false;
        MaxBytes.Invalid = MaxResults.Invalid = false;
        Generate.IsChecked = settings.Collisions;
        // Checkboxes edit a draft. Cancel and Escape must leave the applied list untouched.
        dictionaries.Clear();
        foreach (var list in settings.Dictionaries)
            dictionaries.Add(list with { });
        DictionaryScroll.ScrollToHome();
        OptionsScroll.ScrollToHome();
        UpdateMode();
    }

    private void UpdateMode()
    {
        var mode = (HashMode)Mode.SelectedIndex;
        Generate.IsVisible = mode == HashMode.Automatic;
        AffixFields.IsVisible = !Generate.IsVisible;
        WordFields.IsVisible = CaseFields.IsVisible = mode == HashMode.Words;
        CharacterFields.IsVisible = mode == HashMode.Characters;
        // Still there, so the sheet keeps its shape; characters just don't come from a list.
        ListsPanel.IsEnabled = mode != HashMode.Characters;
        ListsPanel.Opacity = ListsPanel.IsEnabled ? 1 : 0.4;
        UpdateNote();
    }

    // Set together, as choosing a case also turns Match case on, and turning that off clears the cases.
    private bool choosingCases;

    private void ShowCases(bool matchCase, WordCases firstWord, WordCases nextWords)
    {
        choosingCases = true;
        MatchCase.IsChecked = matchCase;
        for (int i = 0; i < 4; i++)
        {
            FirstWordCases[i].IsChecked = firstWord.HasFlag((WordCases)(1 << i));
            NextWordsCases[i].IsChecked = nextWords.HasFlag((WordCases)(1 << i));
        }
        choosingCases = false;
    }

    private static WordCases Cases(SquareCheckBox[] boxes) =>
        (WordCases)boxes.Select((box, i) => box.IsChecked == true ? 1 << i : 0).Sum();

    private void UpdateNote()
    {
        SettingsNote.Foreground = Ui.Theme.TextDim;
        SettingsNote.Text = Wide && Generate.IsVisible && Generate.IsChecked == true ? "64-bit strings can take very long to find." : "";
    }

    private void Complain(string problem)
    {
        SettingsNote.Foreground = Ui.Theme.Error;
        SettingsNote.Text = problem;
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
            Complain(error.Message);
        }
    }

    /// <summary>Takes the settings as they are now, or says what is wrong with them.</summary>
    private bool ApplySettings()
    {
        var mode = (HashMode)Mode.SelectedIndex;
        static bool Number(FlatTextField field, int maximum, out int value)
        {
            field.Invalid = !int.TryParse(field.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
                || value < 1 || value > maximum;
            return !field.Invalid;
        }

        if (!Number(MaxBytes, 4096, out int bytes))
        {
            Complain("Enter 1 to 4096 bytes.");
            return false;
        }
        int min = bytes;
        if (Exact.IsChecked != true && !Number(MinBytes, bytes, out min))
        {
            Complain($"Enter a minimum of 1 to {bytes} bytes.");
            return false;
        }
        int limit = int.MaxValue;
        MaxResults.Invalid = false;
        if (!string.IsNullOrWhiteSpace(MaxResults.Text) && !Number(MaxResults, int.MaxValue, out limit))
        {
            Complain("Enter a result limit, or leave it blank.");
            return false;
        }
        int start = 1, end = 3;
        if (mode == HashMode.Words && (!Number(MaxWords, 64, out end) || !Number(MinWords, end, out start)))
        {
            Complain("Enter a word count from 1 to 64.");
            return false;
        }
        WordCases firstWord = Cases(FirstWordCases), nextWords = Cases(NextWordsCases);
        if (mode == HashMode.Words && MatchCase.IsChecked == true
            && (firstWord == WordCases.None || end > 1 && nextWords == WordCases.None))
        {
            Complain($"Select at least one case for the {(firstWord == WordCases.None ? "first word" : "next words")}.");
            return false;
        }
        string alphabet = Alphabet.Text ?? "";
        Alphabet.Invalid = mode == HashMode.Characters && (alphabet.Length == 0 || !alphabet.All(char.IsAscii));
        if (Alphabet.Invalid)
        {
            Complain("Enter at least one ASCII character.");
            return false;
        }
        string exclude = Exclude.Text ?? "";
        bool matchCase = MatchCase.IsChecked == true;
        Exclude.Invalid = mode == HashMode.Characters
            && new HashOptions { Alphabet = alphabet, Exclude = exclude, CaseSensitive = matchCase }.AllowedAlphabet.Length == 0;
        if (Exclude.Invalid)
        {
            Complain("Every character is excluded.");
            return false;
        }
        if (mode != HashMode.Characters && !dictionaries.Any(list => list.Enabled && !list.Missing)
            && (mode == HashMode.Words || Generate.IsChecked != true && root.Length == 0))
        {
            Complain("Select at least one available dictionary.");
            return false;
        }
        try
        {
            HashDictionary.Save(dictionaries);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Complain($"Could not save dictionaries: {error.Message}");
            return false;
        }
        options = new(bytes, limit, Generate.IsChecked == true)
        {
            Dictionaries = [.. dictionaries], Mode = mode, MinBytes = min, CaseSensitive = matchCase, Exclude = exclude,
            MinWords = start, MaxWords = end, Alphabet = alphabet, AlsoJoined = AlsoJoined.IsChecked == true,
            FirstWord = firstWord, NextWords = nextWords,
            PrefixOptional = PrefixOptional.IsChecked == true, SuffixOptional = SuffixOptional.IsChecked == true,
            Prefixes = Prefixes.Text ?? "", Suffixes = Suffixes.Text ?? "", Separators = Separators.Text ?? ""
        };
        return true;
    }
}
