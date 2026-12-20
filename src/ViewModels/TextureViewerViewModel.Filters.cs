using System.Runtime.CompilerServices;
using CommonFury.Textures;
using HikariHopper.Textures;

namespace HikariHopper.ViewModels;

internal readonly record struct TextureFilters(string? Format, TextureSize? Resolution, bool? UsesAlpha, bool? HasMipmaps,
    bool ModifiedOnly = false);

public sealed partial class TextureViewerViewModel
{
    internal TextureFilters Filters { get; private set; }
    internal bool Filtering => textureSearch.Length > 0 || Filters != default;

    internal void ApplyFilters(TextureFilters filters)
    {
        if (Filters == filters)
            return;
        Filters = filters;
        if (!filters.UsesAlpha.HasValue)
            scan = null;
        RefreshFilteredSelection();
    }

    private void RefreshFilteredSelection()
    {
        RefreshTextureResults();
        OnPropertyChanged(nameof(CanRemoveSelection));
        EmitDerived();
    }

    internal bool Matches(TextureItem item, TextureFilters filters) =>
        (!filters.ModifiedOnly || item.Modified)
        && item.Name.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
        && (filters.Format is null || filters.Format == item.ExactFormatName)
        && (filters.Resolution is not { } size || size.Width == item.Texture.Width && size.Height == item.Texture.Height)
        && (filters.HasMipmaps is null || filters.HasMipmaps == (item.MipCount > 1))
        && (filters.UsesAlpha is null || alpha.TryGetValue(item.Texture.Surface, out var reading) && reading.Value == filters.UsesAlpha);

    // Immutable surfaces survive renames and undo. Do not keep old pixel buffers alive for the cache.
    private sealed record AlphaReading(bool? Value);
    private readonly ConditionalWeakTable<TextureSurface, AlphaReading> alpha = new();
    private sealed record AlphaScan(int Generation);
    private volatile AlphaScan? scan;

    internal bool ReadingAlpha => scan?.Generation == generation;

    private void EnsureAlphaReadings()
    {
        if (ReadingAlpha)
            return;
        var pending = TexturesModel.Select(item => item.Texture)
            .Where(texture => !alpha.TryGetValue(texture.Surface, out _)).ToArray();
        if (pending.Length == 0)
            return;

        var request = new AlphaScan(generation);
        scan = request;
        pool.Start(() =>
        {
            foreach (var texture in pending)
            {
                if (!ReferenceEquals(scan, request) || request.Generation != Volatile.Read(ref generation))
                    return;
                bool? value = null;
                try
                {
                    value = TextureCompression.HasTransparency(texture);
                }
                catch (Exception error)
                {
                    // An undecodable texture belongs to neither alpha category.
                    Logger.Warning(error, "Could not check alpha for {Texture}", texture.Name);
                }
                alpha.TryAdd(texture.Surface, new AlphaReading(value));
            }
            Post(() =>
            {
                if (!ReferenceEquals(scan, request) || request.Generation != generation)
                    return;
                scan = null;
                RefreshFilteredSelection();
            });
        }, PriorityMips);
    }
}
