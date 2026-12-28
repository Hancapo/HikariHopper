using System.Numerics;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Games.Rdr2.Rendering;

// Red Dead Redemption 2's colour grading: before the exposure, the gradient filter down the screen (Rdr2/grade.hlsl's
// rdr2_gradient); after the tone map (rdr2_display), in the display's sRGB, the scotopic shift towards the timecycle's
// night colour where the scene is dark, then its levels table and its weather's (Rdr2Grading.cs), each baked as the game
// bakes it when its values change. Drawn with only while an RDR2 world's sky is shown (rdr2/tonemap).
internal sealed partial class Rdr2Lighting
{
    // The grading's constants (Rdr2/grade.hlsl's Rdr2Grade): the scotopic colour and its intensity; the scotopic
    // weight's scale and bias; the gradient filter's top, middle, bottom and extra (Rdr2Gradient); a pixel's own exposure's
    // curve, then its amount, tweak, and least and most luminance, then its least and most stops.
    internal const int Rdr2GradeBytes = 144;

    private Buffer? rdr2GradeBuffer;
    private HikariHopper.Gpu.Texture? rdr2LevelsTable, rdr2WeatherTable;
    private TextureView? rdr2LevelsView, rdr2WeatherView;
    // What the tables were last baked from, so they're baked again only when it changes.
    private (Vector4 Correct, Vector4 Shift, float Desaturation)? rdr2LevelsBaked;
    private (Rdr2Grading Grading, float[] Weights)? rdr2WeatherBaked;
    // The grading of a sky without the game's weather tables: the identity, the same one every frame.
    private static readonly Rdr2Grading NoRdr2WeatherTables = Rdr2Grading.Of(new float[]?[9]);

    private void CreateRdr2Grading()
    {
        rdr2GradeBuffer = device.CreateBuffer(new BufferDescriptor { Size = Rdr2GradeBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        HikariHopper.Gpu.Texture Table() => device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(Rdr2Grading.Width, Rdr2Grading.Height, 1),
            Format = TextureFormat.RGBA16Float,
            MipLevelCount = 1,
            SampleCount = 1,
        })!;
        rdr2LevelsTable = Table();
        rdr2WeatherTable = Table();
        rdr2LevelsView = rdr2LevelsTable.CreateView();
        rdr2WeatherView = rdr2WeatherTable.CreateView();
        float[] identity = Rdr2Grading.Levels(Vector4.One, Vector4.One, 1);
        WriteRdr2Table(rdr2LevelsTable, identity);
        WriteRdr2Table(rdr2WeatherTable, identity);
    }

    private void WriteRdr2Table(HikariHopper.Gpu.Texture table, float[] texels)
    {
        var halves = new Half[texels.Length];
        for (int i = 0; i < texels.Length; i++)
            halves[i] = (Half)texels[i];
        queue.WriteTexture(new TexelCopyTextureInfo { Texture = table },
            System.Runtime.InteropServices.MemoryMarshal.AsBytes((ReadOnlySpan<Half>)halves),
            new TexelCopyBufferLayout { BytesPerRow = Rdr2Grading.Width * 8, RowsPerImage = Rdr2Grading.Height },
            new Extent3D(Rdr2Grading.Width, Rdr2Grading.Height, 1));
    }

    // The grading for this frame, with an RDR2 world's sky, its tables baked again where they've changed.
    internal override void WriteToneMap()
    {
        if (renderer.ShownPasses is not Rdr2WorldPasses passes)
            return;
        Rdr2GradeValues grade = passes.Sky.GradeAt(renderer.Hours);
        var levels = (grade.Correct, grade.Shift, grade.Desaturation);
        if (rdr2LevelsBaked != levels)
        {
            WriteRdr2Table(rdr2LevelsTable!, Rdr2Grading.Levels(grade.Correct, grade.Shift, grade.Desaturation));
            rdr2LevelsBaked = levels;
        }
        Rdr2Grading tables = passes.Sky.Grading ?? NoRdr2WeatherTables;
        if (rdr2WeatherBaked is not { } baked || !ReferenceEquals(baked.Grading, tables) || !baked.Weights.AsSpan().SequenceEqual(grade.WeatherWeights))
        {
            WriteRdr2Table(rdr2WeatherTable!, tables.Weather(grade.WeatherWeights));
            rdr2WeatherBaked = (tables, grade.WeatherWeights);
        }
        Rdr2Gradient gradient = grade.Gradient;
        Rdr2Exposure exposure = passes.Exposure;
        queue.WriteBuffer(rdr2GradeBuffer!, 0, (ReadOnlySpan<Vector4>)[grade.Scotopic,
            new Vector4(grade.ScotopicWeight, 0, 0), gradient.Top, gradient.Middle, gradient.Bottom, new Vector4(gradient.Extra, 0, 0),
            exposure.LocalCurve, new Vector4(exposure.LocalAmount, exposure.Tweak + renderer.Exposure, exposure.AbsoluteMin, exposure.AbsoluteMax),
            new Vector4(exposure.Min, exposure.Max, 0, 0)]);
    }
}
