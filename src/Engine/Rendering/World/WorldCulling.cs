using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using HikariHopper.Core;

namespace HikariHopper.Rendering.World;

/// <summary>
/// The world's covered placements flattened for culling, rebuilt only when the coverage changes (RedFury's, copied).
/// A covered node's placements don't move: they're prepared once, into a block of their own, and an update copies the
/// blocks' spheres and reaches into storage that's reused. Their matrices stay in the blocks, where the renderer reads
/// them only for the assets whose placements changed. A placement moved in the session (<see cref="Moves"/>) is prepared
/// where it was moved to, and <see cref="Move"/> prepares its node again when it moves while covered.
/// </summary>
internal sealed class WorldCullSet
{
    private WorldLodNode[] nodes = [];
    private int nodeCount;
    internal ReadOnlySpan<WorldLodNode> Nodes => nodes.AsSpan(0, nodeCount);

    // Per node: its first entry and how many (a node without instances is one entry), and its prepared block.
    internal int[] First = [], Count = [];
    internal WorldRenderPass[] Passes = [];
    internal PreparedNode[] Blocks = [];

    // Per node: the sphere it's culled by as a whole, its record's, or for a node with a placement moved, one around
    // where its placements now are.
    internal Vector3[] Center = [];
    internal float[] Radius = [];

    /// <summary>
    /// Where the session moved a placement (its node, which of its instances, -1 for none, and its map's transform), or
    /// null where it didn't. The renderer's, asked as nodes are prepared; none while nothing is moved.
    /// </summary>
    internal Func<WorldLodNode, int, Matrix4x4, Matrix4x4?>? Moves { get; set; }

    // Per entry, as arrays for SIMD: its bounding sphere and its squared draw reach (the node's distance and radius).
    internal float[] X = [], Y = [], Z = [], R = [], Reach2 = [];
    internal int[] Node = [];

    // Per entry: which of its node's instances it is; -1 for a node without instances.
    internal int[] Instance = [];

    /// <summary>The ambient scales, natural and artificial, of a placement inside an interior; null outside (its game's world knows them).</summary>
    internal Func<WorldLodNode, Vector2?>? Ambient { get; set; }

    /// <summary>A placement's ambient scales, natural and artificial; whole where there's none (its game's world knows them).</summary>
    internal Func<WorldLodNode, Vector2>? AmbientScale { get; set; }

    /// <summary>The look of a placement that has another than its node's; none for the rest.</summary>
    internal Func<WorldLodNode, ObjectLook?>? Look { get; set; }

    // The coverage's nodes with no block yet, by index, at each update.
    private readonly List<int> missing = [];

    // Only the current coverage keeps its prepared placements; the arrays keep their largest size.
    private Dictionary<WorldLodNode, PreparedNode> prepared = new(ReferenceEqualityComparer.Instance);
    private Dictionary<WorldLodNode, PreparedNode> nextPrepared = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// A node's placements, prepared once: each one's world matrix and its inverse transpose (as World/world_instances.hlsl reads
    /// them), its sphere, its squared reach and which instance it is, a field to an array.
    /// </summary>
    internal sealed class PreparedNode
    {
        internal readonly Matrix4x4[] World, Normal;
        internal readonly float[] X, Y, Z, R, Reach2;
        internal readonly int[] Index;
        internal int Count;

        // How many of its placements are mirrored: an asset with any is drawn without culling either face.
        internal int Reflected;

