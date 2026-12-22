using System.Numerics;
using System.Runtime.InteropServices;
using DogsFury.Worlds;
using HikariHopper.Textures;

namespace HikariHopper.Games.WatchDogs;

/// <summary>The city's terrain palette is shared. Each streamed sector owns its three atlases.</summary>
internal sealed class WatchDogsTerrain(WatchDogsFiles files)
{
    private const string Root = @"worlds\windy_city\generated\";
    private readonly Lazy<Layer[]> palette = new(() => ReadLayers(files));
    private sealed record Layer(TerrainLayer Definition, DictionaryTexture? Texture, DictionaryTexture? Normal);

    private static Layer[] ReadLayers(WatchDogsFiles files)
    {
        if (files.Read(Root + "windy_city.game.xml") is not { } data)
            return [];
        try
        {
            var shaders = new WatchDogsShaderFiles(files.Read);
            var textures = new Dictionary<string, DictionaryTexture?>(StringComparer.OrdinalIgnoreCase);
            DictionaryTexture? Load(string? path)
            {
                if (string.IsNullOrEmpty(path))
                    return null;
                if (!textures.TryGetValue(path, out var texture))
                    textures[path] = texture = shaders.WithHighMip(path);
                return texture;
            }
            return TerrainLayer.ReadPalette(data).Select(layer => new Layer(layer, Load(layer.Texture), Load(layer.NormalMap))).ToArray();
        }
        catch (InvalidDataException)
        {
            return [];
        }
    }

    public WatchDogsSurface[] Surfaces(int cell, WatchDogsShaderFiles shaders, bool detailed)
    {
        string atlas = Root + $@"sdat\atlas{cell}";
        string path = atlas + "_diffuse.xbt";
        var diffuse = shaders.WithHighMip(path);
        var fallback = WatchDogsSurface.PlainSurface(path, diffuse, diffuse is null ? [path] : []);
        var result = new WatchDogsSurface[TerrainSector.PatchCount];
        Array.Fill(result, fallback);
        if (!detailed || diffuse is null || files.Read(Root + $@"sdat\sd{cell}.sdat") is not { } data
            || shaders.Texture(atlas + "_color.xbt")?.Texture is not { } colour)
            return result;
        TerrainPaint?[] patches;
        try { patches = TerrainPaint.ReadSector(data); }
        catch (InvalidDataException) { return result; }
        var mask = shaders.WithHighMip(atlas + "_mask.xbt");
        var layers = palette.Value;
        for (int i = 0; i < patches.Length; i++)
        {
            if (patches[i] is not { Layers.Length: > 0 } patch || (mask is null && patch.Layers.Length > 1)
                || patch.Layers.Any(id => id >= layers.Length || layers[id].Texture is null))
                continue;
            var material = new WatchDogsMaterial("terrain");
            var values = MemoryMarshal.Cast<byte, Vector4>(material.Uniforms.AsSpan());
            values[0] = new Vector4(patch.ColourMinimum, patch.Layers.Length);
            values[1] = new Vector4(patch.ColourRange, 0);
            material.Textures[0] = diffuse;
            material.Textures[1] = colour;
            material.Textures[2] = mask;
            material.Srgb[0] = material.Srgb[1] = true;
            for (int k = 0; k < patch.Layers.Length; k++)
            {
                var layer = layers[patch.Layers[k]];
                values[2 + k] = new Vector4(layer.Definition.Tiling / 64, layer.Definition.Projection, 0);
                material.Textures[3 + k] = layer.Texture;
                material.Srgb[3 + k] = true;
                if (layer.Normal is not null && layer.Definition.NormalTiling != Vector2.Zero)
                {
                    values[6 + k] = new Vector4(layer.Definition.NormalTiling / 64, layer.Definition.Projection, 1);
                    material.Textures[7 + k] = layer.Normal;
                }
            }
            result[i] = WatchDogsSurface.Shaded(material);
        }
        return result;
    }
}
