using HikariHopper.Core;

namespace HikariHopper.ViewModels;

/// <summary>The maps the user makes in a tab's world: every tab of the installation has the same ones.</summary>
public sealed partial class ExplorerViewModel
{
    private static readonly string[] MapProperties = [nameof(MapsUnsaved), nameof(MapsNote), nameof(MapsFailed)];

    private MapEdits? maps;

    /// <summary>The user's maps, once the tab's world has been shown; null for a game whose maps HikariHopper doesn't write.</summary>
    internal MapEdits? Maps => maps;

    /// <summary>How many of them have something not saved.</summary>
    public int MapsUnsaved => maps?.Unsaved ?? 0;

    /// <summary>What the last save of them did, or what stopped it.</summary>
    public string MapsNote => maps?.Note ?? "";

    /// <summary>Whether <see cref="MapsNote"/> says what stopped it.</summary>
    public bool MapsFailed => maps?.Failed == true;

    /// <summary>Saves the maps changed, to the folder picked for them: asked for the first time.</summary>
    public Task<bool> SaveMaps() => maps is null ? Task.FromResult(true) : MapSaving.Save(maps, [.. maps.Maps.Where(map => map.Changed)]);

    private void AttachMaps()
    {
        if (maps is not null || GameCatalog.Edition(Provider.GameEditionId) is not { } edition || edition.Game.Module.MapFormat(edition) is null)
            return;
        maps = MapEdits.For(Provider.GamePath, edition);
        maps.Changed += OnMapsChanged;
        OnMapsChanged();
    }

    private void DetachMaps()
    {
        if (maps is null)
            return;
        maps.Changed -= OnMapsChanged;
        maps = null;
        OnMapsChanged();
    }

    private void OnMapsChanged() => RaiseAll(MapProperties);
}