        internal PreparedNode(WorldLodNode node, Vector2? room = null, Vector2? scale = null,
            Func<WorldLodNode, int, Matrix4x4, Matrix4x4?>? moves = null, uint? tint = null)
        {
            int capacity = node.Instances.Count == 0 ? (node.Grass is null ? 1 : 0) : node.Instances.Count;
            World = WorldPlacements.Allocate<Matrix4x4>(capacity);
            Normal = WorldPlacements.Allocate<Matrix4x4>(capacity);
            X = new float[capacity];
            Y = new float[capacity];
            Z = new float[capacity];
            R = new float[capacity];
            Reach2 = new float[capacity];
            Index = new int[capacity];
            if (node.Instances.Count == 0)
            {
                if (node.Grass is null)
                {
                    (Matrix4x4 transform, Vector3 center, float radius) = Moved(node.Transform, node.Center, node.Radius, node, -1, moves);
                    Add(transform, center, radius, float.PositiveInfinity, null, tint ?? node.TintValue, -1, room, scale, node.MorphWeights?[0]);
                }
            }
            else
                for (int i = 0; i < node.Instances.Count; i++)
                {
                    WorldInstance instance = node.Instances[i];
                    (Matrix4x4 transform, Vector3 center, float radius) = Moved(instance.Transform, instance.Center, instance.Radius, node, i, moves);
                    // No farther than where a plant has shrunk away.
                    float reach = MathF.Min(node.Distance, instance.Grass?.FadeEnd ?? node.Distance) + radius;
                    Add(transform, center, radius, reach * reach, instance.Grass, 0, i, scale: scale, morph: node.MorphWeights?[i]);
                }
        }

        // A placement where the session moved it, its sphere carried along: its centre taken back into the model's
        // space and out again by the new transform, its radius grown or shrunk with its scale.
        private static (Matrix4x4 Transform, Vector3 Center, float Radius) Moved(Matrix4x4 transform, Vector3 center, float radius,
            WorldLodNode node, int instance, Func<WorldLodNode, int, Matrix4x4, Matrix4x4?>? moves)
        {
            if (moves?.Invoke(node, instance, transform) is not { } moved || !Matrix4x4.Invert(transform, out Matrix4x4 inverse))
                return (transform, center, radius);
            static float Largest(Matrix4x4 m) => MathF.Sqrt(MathF.Max(MathF.Max(
                new Vector3(m.M11, m.M12, m.M13).LengthSquared(), new Vector3(m.M21, m.M22, m.M23).LengthSquared()),
                new Vector3(m.M31, m.M32, m.M33).LengthSquared()));
            float was = Largest(transform);
            return (moved, Vector3.Transform(Vector3.Transform(center, inverse), moved), was > 0 ? radius * Largest(moved) / was : radius);
        }

        private void Add(Matrix4x4 transform, Vector3 center, float radius, float reach2, WorldGrassAttributes? grass, uint tint, int index,
            Vector2? room = null, Vector2? scale = null, Vector2? morph = null)
        {
            // Degenerate or non-invertible transforms were never drawn.
            if (transform == default || !Matrix4x4.Invert(transform, out Matrix4x4 inverse))
                return;
            Matrix4x4 normal = Matrix4x4.Transpose(inverse);
            if (grass is { } attributes)
            {
                // A plant's colour, its fade and its occlusion, in lanes the normals never read (their input w is 0).
                normal.M14 = attributes.Color.X;
                normal.M24 = attributes.Color.Y;
                normal.M34 = attributes.Color.Z;
                normal.M41 = attributes.FadeStart;
                normal.M42 = attributes.FadeEnd;
                normal.M43 = 1;
                normal.M44 = attributes.AmbientOcclusion;
            }
            // An affine inverse transpose leaves M41 to M43 at zero, which the normals never read: an ordinary
            // placement's tint palette row rides there (0 keeps the material's), and its ambient scales
            // (World/world_instances.hlsl's instance_ambient_scales) as what they take away, so nought is whole; with minus
            // one in M43, which no plant's marker is, for one in an interior (instance_room). M14 to M34 (the inverse's translation, which the normals don't read
            // either) carry its level of detail fade, none until the renderer sets one.
            else
            {
                normal.M14 = normal.M24 = normal.M34 = 0;
                normal.M41 = tint;
                // A morph uses the ambient lanes. Mark it in n2.w so ordinary meshes keep UV2 for textures.
                if (morph is { } weights)
                {
                    normal.M34 = -1;
                    normal.M42 = weights.X;
                    normal.M44 = weights.Y;
                }
                else if ((room ?? scale) is { } scales)
                {
                    normal.M42 = 1 - scales.X;
                    normal.M44 = 1 - scales.Y;
                }
                if (room is not null)
                    normal.M43 = -1;
            }
            if (transform.GetDeterminant() < 0)
                Reflected++;
            World[Count] = transform;
            Normal[Count] = normal;
            X[Count] = center.X;
            Y[Count] = center.Y;
            Z[Count] = center.Z;
            R[Count] = radius;
            Reach2[Count] = reach2;
            Index[Count] = index;
            Count++;
        }
    }

