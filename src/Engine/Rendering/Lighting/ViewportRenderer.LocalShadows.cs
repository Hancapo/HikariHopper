using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

// The shadows of a world's local lights (LocalLightShadows.cs), of those whose game has them cast any (GTA V's, by their
// flags): each a map or a cube's faces of depths from the light, in the layers of two shared arrays, read by
// Scene/light.hlsl's local_shadow. A light's maps are drawn once and kept until what's in its reach changes, so a
// still world costs nothing; a frame draws only so many, the largest lights in the view first.
internal sealed unsafe partial class ViewportRenderer
{
    // A light's row of light.hlsl's local_shadows: 5 vectors.
    private const int LocalShadowFloats = 20, LocalShadowRowBytes = LocalShadowFloats * 4;

    // Each map's view apart, as a uniform buffer's offsets have to be.
    private const int LocalShadowViewStride = 256;

    // The most a frame that has another after it draws into the maps: draws, past which no other light's are started.
    private const int LocalShadowDraws = 400;

    private readonly LocalShadowMaps localShadows = new();

    // Changes whenever what's covered, uploaded or moved does: the maps' casters are looked for again.
    private long worldCastersRevision;

    // The two arrays, and a layer of each as its pass draws it; none before a light first casts a shadow.
    private Texture? localShadowHigh, localShadowLow, localShadowPlaceholder;
    private TextureView? localShadowHighView, localShadowLowView, localShadowPlaceholderView;
    private TextureView[] localShadowHighLayers = [], localShadowLowLayers = [];
    private Buffer? localShadowRows, localShadowViews, localShadowInstances;
    private BindGroup[] localShadowViewGroups = [];
    private int localShadowInstanceCapacity;

    // Solid casters' depth into the maps (CreateWorldPipelines).
    private RenderPipeline? worldLocalShadow;

    private readonly float[] localShadowData = new float[LocalShadowMaps.Capacity * LocalShadowFloats];
    private readonly byte[] localShadowViewData = new byte[(LocalShadowMaps.HighLayers + LocalShadowMaps.LowLayers) * LocalShadowViewStride];

    // One light's casters, by asset and level; and the frame's maps to draw, their draws and the placements those draw.
    private readonly List<LocalCaster> localCasters = [];
    private readonly List<(TextureView Layer, int First, int Count)> localShadowPasses = [];
    private readonly List<LocalCasterDraw> localCasterDraws = [];
    private readonly List<uint> localCasterRows = [];

    private readonly record struct LocalCaster(WorldGpuAsset Asset, int Level, uint Row, Vector3 Center, float Radius);

    private readonly record struct LocalCasterDraw(WorldGpuAsset Asset, int Level, int First, int Count);

    /// <summary>Whether a placement is an object that can move (<see cref="Core.WorldIndex.IsMovable"/>), as some lights cast shadows of only those, or only the rest.</summary>
    public Func<WorldLodNode, bool>? WorldMovable { get; set; }

    /// <summary>How many of the local lights' shadow maps have been drawn since the view was made.</summary>
    internal long LocalShadowsCast { get; private set; }

    /// <summary>How many of the last frame's local lights had a shadow.</summary>
    internal int LocalShadowCount { get; private set; }

