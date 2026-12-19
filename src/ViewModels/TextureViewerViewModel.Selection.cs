using Avalonia.Input;
using HikariHopper.Textures;

namespace HikariHopper.ViewModels;

internal enum TextureSort
{
    Dictionary,
    Name,
    Resolution,
    Format,
    FileSize,
}

public sealed partial class TextureViewerViewModel
{
    private string textureSearch = "";
    private string searchTerm = "";
    private TextureItem[]? results;
    private int[]? resultRows;

    internal TextureSort SortBy { get; private set; }
    internal bool SortDescending { get; private set; }

    internal void SortTextures(TextureSort sort, bool? descending = null)
    {
        bool reverse = sort != TextureSort.Dictionary && (descending ?? sort is TextureSort.Resolution or TextureSort.FileSize);
        if (SortBy == sort && SortDescending == reverse)
            return;
        SortBy = sort;
        SortDescending = reverse;
        RefreshTextureResults();
    }

    public string TextureSearch
    {
        get => textureSearch;
        set
        {
            if (!SetProperty(ref textureSearch, value ?? ""))
                return;
            searchTerm = textureSearch.Trim();
            RefreshTextureResults();
            OnPropertyChanged(nameof(CanRemoveSelection));
            EmitDerived();
        }
    }

    // Keep document indices stable for edits, undo and thumbnail jobs. The rail reuses the same rows.
    public IReadOnlyList<TextureItem> VisibleTextures => results is null ? TexturesModel : results;

    public bool SelectionOutsideResults => searchTerm.Length > 0 && selectedRows.Any(row => !Matches(row));

    internal int CurrentResult => ResultIndex(selectedIndex);

    private int ResultIndex(int row) => resultRows is null ? row : Array.IndexOf(resultRows, row);

    private int DocumentRow(int index) => resultRows?[index] ?? index;

    private bool Matches(int row) => RecordAt(row) is { } item && item.Name.Contains(searchTerm, StringComparison.OrdinalIgnoreCase);

    private void RefreshTextureResults()
    {
        if (textureSearch.Length == 0 && SortBy == TextureSort.Dictionary)
        {
            if (results is null)
                return;
            results = null;
            resultRows = null;
        }
        else
        {
            IEnumerable<int> rows = Enumerable.Range(0, TextureCount);
            if (searchTerm.Length > 0)
                rows = rows.Where(Matches);

            // Stable ordering keeps ties in dictionary order in either direction.
            IEnumerable<int> Sort<T>(Func<TextureItem, T> key, IComparer<T>? comparer = null) => SortDescending
                ? rows.OrderByDescending(i => key(TexturesModel[i]), comparer)
                : rows.OrderBy(i => key(TexturesModel[i]), comparer);

            resultRows = (SortBy switch
            {
                TextureSort.Name => Sort(item => item.Name, StringComparer.OrdinalIgnoreCase),
                TextureSort.Resolution => Sort(item => (long)item.Texture.Width * item.Texture.Height),
                TextureSort.Format => Sort(item => item.FormatName, StringComparer.OrdinalIgnoreCase),
                TextureSort.FileSize => Sort(item => item.DataSize),
                _ => rows,
            }).ToArray();
            results = Array.ConvertAll(resultRows, row => TexturesModel[row]);
        }
        OnPropertyChanged(nameof(VisibleTextures));
    }

    internal void SelectResult(int index, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (index >= 0 && index < VisibleTextures.Count)
            SelectTexture(DocumentRow(index), modifiers);
    }