    internal WorldCullSet()
    {
    }

    internal WorldCullSet(IReadOnlyList<WorldLodNode> coverage) => Update(coverage);

    /// <summary>An entry's world matrix (an even <paramref name="pair"/>) or its inverse transpose (odd), from its block.</summary>
    internal Matrix4x4 Pair(int pair)
    {
        int entry = pair / 2, node = Node[entry];
        PreparedNode block = Blocks[node];
        return pair % 2 == 0 ? block.World[entry - First[node]] : block.Normal[entry - First[node]];
    }

    internal void Update(IReadOnlyList<WorldLodNode> coverage)
    {
        if (nodes.Length < coverage.Count)
        {
            int size = Math.Max(coverage.Count, checked(nodes.Length + nodes.Length / 2));
            nodes = new WorldLodNode[size];
            First = new int[size];
            Count = new int[size];
            Passes = new WorldRenderPass[size];
            Blocks = new PreparedNode[size];
            Center = new Vector3[size];
            Radius = new float[size];
        }
        else if (coverage.Count < nodeCount)
        {
            // Don't keep departed placements or their prepared matrices alive in the unused tail.
            Array.Clear(nodes, coverage.Count, nodeCount - coverage.Count);
            Array.Clear(Blocks, coverage.Count, nodeCount - coverage.Count);
        }
        nodeCount = coverage.Count;
        int capacity = 0;
        foreach (WorldLodNode node in coverage)
            capacity = checked(capacity + Math.Max(1, node.Instances.Count));
        if (capacity > X.Length)
        {
            capacity = Math.Max(capacity, checked(X.Length + X.Length / 2));
            // Every live slot is filled below, so growing needn't copy the cut before.
            X = new float[capacity];
            Y = new float[capacity];
            Z = new float[capacity];
            R = new float[capacity];
            Reach2 = new float[capacity];
            Node = new int[capacity];
            Instance = new int[capacity];
        }
        // Each node's block, kept from the coverage before or prepared now: those prepared now across cores, as a grass
        // batch's thousands of placements each have a matrix inverted (a new coverage took up to 16 ms of a frame).
        missing.Clear();
        for (int n = 0; n < Nodes.Length; n++)
        {
            WorldLodNode node = coverage[n];
            nodes[n] = node;
            Passes[n] = PassesOf(node, Look?.Invoke(node));
            if (prepared.TryGetValue(node, out PreparedNode? block) || nextPrepared.TryGetValue(node, out block))
                nextPrepared[node] = Blocks[n] = block;
            else
                missing.Add(n);
        }
        if (missing.Count > 0)
        {
            Func<WorldLodNode, Vector2?>? ambient = Ambient;
            Func<WorldLodNode, Vector2>? scale = AmbientScale;
            Func<WorldLodNode, int, Matrix4x4, Matrix4x4?>? moves = Moves;
            Func<WorldLodNode, ObjectLook?>? look = Look;
            QuietWait.For(missing.Count, i =>
            {
                WorldLodNode node = coverage[missing[i]];
                Blocks[missing[i]] = new PreparedNode(node, ambient?.Invoke(node), scale?.Invoke(node), moves, look?.Invoke(node)?.Tint);
            });
            foreach (int n in missing)
                nextPrepared[coverage[n]] = Blocks[n];
        }
        int entry = 0;
        for (int n = 0; n < Nodes.Length; n++)
        {
            First[n] = entry;
            Count[n] = Blocks[n].Count;
            entry += Count[n];
            (Center[n], Radius[n]) = Sphere(Nodes[n], Blocks[n]);
        }
        // Then their entries, a run of nodes to a core.
        int runs = Math.Min(Environment.ProcessorCount * 2, Math.Max(1, entry / 16384));
        QuietWait.For(runs, run =>
        {
            for (int n = (int)((long)Nodes.Length * run / runs), end = (int)((long)Nodes.Length * (run + 1) / runs); n < end; n++)
            {
                PreparedNode block = Blocks[n];
                int first = First[n], count = Count[n];
                Array.Copy(block.X, 0, X, first, count);
                Array.Copy(block.Y, 0, Y, first, count);
                Array.Copy(block.Z, 0, Z, first, count);
                Array.Copy(block.R, 0, R, first, count);
                Array.Copy(block.Reach2, 0, Reach2, first, count);
                Array.Copy(block.Index, 0, Instance, first, count);
                Node.AsSpan(first, count).Fill(n);
            }
        });
        (prepared, nextPrepared) = (nextPrepared, prepared);
        // The nodes no longer covered, and their prepared arrays, go now.
        nextPrepared.Clear();
    }

