using TextureData = System.Collections.Generic.IReadOnlyDictionary<string, System.ReadOnlyMemory<byte>>;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>
/// The game's maps its ambient light is worked out from, read from its texture dictionaries: the ground's tiles
/// (ambientmapdata-N, 24 by 24 of 512 m), the same of the whole world at once, and its ambient volumes (amvg-N, 48 by 48
/// of 256 m). Tiles count from the west, then from the north. Read on any thread.
/// </summary>
/// <param name="read">A texture dictionary's textures by its name, each its data by its own (in lower case); none when the game hasn't it.</param>
internal sealed class Rdr2AmbientFiles(Func<string, TextureData?> read)
{
    /// <summary>Every ambient box of the game's, and a zone's cells by their names (<see cref="Rdr2AmbientBoxes"/>): none unless they're set.</summary>
    internal Func<IReadOnlyList<Rdr2AmbientBox>> Boxes { get; init; } = () => [];

    internal Func<int, IReadOnlyDictionary<string, Rdr2AmbientCells>?> Zone { get; init; } = _ => null;

    /// <summary>The tiles a side of the ground's, and of the volumes'.</summary>
    internal const int Tiles = 24, Volumes = 48;

    /// <summary>Texels a side: a ground tile's and the whole world's, a volume's, and a volume's map of what's near it.</summary>
    internal const int TileTexels = 256, VolumeTexels = 64, VolumeLayers = 8, ReachTexels = 128;

    /// <summary>The ground of a tile, as the game stores it: BC1 bent normals and albedo, half float heights.</summary>
    internal sealed record Ground(byte[] Bent, byte[] Albedo, byte[] Height);

    /// <summary>
    /// A volume: where each column starts, in metres (floats), then how open each texel is to its east, west, north and
    /// south, and up and down (RGBA8, <see cref="VolumeLayers"/> layers), and how far the nearest thing is each way.
    /// </summary>
    internal sealed record Volume(byte[] Base, byte[] Sides, byte[] Ends, byte[] Reach);

    // Guarma's tiles, which take the place of the sea's there: the viewer shows the island with the rest.
    private static bool Guarma(int column, int row) => column is >= 14 and < 20 && row >= 16;

    private static readonly HashSet<int> Fixed = [631, 1548, 1794];

    /// <summary>A ground tile; null where the game has none.</summary>
    internal Ground? ReadTile(int column, int row)
    {
        int tile = column + row * Tiles;
        return (Guarma(column, row) ? ReadGround($"ambientmapdata-guarma-{tile}") : null) ?? ReadGround($"ambientmapdata-{tile}");
    }

    private Ground? ReadGround(string name) =>
        read(name) is { } textures && Bytes(textures, "bent_normals", TileTexels * TileTexels / 2) is { } bent
            && Bytes(textures, "albedo", TileTexels * TileTexels / 2) is { } albedo && Bytes(textures, "height", TileTexels * TileTexels * 2) is { } height
            ? new Ground(bent, albedo, height) : null;

    /// <summary>The whole world's ground, its heights four half floats a texel; null without the game's maps.</summary>
    internal Ground? ReadWorld()
    {
        byte[]? One(string map, int bytes) =>
            read($"ambientmap_{map}_gfb") is { Count: > 0 } textures ? Bytes(textures, textures.Keys.First(), bytes) : null;
        return One("bent_normals", TileTexels * TileTexels / 2) is { } bent && One("albedo", TileTexels * TileTexels / 2) is { } albedo
            && One("height", TileTexels * TileTexels * 8) is { } height ? new Ground(bent, albedo, height) : null;
    }

    /// <summary>An ambient volume; null where the game has none.</summary>
    internal Volume? ReadVolume(int column, int row)
    {
        int tile = column + row * Volumes;
        const int Layers = VolumeTexels * VolumeTexels * VolumeLayers * 4;
        return read($"amvg-{tile}{(Fixed.Contains(tile) ? "-fix" : "")}") is { } textures
            && Bytes(textures, "heightmap", VolumeTexels * VolumeTexels * 4) is { } start && Bytes(textures, "texture0", Layers) is { } sides
            && Bytes(textures, "texture1", Layers) is { } ends && Bytes(textures, "bouncemap", ReachTexels * ReachTexels * 4) is { } reach
            ? new Volume(start, sides, ends, reach) : null;
    }

    // A texture's first level, of the size it should be.
    private static byte[]? Bytes(TextureData textures, string name, int bytes) =>
        textures.TryGetValue(name, out ReadOnlyMemory<byte> data) && data.Length >= bytes ? data[..bytes].ToArray() : null;
}
