using HikariHopper.Core;

namespace HikariHopper.Rendering;

// Each game's material families (MaterialFamily.cs), made with the renderer by the game's module, in the order each
// game's are asked which one a material is.
internal sealed partial class ViewportRenderer
{
    private (GameModule Game, MaterialFamily[] Families)[] materialFamilies = [];

    /// <summary>Every game's families, each game's in the order they claim materials.</summary>
    internal IEnumerable<MaterialFamily> Families => materialFamilies.SelectMany(game => game.Families);

    /// <summary>A game's families.</summary>
    internal IReadOnlyList<MaterialFamily> FamiliesOf(GameModule game) =>
        Array.Find(materialFamilies, entry => ReferenceEquals(entry.Game, game)).Families ?? [];

    /// <summary>The family that's a <typeparamref name="T"/>.</summary>
    internal T Family<T>() where T : MaterialFamily => Families.OfType<T>().First();

    /// <summary>The family a material is drawn with: the first to claim it.</summary>
    /// <exception cref="NotSupportedException">No game's family draws it.</exception>
    internal MaterialFamily FamilyOf(SceneMaterial material)
    {
        foreach (var (_, families) in materialFamilies)
            foreach (MaterialFamily family in families)
                if (family.Claims(material))
                    return family;
        throw new NotSupportedException($"No family draws the material {material.Shader}.");
    }

    private void CreateMaterialFamilies() =>
        materialFamilies = [.. Core.GameCatalog.Modules.Select(game => (game, game.CreateMaterialFamilies(this).ToArray()))];
}