    private static WorldRenderPass PassesOf(WorldLodNode node, ObjectLook? look) => WorldVisibility.Resolve(look?.Flags ?? node.EntityFlags, node.ArchetypeFlags);

    /// <summary>
    /// Prepares a node again after one of its placements moved (<see cref="Moves"/> already says where) or looks otherwise: its block, and
    /// if it's covered, its entries' spheres and its own. The block, or null when it isn't covered.
    /// </summary>
    internal PreparedNode? Move(WorldLodNode node) => Nodes.IndexOf(node) is var n and >= 0 ? Move(n) : null;

    /// <summary>Prepares the covered node at <paramref name="n"/> again (<see cref="Move(WorldLodNode)"/>).</summary>
    internal PreparedNode Move(int n)
    {
        WorldLodNode node = Nodes[n];
        ObjectLook? look = Look?.Invoke(node);
        var block = new PreparedNode(node, Ambient?.Invoke(node), AmbientScale?.Invoke(node), Moves, look?.Tint);
        prepared[node] = Blocks[n] = block;
        Passes[n] = PassesOf(node, look);
        // The same placements in the same order: only where they are changes.
        int first = First[n], count = Math.Min(Count[n], block.Count);
        Array.Copy(block.X, 0, X, first, count);
        Array.Copy(block.Y, 0, Y, first, count);
        Array.Copy(block.Z, 0, Z, first, count);
        Array.Copy(block.R, 0, R, first, count);
        Array.Copy(block.Reach2, 0, Reach2, first, count);
        (Center[n], Radius[n]) = Sphere(node, block);
        return block;
    }

    // A node's sphere as a whole: its record's, or with a placement moved, its record's grown around each placement's.
    private (Vector3 Center, float Radius) Sphere(WorldLodNode node, PreparedNode block)
    {
        if (Moves is null)
            return (node.Center, node.Radius);
        Vector3 center = node.Center;
        float radius = node.Radius;
        for (int i = 0; i < block.Count; i++)
        {
            var at = new Vector3(block.X[i], block.Y[i], block.Z[i]);
            float reach = Vector3.Distance(center, at) + block.R[i];
            if (reach <= radius)
                continue;
            // The smallest sphere around both.
            float grown = (radius + reach) / 2;
            center += (at - center) * ((grown - radius) / Math.Max(Vector3.Distance(center, at), 1e-6f));
            radius = grown;
        }
        return (center, radius);
    }
}

