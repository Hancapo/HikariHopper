using System.Numerics;
using System.Runtime.CompilerServices;

namespace HikariHopper.Rendering.World;

// Large batches stay for as long as the cut covers them. Avoid copying all their placements during a collection.
internal static class WorldPlacements
{
    internal static T[] Allocate<T>(int count) where T : unmanaged =>
        GC.AllocateArray<T>(count, pinned: (long)count * Unsafe.SizeOf<T>() >= 8192);
}

/// <summary>
/// An asset's placements as World/world_instances.hlsl reads them, each its world matrix (from the asset's own vertices) and its
/// inverse transpose, a row each (first written for RedFury's world prototype). The renderer keeps each covered node's rows
/// where they are, and writes to the GPU only the rows it set.
/// </summary>
internal sealed class WorldInstanceBuffer
{
    internal Matrix4x4[] Matrices { get; private set; } = [];

    /// <summary>The rows in use, gaps included.</summary>
    internal int Count { get; private set; }

    // A single placement for most models, thousands at a time for a grass batch.
    internal void Reserve(int rows)
    {
        int length = checked(rows * 2);
        if (length <= Matrices.Length)
            return;
        Matrix4x4[] grown = WorldPlacements.Allocate<Matrix4x4>(Math.Max(length, Matrices.Length * 2));
        Matrices.CopyTo(grown, 0);
        Matrices = grown;
    }

    internal void Set(int row, in Matrix4x4 world, in Matrix4x4 normal)
    {
        int offset = row * 2;
        Matrices[offset] = world;
        Matrices[offset + 1] = normal;
        Count = Math.Max(Count, row + 1);
    }

    /// <summary>The rows from <paramref name="rows"/> on are no longer kept.</summary>
    internal void Truncate(int rows) => Count = Math.Min(Count, rows);
}

/// <summary>
/// The indexes of an asset's placements in view (RedFury's WorldInstanceIndices, copied): what moves each frame, four
/// bytes a placement. The count says which are live; old tails are reused.
/// </summary>
internal sealed class WorldInstanceIndices
{
    internal uint[] Values { get; private set; } = [];
    internal int Count { get; private set; }
    internal bool Changed { get; private set; }

    // How many of the values the GPU's range holds as they are here. Past them it holds what the range held before it
    // was this list's, another asset's indexes once that one was let go, so a value there is written even when the
    // same as here.
    private int written;

    internal void Reserve(int count)
    {
        if (count <= Values.Length)
            return;
        uint[] values = Values;
        Array.Resize(ref values, count);
        Values = values;
    }

    internal void Begin()
    {
        Count = 0;
        Changed = false;
    }

    internal void Add(uint source)
    {
        if (Count == Values.Length)
            Reserve(Math.Max(16, checked(Count * 2)));
        if (Count >= written || Values[Count] != source)
        {
            Values[Count] = source;
            Changed = true;
        }
        Count++;
    }

    internal void Add(ReadOnlySpan<uint> sources)
    {
        int count = checked(Count + sources.Length);
        if (count > Values.Length)
            Reserve(Math.Max(16, Math.Max(count, Values.Length * 2)));
        Span<uint> to = Values.AsSpan(Count, sources.Length);
        if (count > written && sources.Length > 0 || !sources.SequenceEqual(to))
        {
            sources.CopyTo(to);
            Changed = true;
        }
        Count = count;
    }

    /// <summary>The values up to the count are on the GPU now.</summary>
    internal void Written() => written = Math.Max(written, Count);

    /// <summary>The GPU's range is a new one: none of the values are on it.</summary>
    internal void Unwritten() => written = 0;
}
