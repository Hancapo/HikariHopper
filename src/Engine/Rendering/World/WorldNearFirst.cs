using System.Numerics;
using System.Runtime.InteropServices;

namespace HikariHopper.Rendering.World;

/// <summary>
/// Puts what's in view roughly nearest first, by bands of distance, so what's near is drawn before what's behind it, whose
/// pixels are then not worked out for nothing. The assets are listed, and each one's placements drawn, in this order.
/// </summary>
internal sealed class WorldNearFirst
{
    // Eight for each doubling of the distance, from a metre to past the farthest anything is drawn.
    private const int Bands = 128;

    private readonly int[] starts = new int[Bands + 1];
    private ushort[] bands = [];
    private int[] ordered = [];

    /// <summary>Orders the entries by how far they are from the camera.</summary>
    internal void Order(WorldCullSet set, List<int> entries, Vector3 eye)
    {
        int count = entries.Count;
        if (count < 2)
            return;
        if (bands.Length < count)
        {
            bands = new ushort[Math.Max(count, bands.Length * 2)];
            ordered = new int[bands.Length];
        }
        Span<int> given = CollectionsMarshal.AsSpan(entries);
        Array.Clear(starts);
        for (int i = 0; i < given.Length; i++)
        {
            int entry = given[i];
            float x = set.X[entry] - eye.X, y = set.Y[entry] - eye.Y, z = set.Z[entry] - eye.Z;
            int band = Math.Clamp(BandOf(x * x + y * y + z * z) - Lowest, 0, Bands - 1);
            bands[i] = (ushort)band;
            starts[band + 1]++;
        }
        for (int b = 0; b < Bands; b++)
            starts[b + 1] += starts[b];
        for (int i = 0; i < given.Length; i++)
            ordered[starts[bands[i]]++] = given[i];
        ordered.AsSpan(0, count).CopyTo(given);
    }

    // A float's bits grow with it: the square's exponent and the first two bits after it are its band.
    private static int BandOf(float square) => (int)(BitConverter.SingleToUInt32Bits(square) >> 21);

    // Nearer than a metre is all one band.
    private static readonly int Lowest = BandOf(1);
}