    /// <summary>Selects a row: plain click selects only it, Ctrl toggles it, Shift selects the range from the anchor
    /// (Ctrl+Shift adds the range).</summary>
    public void SelectTexture(int row, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (OperationBusy || RecordAt(row) is null)
            return;
        bool control = modifiers.HasFlag(KeyModifiers.Control);
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);
        SortedSet<int> rows;
        if (shift)
        {
            int target = ResultIndex(row);
            if (target < 0)
                return;
            int anchor = ResultIndex(selectionAnchor);
            if (anchor < 0)
                anchor = target;
            rows = [.. Enumerable.Range(Math.Min(anchor, target), Math.Abs(anchor - target) + 1).Select(DocumentRow)];
            if (control)
                rows.UnionWith(selectedRows.Where(Matches));
            selectionAnchor = DocumentRow(anchor);
        }
        else if (control)
        {
            rows = [.. selectedRows.Where(Matches)];
            if (!rows.Remove(row))
                rows.Add(row);
            selectionAnchor = row;
        }
        else
        {
            rows = [row];
            selectionAnchor = row;
        }
        int current = rows.Contains(row) ? row : rows.Count > 0 ? FirstVisible(rows) : -1;
        SetTextureSelection(rows, current);
    }

    private int FirstVisible(SortedSet<int> rows) => resultRows is null ? rows.Min : resultRows.First(rows.Contains);

    /// <summary>Right-click: keeps a selection that already contains <paramref name="row"/>, making it current.</summary>
    public void SelectContextTexture(int row)
    {
        if (!selectedRows.Contains(row) || SelectionOutsideResults)
            SelectTexture(row);
        else if (!OperationBusy)
            SetTextureSelection(selectedRows, row);
    }

    public void SelectAllTextures()
    {
        if (OperationBusy)
            return;
        if (VisibleTextures.Count == 0)
            return;
        SortedSet<int> rows = [.. Enumerable.Range(0, VisibleTextures.Count).Select(DocumentRow)];
        selectionAnchor = DocumentRow(0);
        SetTextureSelection(rows, rows.Contains(selectedIndex) ? selectedIndex : selectionAnchor);
    }

    public void SetMipLevel(int level)
    {
        if (SelectedRecord() is not { } record)
            return;
        int normalized = Math.Max(0, Math.Min(level, record.MipCount - 1));
        if (normalized == mipLevel)
            return;
        mipLevel = normalized;
        if (ReadyView(channel, normalized) is { } ready)
        {
            ShowMip(selectedIndex, channel, normalized, ready);
            PruneViews();
            Prefetch(selectedIndex, record.Texture, channel, normalized);
            return;
        }
        // Not decoded yet: the current mip stays on screen until this one is.
        previewLoading = true;
        EmitSelectionChanged();
        EmitStateChanged();
        RequestPreview();
    }

    /// <summary>Shows <c>rgba</c>, <c>r</c>, <c>g</c>, <c>b</c> or <c>a</c>; other values are ignored.</summary>
    public void SetChannel(string mode)
    {
        string normalized = mode.ToLowerInvariant();
        if (!TextureOperations.Channels.Contains(normalized) || normalized == channel)
            return;
        channel = normalized;
        if (ReadyView(normalized, mipLevel) is { } ready)
        {
            ShowMip(selectedIndex, normalized, mipLevel, ready);
            PruneViews();
            if (SelectedRecord() is { } record)
                Prefetch(selectedIndex, record.Texture, normalized, mipLevel);
            return;
        }
        // Not made yet: the current view stays on screen until this one is, made from the decoded RGBA if it is here.
        previewLoading = SelectedRecord() is not null;
        EmitSelectionChanged();
        EmitStateChanged();
        RequestPreview();
    }

    public int EstimatedMipCount(int width, int height, int minMipSize) =>
        TextureDimensions.MipCountForDimensions(width, height, minMipSize);

    /// <summary><c>"8 × 4"</c>, or <c>"—"</c> for invalid dimensions.</summary>
    public string EstimatedSmallestMipDimensions(int width, int height, int minMipSize)
    {
        var dimensions = TextureDimensions.MipDimensionsForMinimum(width, height, minMipSize);
        if (dimensions.Count == 0)
            return "—";
        (int mipWidth, int mipHeight) = dimensions[^1];
        return $"{mipWidth} × {mipHeight}";
    }

    /// <summary>True when every selected texture rounds within <see cref="MaximumDimension"/>.</summary>
    public bool ValidPowerOfTwoSelection(string mode)
    {
        try
        {
            return selectedRows.Count > 0 && SelectionRecords().All(record =>
            {
                (int width, int height) = TextureDimensions.PowerOfTwoDimensions(record.Item.Texture.Width, record.Item.Texture.Height, mode);
                return Math.Max(width, height) <= MaximumDimension;
            });
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The current texture rounded with <paramref name="mode"/>, or null without one or for an invalid mode.</summary>
    public TextureSize? PowerOfTwoSize(string mode)
    {
        if (SelectedRecord() is null)
            return null;
        try
        {
            (int width, int height) = TextureDimensions.PowerOfTwoDimensions(SelectedWidth, SelectedHeight, mode);
            return new TextureSize(width, height);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void SetTextureSelection(IEnumerable<int> rows, int current)
    {
        selectedRows = [.. rows];
        ApplyModelSelection();
        // Still the texture on screen (a right click on it, say): keep its preview and mip rather than decode it again.
        if (current >= 0 && current == selectedIndex && previewImage is not null
            && ReferenceEquals(RecordAt(current)?.Texture, previewTexture))
        {
            EmitSelectionChanged();
            EmitStateChanged();
            return;
        }
        selectedIndex = current;
        mipLevel = 0;
        ClearPreview();
        previewLoading = current >= 0;
        EmitSelectionChanged();
        EmitStateChanged();
        RequestPreview();
    }
}
