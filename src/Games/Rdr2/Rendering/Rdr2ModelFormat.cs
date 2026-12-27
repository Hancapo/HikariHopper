using CommonFury.Numerics;
using HikariHopper.Textures;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// Red Dead Redemption 2's models: RSC8 resources, read through RedFury. A drawable, drawable dictionary or fragment is
/// shown with its materials, its textures from its own dictionaries first and then those named for it, the game's for
/// it (Rdr2TextureIndex) and the ones beside it; a collision with its materials named from the game's materials.meta,
/// and a navmesh at its map coordinates. Textures edited from a model can't go back into it yet: they are a dictionary
/// of their own, saved elsewhere.
/// </summary>
internal sealed class Rdr2ModelFormat : RageModelFormat
{
    public static Rdr2ModelFormat Instance { get; } = new();

    private Rdr2ModelFormat()
    {
    }

    public override uint Magic => RedFury.Resources.Rsc8Header.Magic;

    public override bool TakesTexturesBack => false;

    public override ModelContent Read(string name, ReadOnlySpan<byte> data, ModelReadInputs inputs)
    {
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension == ".ybn")
        {
            RedFury.Ybn.Ybn ybn = RedFury.Ybn.Ybn.Read(data);
            return new ModelContent(new Aabb3(ybn.Root.BoxMin, ybn.Root.BoxMax), Rdr2CollisionMesh.Build(ybn, inputs.CollisionMaterials as RedFury.Collisions.CollisionMaterialCatalog));
        }
        if (extension == ".ynv")
        {
            (ViewportMesh mesh, Aabb3 box) = Rdr2CollisionMesh.Navmesh(RedFury.Ynv.Ynv.Read(data));
            return new ModelContent(box, mesh);
        }
        DrawableScene scene = Rdr2Scene.Read(name, data, inputs.Lookup(), inputs.CollisionMaterials as RedFury.Collisions.CollisionMaterialCatalog);
        return new ModelContent(scene.Box, new ViewportMesh(scene.Origin), scene);
    }

    public override IReadOnlyList<DictionaryTexture> EmbeddedTextures(string name, ReadOnlySpan<byte> data) =>
        Rdr2Scene.EmbeddedTextures(name, data);

    /// <remarks>Always the model's own, as the game stores them: what RedFury writes back exactly.</remarks>
    public override byte[] EmbeddedDictionary(string name, ReadOnlySpan<byte> data, IReadOnlyList<DictionaryTexture>? given) =>
        Rdr2Scene.EmbeddedDictionary(name, data);
}
