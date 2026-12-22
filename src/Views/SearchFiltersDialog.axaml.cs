using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using HikariHopper.Core;
using HikariHopper.Core.Search;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

internal sealed class SearchTypeChoice(string extension, Action changed) : ObservableObject
{
    private bool selected;
    private int count;

    public string Extension => extension;
    public string Label => extension.Length == 0 ? "None" : extension.ToLowerInvariant();
    public string Kind { get; } = extension.Length == 0 ? "No extension" : RpfProvider.FileKind("file" + extension);

    public int Count
    {
        get => count;
        set => SetProperty(ref count, value);
    }

    public bool Selected
    {
        get => selected;
        set
        {
            if (SetProperty(ref selected, value))
                changed();
        }
    }
}

public partial class SearchFiltersDialog : ModalSheet
{
    private readonly Dictionary<string, SearchTypeChoice> choices = new(StringComparer.OrdinalIgnoreCase);
    private bool setting;
    private ExplorerViewModel Model => (ExplorerViewModel)DataContext!;

    public SearchFiltersDialog()
    {
        InitializeComponent();
        SmoothScrolling.Attach(Scroller);
        FindType.TextChanged += (_, _) => ShowChoices();
        ClearFind.Click += (_, _) =>
        {
            FindType.Text = "";
            FindType.Focus();
        };
        foreach (var field in new[] { Minimum, Maximum })
            field.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.TextProperty)
                    ApplyChoices();
            };
        foreach (var combo in new[] { MinimumUnit, MaximumUnit })
        {
            combo.ItemsSource = Enum.GetValues<SearchSizeUnit>();
            combo.SelectionChanged += (_, _) => ApplyChoices();
        }
        ClearFilters.Click += (_, _) =>
        {
            Reset(SearchFilters.None);
            ApplyChoices();
            FindType.Focus();
        };
        ThemedToolTip.Set(ClearFilters, "Clear filters and keep the name search and sort order");
        Closed += (_, _) =>
        {
            Model.PropertyChanged -= OnModelChanged;
            Model.CountSearchTypes(false);
        };
    }

    protected override void OnPresented()
    {
        Reset(Model.Filters);
        Model.PropertyChanged += OnModelChanged;
        Model.CountSearchTypes(true);
        FindType.Focus();
    }

    private void Reset(SearchFilters filters)
    {
        setting = true;
        FindType.Text = "";
        Minimum.Text = filters.Minimum?.Value.ToString(CultureInfo.InvariantCulture) ?? "";
        Maximum.Text = filters.Maximum?.Value.ToString(CultureInfo.InvariantCulture) ?? "";
        MinimumUnit.SelectedItem = filters.Minimum?.Unit ?? SearchSizeUnit.MB;
        MaximumUnit.SelectedItem = filters.Maximum?.Unit ?? SearchSizeUnit.MB;
        // Keep checked types available even when the current name or scope has no matches for them.
        foreach (string extension in filters.Extensions)
            choices.TryAdd(extension, new SearchTypeChoice(extension, ApplyChoices));
        foreach (var choice in choices.Values)
            choice.Selected = filters.Extensions.Contains(choice.Extension);
        ClearFilters.IsEnabled = filters.Active;
        MatchCount.Text = "Counting…";
        setting = false;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ExplorerViewModel.FilterCounts) || Model.FilterCounts is not { } counts)
            return;
        if (!Minimum.Invalid && !Maximum.Invalid)
        {
            MatchCount.Foreground = Model.SearchError.Length > 0 ? Ui.Theme.Error : Ui.Theme.TextDim;
            MatchCount.Text = Model.SearchError.Length > 0 ? "Invalid regular expression"
                : $"{counts.Matching:N0} of {counts.Total:N0} files{(Model.SearchIndexing ? "…" : "")}";
        }
        // Update counts in place so checking a type or changing a bound keeps the user's place.
        int previous = choices.Count;
        foreach (string extension in counts.ByType.Keys)
            if (!choices.ContainsKey(extension))
                choices.Add(extension, new SearchTypeChoice(extension, ApplyChoices));
        foreach (var choice in choices.Values)
            choice.Count = counts.ByType.GetValueOrDefault(choice.Extension);
        if (Types.ItemsSource is null || previous != choices.Count)
            ShowChoices();
    }

    private void ShowChoices()
    {
        string text = FindType.Text?.Trim() ?? "";
        ClearFind.IsVisible = !string.IsNullOrEmpty(FindType.Text);
        Types.ItemsSource = choices.Values.Where(choice => choice.Label.Contains(text, StringComparison.OrdinalIgnoreCase)
                || choice.Kind.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(choice => choice.Count).ThenBy(choice => choice.Label, StringComparer.OrdinalIgnoreCase).ToList();
        EmptyTypes.IsVisible = Types.ItemCount == 0;
    }

    private static SearchSize? ReadSize(FlatTextField field, FlatComboBox combo)
    {
        field.Invalid = false;
        string text = field.Text?.Trim().Replace(',', '.') ?? "";
        if (text.Length == 0)
            return null;
        if (combo.SelectedItem is SearchSizeUnit unit
            && decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
            && value <= (decimal)long.MaxValue / (int)unit)
            return new SearchSize(value, unit);
        field.Invalid = true;
        return null;
    }

    private void ApplyChoices()
    {
        if (setting || !IsOpen)
            return;
        SearchSize? minimum = ReadSize(Minimum, MinimumUnit);
        SearchSize? maximum = ReadSize(Maximum, MaximumUnit);
        bool inverted = minimum?.Bytes > maximum?.Bytes;
        if (inverted)
            Minimum.Invalid = Maximum.Invalid = true;
        if (Minimum.Invalid || Maximum.Invalid)
        {
            ClearFilters.IsEnabled = true;
            MatchCount.Foreground = Ui.Theme.Error;
            MatchCount.Text = inverted ? "Minimum exceeds maximum" : "Enter a valid size";
            return;
        }
        var filters = new SearchFilters(choices.Values.Where(choice => choice.Selected).Select(choice => choice.Extension), minimum, maximum);
        ClearFilters.IsEnabled = filters.Active;
        MatchCount.Foreground = Ui.Theme.TextDim;
        MatchCount.Text = "Counting…";
        Model.ApplySearchFilters(filters);
    }
}