    private static IEnumerable<BindGroupLayoutEntry> LocalShadowLayoutEntries =>
    [
        new BindGroupLayoutEntry
        {
            Binding = 23,
            Visibility = ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = LocalShadowMaps.Capacity * LocalShadowRowBytes },
        },
        .. new uint[] { 24, 25 }.Select(binding => new BindGroupLayoutEntry
        {
            Binding = binding,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Depth, ViewDimension = TextureViewDimension.D2Array },
        }),
    ];

    private IEnumerable<BindGroupEntry> LocalShadowEntries()
    {
        localShadowRows ??= device.CreateBuffer(new BufferDescriptor
        {
            Size = LocalShadowMaps.Capacity * LocalShadowRowBytes,
            Usage = BufferUsage.Storage | BufferUsage.CopyDst,
        });
        if (localShadowHighView is null)
        {
            localShadowPlaceholder ??= LocalShadowArray(1, 1);
            localShadowPlaceholderView ??= LocalShadowArrayView(localShadowPlaceholder, 0, 1, TextureViewDimension.D2Array);
        }
        return
        [
            new BindGroupEntry { Binding = 23, Buffer = localShadowRows, Size = LocalShadowMaps.Capacity * LocalShadowRowBytes },
            new BindGroupEntry { Binding = 24, TextureView = localShadowHighView ?? localShadowPlaceholderView },
            new BindGroupEntry { Binding = 25, TextureView = localShadowLowView ?? localShadowPlaceholderView },
        ];
    }

    private Texture LocalShadowArray(int size, int layers) => device.CreateTexture(new TextureDescriptor
    {
        Usage = TextureUsage.RenderAttachment | TextureUsage.TextureBinding | TextureUsage.CopySrc,
        Dimension = TextureDimension.D2,
        Size = new Extent3D((uint)size, (uint)size, (uint)layers),
        Format = DepthFormat,
        MipLevelCount = 1,
        SampleCount = 1,
    });

    private static TextureView LocalShadowArrayView(Texture texture, int layer, int layers, TextureViewDimension dimension) =>
        texture.CreateView(new TextureViewDescriptor
        {
            Format = DepthFormat,
            Dimension = dimension,
            MipLevelCount = 1,
            BaseArrayLayer = (uint)layer,
            ArrayLayerCount = (uint)layers,
            Aspect = TextureAspect.All,
        });

    // The arrays and what their maps are drawn with, as a light first casts a shadow: a world without any has none.
    private void CreateLocalShadows()
    {
        if (localShadowHigh is not null)
            return;
        (localShadowHigh, localShadowHighView, localShadowHighLayers) = Array(LocalShadowMaps.HighSize, LocalShadowMaps.HighLayers);
        (localShadowLow, localShadowLowView, localShadowLowLayers) = Array(LocalShadowMaps.LowSize, LocalShadowMaps.LowLayers);
        localShadowViews = device.CreateBuffer(new BufferDescriptor { Size = (ulong)localShadowViewData.Length, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        localShadowViewGroups = [.. Enumerable.Range(0, LocalShadowMaps.HighLayers + LocalShadowMaps.LowLayers).Select(i => device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = shadowViewLayout!,
            Entries = [new BindGroupEntry { Binding = 0, Buffer = localShadowViews, Offset = (ulong)i * LocalShadowViewStride, Size = ShadowViewBytes }],
        }))];
        CreateLightGroups();

        (Texture, TextureView, TextureView[]) Array(int size, int layers)
        {
            Texture texture = LocalShadowArray(size, layers);
            return (texture, LocalShadowArrayView(texture, 0, layers, TextureViewDimension.D2Array),
                [.. Enumerable.Range(0, layers).Select(layer => LocalShadowArrayView(texture, layer, 1, TextureViewDimension.D2))]);
        }
    }

    private void DestroyLocalShadows()
    {
        localShadowHigh?.Destroy();
        localShadowLow?.Destroy();
        localShadowPlaceholder?.Destroy();
        localShadowRows?.Destroy();
        localShadowViews?.Destroy();
        localShadowInstances?.Destroy();
    }

    /// <summary>
    /// The frame's local lights' shadows, once the world's visibility knows what each placement draws: the maps that are
    /// due, then each light's row, and the lights themselves, which say where theirs is.
    /// </summary>
    private void DrawLocalShadows(CommandEncoder encoder)
    {
        LocalShadowCount = 0;
        ReadOnlySpan<LocalLight> lights = localLightFrame.Selected;
        if (!Shadows || worldInstanceLayout is null)
            localShadows.Clear();
        else
        {
            localShadows.Pick(lights, Camera.Eye, Camera.TanHalf * Aspect);
            if (localShadows.Wanted.Count > 0)
            {
                CreateLocalShadows();
                CastLocalShadows(encoder);
            }
            localShadows.Finish(FrameSeconds);
            for (int i = 0; i < lights.Length && LocalShadowCount < LocalShadowMaps.Capacity; i++)
                if (localShadows.Of(lights[i], Camera.Eye) is { } map)
                {
                    WriteLocalShadow(lights[i], map, localShadowData.AsSpan(LocalShadowCount * LocalShadowFloats, LocalShadowFloats));
                    localLightFrame.SetShadow(i, ++LocalShadowCount);
                }
            if (LocalShadowCount > 0)
                queue.WriteBuffer(localShadowRows!, 0, (ReadOnlySpan<float>)localShadowData.AsSpan(0, LocalShadowCount * LocalShadowFloats));
        }
        if (lights.Length > 0)
            queue.WriteBuffer(localLightBuffer!, 0, localLightFrame.LightData[..(lights.Length * LocalLightFrame.Bytes)]);
    }

    // A light's row, as Scene/light.hlsl's LocalShadow lays it out.
    private void WriteLocalShadow(in LocalLight light, LocalShadowMaps.Map map, Span<float> row)
    {
        var (right, up, forward) = map.View.Axes();
        right.CopyTo(row);
        row[3] = map.View.Tangent(map.Size);
        up.CopyTo(row[4..]);
        row[7] = map.Strength * LocalLight.DistanceFade(light.Shadow.FadeDistance, Vector3.Distance(light.Position, Camera.Eye));
        forward.CopyTo(row[8..]);
        row[11] = map.View.Near;
        for (int face = 0; face < 6; face++)
            row[12 + face] = face < map.Layers.Length ? map.Layers[face] : -1;
        // Its size, below nought for a low map; and its blur, as a share of the map.
        row[18] = map.High ? map.Size : -map.Size;
        row[19] = light.Shadow.Blur / LocalShadowMaps.HighSize;
    }

    // Draws the maps due: first those not drawn yet, then those whose casters changed, then those wanted at another size.
    private void CastLocalShadows(CommandEncoder encoder)
    {
        localShadowPasses.Clear();
        localCasterDraws.Clear();
        localCasterRows.Clear();
        // A frame on its own (a picture's, a test's) has no other to leave any to.
        int most = FrameSeconds > 0 ? LocalShadowDraws : int.MaxValue;
        for (int turn = 0; turn < 3; turn++)
            foreach (LocalShadowMaps.Map map in localShadows.Wanted)
            {
                if (localCasterDraws.Count >= most || localShadowPasses.Count + map.View.Faces > localShadowViewGroups.Length)
                    break;
                bool due = turn == 0 ? !map.Drawn : map.Drawn && (turn == 1 ? map.Checked != worldCastersRevision || map.Moves && Math.Abs(clothTime - map.DrawnAt) >= MovingLampShadow : map.High != map.WantsHigh);
                if (!due)
                    continue;
                ulong casters = GatherLocalCasters(map.View, out bool moves);
                if (turn == 1 && casters == map.Casters && !moves)
                {
                    (map.Checked, map.Moves) = (worldCastersRevision, false);
                    continue;
                }
                if (!localShadows.Take(map))
                    continue;
                (map.Casters, map.Checked, map.Moves, map.DrawnAt) = (casters, worldCastersRevision, moves, clothTime);
                for (int face = 0; face < map.Layers.Length; face++)
                    PlanLocalShadow(map, face);
            }
        if (localShadowPasses.Count == 0)
            return;
        queue.WriteBuffer(localShadowViews!, 0, (ReadOnlySpan<byte>)localShadowViewData.AsSpan(0, localShadowPasses.Count * LocalShadowViewStride));
        if (localCasterRows.Count > localShadowInstanceCapacity)
        {
            localShadowInstances?.Dispose();
            localShadowInstanceCapacity = Math.Max(4096, localCasterRows.Count * 2);
            localShadowInstances = device.CreateBuffer(new BufferDescriptor { Size = (ulong)localShadowInstanceCapacity * 4, Usage = BufferUsage.Vertex | BufferUsage.CopyDst });
        }
        if (localCasterRows.Count > 0)
            queue.WriteBuffer(localShadowInstances!, 0, (ReadOnlySpan<uint>)CollectionsMarshal.AsSpan(localCasterRows));
        for (int i = 0; i < localShadowPasses.Count; i++)
        {
            var (layer, first, count) = localShadowPasses[i];
            RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [],
                DepthStencilAttachment = new RenderPassDepthStencilAttachment
                {
                    View = layer,
                    DepthLoadOp = LoadOp.Clear,
                    DepthStoreOp = StoreOp.Store,
                    DepthClearValue = 1,
                },
            });
            if (count > 0)
            {
                pass.SetBindGroup(0, localShadowViewGroups[i]);
                pass.SetBindGroup(2, worldEmptyGroup!);
                pass.SetVertexBuffer(1, localShadowInstances!);
                foreach (LocalCasterDraw draw in CollectionsMarshal.AsSpan(localCasterDraws).Slice(first, count))
                    DrawLocalCaster(pass, draw);
            }
            pass.End();
        }
        LocalShadowsCast += localShadowPasses.Count;
        // Not held until the next: an asset let go meanwhile would stay in memory through these lists.
        localCasters.Clear();
        localCasterDraws.Clear();
    }

    // One of a light's maps, with those of its casters (localCasters) that can be in it.
    private void PlanLocalShadow(LocalShadowMaps.Map map, int face)
    {
        Span<byte> view = localShadowViewData.AsSpan(localShadowPasses.Count * LocalShadowViewStride, ShadowViewBytes);
        MemoryMarshal.Write(view, map.View.FaceMatrix(face, map.Size));
        MemoryMarshal.Write(view[64..], new Vector4(map.View.Position, 0));
        int first = localCasterDraws.Count;
        WorldGpuAsset? asset = null;
        int level = 0, start = localCasterRows.Count;
        foreach (LocalCaster caster in CollectionsMarshal.AsSpan(localCasters))
        {
            if (!map.View.Reaches(face, map.Size, caster.Center, caster.Radius))
                continue;
            if (!ReferenceEquals(caster.Asset, asset) || caster.Level != level)
            {
                Flush();
                (asset, level) = (caster.Asset, caster.Level);
            }
            localCasterRows.Add(caster.Row);
        }
        Flush();
        localShadowPasses.Add(((map.High ? localShadowHighLayers : localShadowLowLayers)[map.Layers[face]], first, localCasterDraws.Count - first));

        void Flush()
        {
            if (localCasterRows.Count > start)
                localCasterDraws.Add(new LocalCasterDraw(asset!, level, start, localCasterRows.Count - start));
            start = localCasterRows.Count;
        }
    }

    private void DrawLocalCaster(RenderPassEncoder pass, LocalCasterDraw draw)
    {
        WorldGpuAsset asset = draw.Asset;
        pass.SetBindGroup(3, asset.SourceGroup!);
        pass.SetVertexBuffer(0, asset.Vertices!.Value.Buffer, asset.Vertices.Value.Offset, asset.Vertices.Value.Size);
        pass.SetIndexBuffer(asset.Indices!.Value.Buffer, IndexFormat.Uint32, asset.Indices.Value.Offset, asset.Indices.Value.Size);
        bool solid = false;
        foreach (WorldDepthRun run in asset.DepthRuns)
            if (run.Level == draw.Level)
            {
                if (!solid)
                {
                    // One with a placement mirrored is drawn without culling, as in the view.
                    pass.SetPipeline(asset.Reflected ? worldShadow! : worldLocalShadow!);
                    pass.SetBindGroup(1, worldEmptyGroup!);
                    solid = true;
                }
                pass.DrawIndexed(run.IndexCount, (uint)draw.Count, run.FirstIndex, 0, (uint)draw.First);
            }
        foreach (WorldMesh mesh in asset.Meshes)
            if (mesh.Level == draw.Level && mesh.MaskedCaster && mesh.Family.MaskedShadow is { } masked)
            {
                pass.SetPipeline(masked);
                pass.SetBindGroup(1, mesh.Material);
                pass.DrawIndexed(mesh.Part.IndexCount, (uint)draw.Count, mesh.Part.FirstIndex, 0, (uint)draw.First);
            }
    }

    // What casts into a light's maps, into localCasters by asset and level: the placements in its reach that cast shadows
    // and are what it casts them of, but the grass, at their most detailed level that casts. A hash of them and where they
    // stand, and whether any moves as it stands there.
    private ulong GatherLocalCasters(in LocalShadowView view, out bool moves)
    {
        moves = false;
        localCasters.Clear();
        WorldCullSet set = worldCull;
        ulong hash = 14695981039346656037;
        ReadOnlySpan<Vector3> centers = set.Center;
        ReadOnlySpan<float> radii = set.Radius;
        for (int n = 0; n < centers.Length; n++)
        {
            float reach = view.Radius + radii[n];
            if (Vector3.DistanceSquared(centers[n], view.Position) >= reach * reach || !worldNodeCasts[n])
                continue;
            WorldLodNode node = set.Nodes[n];
            if (worldNodeAsset[n] is not { Vertices: not null, Indices: not null, SourceGroup: not null, Capacity: > 0 } asset
                || (set.Passes[n] & WorldRenderPass.Shadows) == 0 || node.Grass is not null || node.Instances is [{ Grass: not null }, ..]
                || worldFadingOut.ContainsKey(node))
                continue;
            if (view.Casters != (LocalShadowCasters.Static | LocalShadowCasters.Dynamic)
                && (WorldMovable?.Invoke(node) ?? false) != (view.Casters == LocalShadowCasters.Dynamic))
                continue;
            int level = asset.ShadowLevel(0);
            WorldCullSet.PreparedNode block = set.Blocks[n];
            for (int i = 0; i < set.Count[n]; i++)
            {
                int entry = set.First[n] + i;
                var center = new Vector3(set.X[entry], set.Y[entry], set.Z[entry]);
                if (!view.Reaches(center, set.R[entry]))
                    continue;
                moves |= asset.MovesFor > 0 && ObjectsMove;
                localCasters.Add(new LocalCaster(asset, level, (uint)(worldNodeRow[n] + i), center, set.R[entry]));
                // Whatever order they're covered in.
                hash += (ulong)(uint)HashCode.Combine(asset.Id, block.World[i]) * 1099511628211;
            }
        }
        localCasters.Sort(static (a, b) => a.Asset.Id.CompareTo(b.Asset.Id));
        return hash;
    }
}
