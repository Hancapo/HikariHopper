using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Witfury.Textures;

namespace HikariHopper.Games.Witness;

/// <summary>A light probe of the island's: where it is, and its cube's asset.</summary>
internal readonly record struct WitnessProbe(Vector3 Position, string Texture);

/// <summary>
/// The light probe nearest the camera, which bends the light baked onto what's near it towards its bumps and shines on
/// it. The game blends up to four; here one at a time shows, faded out before another comes in.
/// </summary>
internal sealed class WitnessProbes(ViewportRenderer renderer, WitnessFiles files, IReadOnlyList<WitnessProbe> probes) : IDisposable
{
    private const float Reach = 16, Rate = 10, Kept = 12;

    private sealed record Cube(Texture Texture, TextureView View, Vector3 Mean);

    // Those read, by their number, oldest first; null for one that can't be.
    private readonly List<(int Probe, Cube? Cube)> read = [];
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private (int Probe, Task<TextureAsset?> Task)? reading;
    private int shown = -1;
    private Cube? cube;
    private float amount;

    internal TextureView? View => cube?.View;

    /// <summary>One over its mean by how much of it shows, then how much of it does.</summary>
    internal Vector4 Values => cube is null ? default : new(amount / Vector3.Max(cube.Mean, new Vector3(.001f)).X, amount / MathF.Max(cube.Mean.Y, .001f),
        amount / MathF.Max(cube.Mean.Z, .001f), amount);

    /// <summary>Moves on to the camera's place; true when another cube is to be bound.</summary>
    internal bool Update(Vector3 eye)
    {
        float elapsed = Math.Clamp((float)clock.Elapsed.TotalSeconds, .001f, .1f);
        clock.Restart();
        int nearest = -1;
        float least = Reach;
        for (int i = 0; i < probes.Count; i++)
        {
            float distance = Math.Max(0, Vector3.Distance(probes[i].Position, eye) - 1);
            if (distance < least)
                (nearest, least) = (i, distance);
        }
        float share = least / Reach, wanted = nearest < 0 ? 0 : Math.Min(1, 1 / MathF.Max(share * share, 1e-6f) - 1);
        if (reading is var (probe, task) && task.IsCompleted)
        {
            read.Add((probe, task.Result is { } asset ? Upload(asset) : null));
            reading = null;
            if (read.Count > Kept)
            {
                int oldest = read.FindIndex(entry => entry.Probe != shown);
                read[oldest].Cube?.Texture.Destroy();
                read.RemoveAt(oldest);
            }
        }
        int at = read.FindIndex(entry => entry.Probe == nearest);
        if (nearest >= 0 && at < 0 && reading is null)
            reading = (nearest, Task.Run(() => Read(probes[nearest].Texture)));
        bool ready = nearest >= 0 && at >= 0 && read[at].Cube is not null, same = nearest == shown;
        amount += ((same && ready ? wanted : 0) - amount) * Math.Min(1, Rate * elapsed);
        if (same || !ready || cube is not null && amount > .02f)
            return false;
        shown = nearest;
        cube = read[at].Cube;
        amount = 0;
        return true;
    }

    private TextureAsset? Read(string name)
    {
        try
        {
            return files.Read(name + ".texture") is { } data ? TextureAsset.Read(data) : null;
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    private Cube? Upload(TextureAsset asset)
    {
        var surface = asset.Surface;
        if (surface.Shape.Dimension != CommonFury.Textures.TextureDimension.Cube || surface.Format != CommonFury.Textures.TextureFormat.R16G16B16A16Float)
            return null;
        Texture texture = renderer.Device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)surface.Width, (uint)surface.Height, 6),
            Format = TextureFormat.RGBA16Float,
            MipLevelCount = (uint)surface.MipCount,
            SampleCount = 1,
        });
        for (int face = 0; face < 6; face++)
            for (int mip = 0; mip < surface.MipCount; mip++)
            {
                var part = surface.GetSubresource(mip).Mip;
                renderer.Queue.WriteTexture(new TexelCopyTextureInfo { Texture = texture, MipLevel = (uint)mip, Origin = new Origin3D(0, 0, (uint)face), Aspect = TextureAspect.All },
                    surface.GetEncodedSlice(mip, 0, face).Span, new TexelCopyBufferLayout { BytesPerRow = (uint)part.RowPitch, RowsPerImage = (uint)part.Height },
                    new Extent3D((uint)part.Width, (uint)part.Height, 1));
            }
        return new Cube(texture, WitnessLighting.Cube(texture), new(asset.Average.X, asset.Average.Y, asset.Average.Z));
    }

    public void Dispose()
    {
        foreach (var (_, one) in read)
            one?.Texture.Destroy();
    }
}
