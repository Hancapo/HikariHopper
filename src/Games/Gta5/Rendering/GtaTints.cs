using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Textures;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// The tints of a model whose shaders have a palette (_tnt): each row of it is one, and each vertex takes its colour from
/// a column. Most palettes have the same colours in every row, and few of their columns are any vertex's.
/// </summary>
internal static class GtaTints
{
    // A map's tint is six bits to the game.
    private const int Most = 64;

    // Two rows whose colours are this near, of 255, are the same tint.
    private const int Alike = 3;

    // Colours this near, their channels' differences together, are shown as one; and how many are, each of so much of the model.
    private const int Near = 60, Shown = 4;
    private const float Least = .04f;

    public static ObjectTints Of(DrawableScene scene)
    {
        // How much of the model takes each column of each palette, its most detailed level when that has any.
        var used = new Dictionary<DictionaryTexture, float[]>(ReferenceEqualityComparer.Instance);
        var primary = new HashSet<DictionaryTexture>(ReferenceEqualityComparer.Instance);
        foreach (SurfacePart part in scene.Parts)
        {
            if (scene.Materials[part.Material] is not SurfaceMaterial { TintPalette: { Width: > 0, Height: > 0 } palette } material)
                continue;
            if (part is { Primary: true, Shown: true })
                primary.Add(palette);
            if (!used.TryGetValue(palette, out float[]? columns))
                used[palette] = columns = new float[palette.Width];
            for (uint i = part.FirstIndex; i + 2 < part.FirstIndex + part.IndexCount; i += 3)
            {
                SurfaceVertex a = Corner(i), b = Corner(i + 1), c = Corner(i + 2);
                float third = Vector3.Cross(b.Position - a.Position, c.Position - a.Position).Length() / 6;
                foreach (SurfaceVertex corner in (ReadOnlySpan<SurfaceVertex>)[a, b, c])
                {
                    // The vertex colour's blue, the second's for the trees (tint_column).
                    uint blue = (material.Tree != TreeProgram.None ? corner.Colour1 : corner.Colour0) >> 16 & 255;
                    // One of no size is still drawn in its colour, if it's drawn at all.
                    columns[Math.Min((int)(blue / 255f * palette.Width), palette.Width - 1)] += MathF.Max(third, 1e-9f);
                }
            }

            SurfaceVertex Corner(uint index) => scene.Vertices[part.BaseVertex + (int)scene.Indices[index]];
        }
        if (used.Count == 0)
            return ObjectTints.None;
        Palette[] palettes = [.. used.Select(entry => new Palette(entry.Key.Decode().Pixels.ToArray(), entry.Key.Width, entry.Key.Height,
            [.. entry.Value.Select((area, column) => (Column: column, Area: area)).Where(taken => taken.Area > 0)], primary.Count == 0 || primary.Contains(entry.Key)))];

        var choices = new List<ObjectTint>();
        var looks = new List<int>();
        for (int row = 0; row < Math.Min(palettes.Max(palette => palette.Rows), Most); row++)
        {
            // Past the end of one is its last.
            if (palettes.Any(palette => palette.IsPastEnd(row)))
            {
                looks.Add(-1);
                continue;
            }
            int like = choices.FindIndex(choice => palettes.All(palette => palette.Alike(row, (int)choice.Value)));
            if (like < 0)
            {
                like = choices.Count;
                choices.Add(new ObjectTint((uint)row, Bands(palettes, row)));
            }
            looks.Add(like);
        }
        return new ObjectTints(choices, looks);
    }

    // The colours of a row that show, those nearly the same as one.
    private static IReadOnlyList<(uint, float)> Bands(Palette[] palettes, int row)
    {
        var bands = new List<(uint Colour, float Area)>();
        foreach (var (colour, area) in palettes.Where(palette => palette.Primary).SelectMany(palette => palette.Used.Select(taken => (Colour: palette.ColourAt(row, taken.Column) >> 8, taken.Area))).OrderByDescending(taken => taken.Area))
        {
            int near = bands.FindIndex(band => Enumerable.Range(0, 3).Sum(channel => Math.Abs((int)(band.Colour >> channel * 8 & 255) - (int)(colour >> channel * 8 & 255))) < Near);
            if (near < 0)
                bands.Add((colour, area));
            else
                bands[near] = bands[near] with { Area = bands[near].Area + area };
        }
        float whole = bands.Sum(band => band.Area);
        return [.. bands.Select(band => (band.Colour, Share: band.Area / whole)).OrderByDescending(band => band.Share).Where((band, i) => i == 0 || i < Shown && band.Share >= Least)];
    }

    private sealed record Palette(byte[] Pixels, int Width, int Rows, (int Column, float Area)[] Used, bool Primary)
    {
        // As 0xRRGGBBAA.
        public uint ColourAt(int row, int column)
        {
            int at = (Math.Min(row, Rows - 1) * Width + column) * 4;
            return (uint)(Pixels[at] << 24 | Pixels[at + 1] << 16 | Pixels[at + 2] << 8 | Pixels[at + 3]);
        }

        // Rows past those with tints begin with a colour that says so.
        public bool IsPastEnd(int row) => row < Rows && Enumerable.Range(0, row + 1).Any(each => ColourAt(each, 0) == 0xFF7FFFFF);

        public bool Alike(int row, int other) => Used.All(taken =>
        {
            (uint one, uint two) = (ColourAt(row, taken.Column), ColourAt(other, taken.Column));
            for (int shift = 0; shift < 32; shift += 8)
                if (Math.Abs((int)(one >> shift & 255) - (int)(two >> shift & 255)) > GtaTints.Alike)
                    return false;
            return true;
        });
    }
}