/// <summary>Sphere culling of placements, eight at a time (RedFury's, copied).</summary>
internal static class WorldCulling
{
    /// <summary>
    /// Adds the entries of [first, first + count) inside the camera's frustum and within their node's draw reach, but for
    /// those <paramref name="hiding"/> has behind what the camera sees.
    /// </summary>
    internal static void Camera(WorldCullSet set, int first, int count, Vector3 eye, in CameraFrustum frustum, List<int> output, WorldOcclusion? hiding = null)
    {
        int end = first + count;
        while (first < end)
        {
            int node = set.Node[first];
            int next = Math.Min(end, set.First[node] + set.Count[node]);
            if ((set.Passes[node] & WorldRenderPass.Main) != 0)
                CameraRange(set, first, next - first, eye, frustum, output, hiding);
            first = next;
        }
    }

    /// <summary>
    /// As the other, for a node's own entries when what they place can reach <paramref name="spread"/> out of their spheres
    /// (a flag, blown to another side than its model has it).
    /// </summary>
    internal static void Camera(WorldCullSet set, int node, float spread, Vector3 eye, in CameraFrustum frustum, List<int> output, WorldOcclusion? hiding = null)
    {
        if ((set.Passes[node] & WorldRenderPass.Main) == 0)
            return;
        for (int i = set.First[node], end = i + set.Count[node]; i < end; i++)
        {
            var center = new Vector3(set.X[i], set.Y[i], set.Z[i]);
            if (Vector3.DistanceSquared(eye, center) <= set.Reach2[i] && frustum.IsVisible(center, set.R[i] + spread) && hiding?.Hides(center, set.R[i] + spread) != true)
                output.Add(i);
        }
    }

    private static void CameraRange(WorldCullSet set, int first, int count, Vector3 eye, in CameraFrustum frustum, List<int> output, WorldOcclusion? hiding)
    {
        int i = first, end = first + count;
        if (Vector256.IsHardwareAccelerated && count >= Vector256<float>.Count)
        {
            var ex = Vector256.Create(eye.X);
            var ey = Vector256.Create(eye.Y);
            var ez = Vector256.Create(eye.Z);
            var fx = Vector256.Create(frustum.Forward.X);
            var fy = Vector256.Create(frustum.Forward.Y);
            var fz = Vector256.Create(frustum.Forward.Z);
            var rx = Vector256.Create(frustum.Right.X);
            var ry = Vector256.Create(frustum.Right.Y);
            var rz = Vector256.Create(frustum.Right.Z);
            var ux = Vector256.Create(frustum.Up.X);
            var uy = Vector256.Create(frustum.Up.Y);
            var uz = Vector256.Create(frustum.Up.Z);
            var horizontal = Vector256.Create(frustum.Horizontal);
            var horizontalRadius = Vector256.Create(frustum.HorizontalRadius);
            var vertical = Vector256.Create(frustum.Vertical);
            var verticalRadius = Vector256.Create(frustum.VerticalRadius);
            var far = Vector256.Create(CameraFrustum.Far);
            for (; i + Vector256<float>.Count <= end; i += Vector256<float>.Count)
            {
                var dx = Load(set.X, i) - ex;
                var dy = Load(set.Y, i) - ey;
                var dz = Load(set.Z, i) - ez;
                var r = Load(set.R, i);
                var z = dx * fx + dy * fy + dz * fz;
                var depth = Vector256.MaxNative(z, Vector256<float>.Zero);
                var mask = Vector256.LessThanOrEqual(dx * dx + dy * dy + dz * dz, Load(set.Reach2, i))
                    & Vector256.GreaterThanOrEqual(z, -r)
                    & Vector256.LessThanOrEqual(z, far + r)
                    & Vector256.LessThanOrEqual(Vector256.Abs(dx * rx + dy * ry + dz * rz), depth * horizontal + r * horizontalRadius)
                    & Vector256.LessThanOrEqual(Vector256.Abs(dx * ux + dy * uy + dz * uz), depth * vertical + r * verticalRadius);
                if (hiding is not null && mask != Vector256<float>.Zero)
                    mask = Vector256.AndNot(mask, hiding.Hides(dx, dy, dz, r, mask));
                Emit(mask.ExtractMostSignificantBits(), i, output);
            }
        }
        for (; i < end; i++)
        {
            var center = new Vector3(set.X[i], set.Y[i], set.Z[i]);
            if (Vector3.DistanceSquared(eye, center) <= set.Reach2[i] && frustum.IsVisible(center, set.R[i]) && hiding?.Hides(center, set.R[i]) != true)
                output.Add(i);
        }
    }

