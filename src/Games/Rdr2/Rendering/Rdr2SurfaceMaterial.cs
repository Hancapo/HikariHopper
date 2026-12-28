using HikariHopper.Textures;
using RedMaterial = RedFury.Drawables.Material;
using RedReference = RedFury.Drawables.TextureReference;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// A Red Dead Redemption 2 material: RedFury's material (<see cref="Rdr2Material"/>), drawn with Rdr2/surface.hlsl, and, on
/// a GPU that can't bind its textures, with a plain textured program over its colour and bumps (<see cref="Plain"/>).
/// Textures it names that aren't found are in its MissingTextures.
/// </summary>
internal sealed class Rdr2SurfaceMaterial : SceneMaterial
{
    private Rdr2SurfaceMaterial(Rdr2Material material) => Material = material;

    /// <summary>Its values and textures, as Rdr2/surface.hlsl reads them.</summary>
    public Rdr2Material Material { get; }

    public static Rdr2SurfaceMaterial From(RedMaterial material, Func<RedReference, DictionaryTexture?> resolve)
    {
        Rdr2Material rdr2 = Rdr2Material.From(material, resolve);
        return new Rdr2SurfaceMaterial(rdr2)
        {
            Shader = material.ShaderName,
            AlphaMode = rdr2.Blend ? AlphaMode.Blend : rdr2.AlphaMode == 1 ? AlphaMode.Mask : AlphaMode.Opaque,
            Decal = rdr2.Decal,
            MissingTextures = [.. rdr2.MissingTextures.Order(StringComparer.OrdinalIgnoreCase)],
        };
    }

    public override bool Modulates => Material.NormalOnly;

    internal override IEnumerable<DictionaryTexture?> BoundTextures() => Material.Textures;

    internal override PlainTextures? Plain => new(Material.Textures[0], Material.Textures[1], Material.MissingBase);
}
