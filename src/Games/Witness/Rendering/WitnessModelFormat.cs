using HikariHopper.Rendering;
using HikariHopper.Textures;
using Witfury.Models;

namespace HikariHopper.Games.Witness;

internal sealed class WitnessModelFormat : ModelFormat
{
    // The kind of asset a mesh is, which every one starts with.
    public override uint Magic => 4;

    public override string? Kind(string name) => name.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase) ? "Mesh" : null;

    public override ModelContent Read(string name, ReadOnlySpan<byte> data, ModelReadInputs inputs)
    {
        var game = inputs.Source?.Game;
        var files = game?.Keys is WitnessKeys ? WitnessFiles.ForGame(game.Root) : null;
        DrawableScene scene = WitnessScene.Read(name, MeshAsset.Read(data.ToArray()), texture => files?.Texture(texture));
        return new ModelContent(scene.Box, new ViewportMesh(scene.Origin), scene);
    }

    public override bool TakesTexturesBack => false;

    public override IReadOnlyList<DictionaryTexture> EmbeddedTextures(string name, ReadOnlySpan<byte> data) => [];

    public override byte[] EmbeddedDictionary(string name, ReadOnlySpan<byte> data, IReadOnlyList<DictionaryTexture>? given) =>
        throw new NotSupportedException("Mesh materials reference external textures");
}
