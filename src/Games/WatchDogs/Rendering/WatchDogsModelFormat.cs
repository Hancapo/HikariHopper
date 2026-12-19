using DogsFury.Archives;
using DogsFury.Hashing;
using HikariHopper.Rendering;
using HikariHopper.Textures;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsModelFormat : ModelFormat
{
    public override uint Magic => WatchDogsScene.Magic;

    public override string? Kind(string name) => name.EndsWith(".xbg", StringComparison.OrdinalIgnoreCase) ? "XBG Model" : null;

    public override ModelContent Read(string name, ReadOnlySpan<byte> data, ModelReadInputs inputs)
    {
        var game = inputs.Source?.Game;
        var files = game?.Keys is WatchDogsKeys ? WatchDogsFiles.ForGame(game.Root) : null;
        string? path = inputs.Source?.ArchivePath;
        using var local = path?.EndsWith(".fat", StringComparison.OrdinalIgnoreCase) == true ? FatArchive.Open(path) : null;
        byte[]? Resolve(string file)
        {
            if (local is not null && local.TryGetEntry(FileHash.Compute(file), out var entry))
            {
                try { return local.Read(entry.NameHash); }
                catch (InvalidDataException) { }
            }
            return files?.Read(file);
        }

        DrawableScene scene = WatchDogsScene.Read(name, data, Resolve, out _);
        return new ModelContent(scene.Box, new ViewportMesh(scene.Origin), scene);
    }

    public override bool TakesTexturesBack => false;

    public override IReadOnlyList<DictionaryTexture> EmbeddedTextures(string name, ReadOnlySpan<byte> data) => [];

    public override byte[] EmbeddedDictionary(string name, ReadOnlySpan<byte> data, IReadOnlyList<DictionaryTexture>? given) =>
        throw new NotSupportedException("XBG materials reference external textures");
}
