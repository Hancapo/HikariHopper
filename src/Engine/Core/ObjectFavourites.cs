namespace HikariHopper.Core;

/// <summary>
/// The objects of each game's shelf the user starred, by name: the same for both of GTA V's editions, whose objects are
/// too. Saved as they change; <see cref="Changed"/> tells the open shelves.
/// </summary>
internal static class ObjectFavourites
{
    public const string Key = "world/favourites";

    /// <summary>A game's favourites are others.</summary>
    public static event Action? Changed;

    /// <summary>A game's, by its id.</summary>
    public static IReadOnlySet<string> Of(string game) => AppSettings.GetStringList($"{Key}/{game}").ToHashSet(StringComparer.Ordinal);

    /// <summary>Makes an object one of its game's favourites, or no longer one.</summary>
    public static void Set(string game, string name, bool favourite)
    {
        IReadOnlySet<string> before = Of(game);
        if (before.Contains(name) == favourite)
            return;
        AppSettings.SetStringList($"{Key}/{game}", favourite ? [.. before, name] : before.Where(other => other != name));
        Changed?.Invoke();
    }
}