    /// <summary>
    /// A caster narrower than this many of a cascade's texels covers a texel or two of its map at most: skipping it
    /// leaves most small props out of the wide far cascades, where drawing them costs most.
    /// </summary>
    internal const float MinimumCasterTexels = 1;

    /// <summary>
    /// Adds the entries of [first, first + count) that may cast into the cascade, within their node's draw reach and at
    /// least <see cref="MinimumCasterTexels"/> across.
    /// </summary>
    internal static void Cascade(WorldCullSet set, int first, int count, Vector3 eye, in ShadowCascade cascade, List<int> output)
    {
        int end = first + count;
        // Whole authored batches are skipped before their spheres are tested: the flags are each placement's.
        while (first < end)
        {
            int node = set.Node[first];
            int next = Math.Min(end, set.First[node] + set.Count[node]);
            if ((set.Passes[node] & WorldRenderPass.Shadows) != 0)
                CascadeRange(set, first, next - first, eye, cascade, output);
            first = next;
        }
    }

    private static void CascadeRange(WorldCullSet set, int first, int count, Vector3 eye, in ShadowCascade cascade, List<int> output)
    {
        int i = first, end = first + count;
        if (Vector256.IsHardwareAccelerated && count >= Vector256<float>.Count)
        {
            Matrix4x4 m = cascade.View;
            var ex = Vector256.Create(eye.X);
            var ey = Vector256.Create(eye.Y);
            var ez = Vector256.Create(eye.Z);
            var m11 = Vector256.Create(m.M11);
            var m21 = Vector256.Create(m.M21);
            var m31 = Vector256.Create(m.M31);
            var m41 = Vector256.Create(m.M41);
            var m12 = Vector256.Create(m.M12);
            var m22 = Vector256.Create(m.M22);
            var m32 = Vector256.Create(m.M32);
            var m42 = Vector256.Create(m.M42);
            var m13 = Vector256.Create(m.M13);
            var m23 = Vector256.Create(m.M23);
            var m33 = Vector256.Create(m.M33);
            var m43 = Vector256.Create(m.M43);
            var radius = Vector256.Create(cascade.Radius);
            var depthLimit = Vector256.Create(cascade.Depth);
            var minimum = Vector256.Create(cascade.TexelSize * MinimumCasterTexels);
            for (; i + Vector256<float>.Count <= end; i += Vector256<float>.Count)
            {
                // Cascades are in render space (the world less the camera), as ShadowCascade.Intersects has them.
                var dx = Load(set.X, i) - ex;
                var dy = Load(set.Y, i) - ey;
                var dz = Load(set.Z, i) - ez;
                var r = Load(set.R, i);
                var px = dx * m11 + dy * m21 + dz * m31 + m41;
                var py = dx * m12 + dy * m22 + dz * m32 + m42;
                var pz = dx * m13 + dy * m23 + dz * m33 + m43;
                var extent = radius + r;
                var mask = Vector256.LessThanOrEqual(dx * dx + dy * dy + dz * dz, Load(set.Reach2, i))
                    & Vector256.GreaterThanOrEqual(r, minimum)
                    & Vector256.LessThanOrEqual(Vector256.Abs(px), extent)
                    & Vector256.LessThanOrEqual(Vector256.Abs(py), extent)
                    & Vector256.GreaterThanOrEqual(r - pz, Vector256<float>.Zero)
                    & Vector256.LessThanOrEqual(-pz - r, depthLimit);
                Emit(mask.ExtractMostSignificantBits(), i, output);
            }
        }
        for (; i < end; i++)
        {
            var center = new Vector3(set.X[i], set.Y[i], set.Z[i]);
            if (Vector3.DistanceSquared(eye, center) <= set.Reach2[i] && set.R[i] >= cascade.TexelSize * MinimumCasterTexels
                && cascade.Intersects(center - eye, set.R[i]))
                output.Add(i);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Load(float[] values, int index) =>
        Vector256.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)index);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Emit(uint bits, int start, List<int> output)
    {
        while (bits != 0)
        {
            output.Add(start + BitOperations.TrailingZeroCount(bits));
            bits &= bits - 1;
        }
    }
}

/// <summary>
/// A placement's drawable level of detail (RedFury's, copied): the most detailed level it has whose switch distance
/// still reaches the camera; past them all, its least detailed (the entity's own distance culls it).
/// </summary>
internal static class WorldLodSelection
{
    internal static int Level(int mask, ReadOnlySpan<float> reach2, float distance2)
    {
        if ((mask & (mask - 1)) == 0)
            return mask == 0 ? 0 : BitOperations.TrailingZeroCount(mask);
        int last = 0;
        for (int level = 0; level < reach2.Length; level++)
        {
            if ((mask >> level & 1) == 0)
                continue;
            if (distance2 <= reach2[level])
                return level;
            last = level;
        }
        return last;
    }

    /// <summary>
    /// The level a placement casts into the sun's shadow at, as the game picks it for its shadow pass: a model whose
    /// levels don't all cast (a tree whose shadow proxy is only in its most detailed one, say) casts from those that
    /// do. With one such level, that level at any distance; with several, the level its distance asks for, but none more
    /// detailed than the first that casts. Casting the level in view left such a model without a shadow from where its
    /// first level ends to where its entity gives way to the next: a tree's shadow went as the camera came within its
    /// entity's reach and came back at its first level's.
    /// </summary>
    /// <param name="mask">The levels it has, a bit each.</param>
    /// <param name="casters">Those of them whose models the shadow pass draws.</param>
    internal static int ShadowLevel(int mask, int casters, ReadOnlySpan<float> reach2, float distance2)
    {
        int level = Level(mask, reach2, distance2);
        casters &= mask;
        // None cast, or all do: the level in view (nothing is cast of a model with none).
        if (casters == 0 || casters == mask)
            return level;
        int first = BitOperations.TrailingZeroCount(casters);
        return (casters & (casters - 1)) == 0 ? first : Math.Max(level, first);
    }
}

/// <summary>The camera's view as a sphere test (RedFury's, copied): its field of view, out to 30 km.</summary>
internal readonly struct CameraFrustum
{
    private readonly Vector3 position, forward, right, up;
    private readonly float horizontal, horizontalRadius, vertical, verticalRadius;

    internal const float Far = 30000;

    internal Vector3 Forward => forward;
    internal Vector3 Right => right;
    internal Vector3 Up => up;
    internal float Horizontal => horizontal;
    internal float HorizontalRadius => horizontalRadius;
    internal float Vertical => vertical;
    internal float VerticalRadius => verticalRadius;

    internal CameraFrustum(Vector3 position, Vector3 forward, float tanHalf, float aspect)
    {
        this.position = position;
        this.forward = forward;
        right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        up = Vector3.Cross(right, forward);
        vertical = tanHalf;
        verticalRadius = MathF.Sqrt(1 + vertical * vertical);
        horizontal = vertical * Math.Max(1, aspect);
        horizontalRadius = MathF.Sqrt(1 + horizontal * horizontal);
    }

    internal bool IsVisible(Vector3 center, float radius)
    {
        Vector3 delta = center - position;
        float z = Vector3.Dot(delta, forward);
        if (z < -radius || z > Far + radius)
            return false;
        return Math.Abs(Vector3.Dot(delta, right)) <= Math.Max(0, z) * horizontal + radius * horizontalRadius
            && Math.Abs(Vector3.Dot(delta, up)) <= Math.Max(0, z) * vertical + radius * verticalRadius;
    }
}
