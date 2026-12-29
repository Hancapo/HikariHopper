using System.Numerics;
using HikariHopper.Rendering.World;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

/// <summary>A placement picked in the world: its asset, its node and which of its instances (-1 for none), and where it is.</summary>
internal sealed record WorldPick(WorldAssetKey Asset, WorldLodNode Node, int Instance, Matrix4x4 Transform)
{
    /// <summary>Where it stands in the world.</summary>
    public Vector3 Position => Transform.Translation;
}

/// <summary>A hit on a visible triangle, with its normal facing the camera.</summary>
internal readonly record struct WorldSurface(Vector3 Position, Vector3 Normal)
{
    // Inverse stereographic projection of the two signed coordinates in world_pick.hlsl.
    internal static Vector3 FaceNormal(uint packed, Vector3 ray)
    {
        Vector2 point = new Vector2((short)packed, (short)(packed >> 16)) / short.MaxValue;
        Vector3 normal = Vector3.Normalize(new Vector3(2 * point, 1 - point.LengthSquared()));
        return Vector3.Dot(normal, ray) > 0 ? -normal : normal;
    }

    /// <summary>Turn about the object's own up axis, tilt it to the face, then bring its base to the hit.</summary>
    internal Matrix4x4 Place(float heading, Vector3 baseCenter, float offset)
    {
        Vector3 axis = Vector3.Cross(Vector3.UnitZ, Normal);
        float length = axis.Length();
        Matrix4x4 tilt = Matrix4x4.CreateFromAxisAngle(length > 0 ? axis / length : Vector3.UnitX, MathF.Atan2(length, Normal.Z));
        return Matrix4x4.CreateTranslation(-baseCenter) * Matrix4x4.CreateRotationZ(heading) * tilt
            * Matrix4x4.CreateTranslation(Position + offset * Normal);
    }
}

// What's under the pointer in the world (World/world_pick.hlsl and its game's): on a click, the placements the pointer's
// ray goes by are drawn into a target of ids of that one pixel, nearest first, and it's read back; then the placements
// picked are outlined as the model viewer outlines its parts, their shapes drawn into Scene/outline.hlsl's mask. While an
// object is being placed the same pixel says where the surface under the pointer is, read back without a wait.
internal sealed unsafe partial class ViewportRenderer
{
    // Each asset's slot of picking ids, as far apart as uniform offsets must be.
    private const int PickSlot = 256;

    // The asset's number, the placement's row in its asset's storage, the surface's depth and its face normal.
    private const TextureFormat PickFormat = TextureFormat.RGBA32Uint;

    private RenderPipeline? worldMask;
    private BindGroupLayout? pickAssetLayout;
    private Texture? pickTexture, pickDepth;
    private Buffer? pickAssets, pickReadback, surfaceReadback, pickedInstance;
    private BindGroup? pickAssetGroup;
    private int pickAssetCapacity, pickedCapacity;

    // The placements outlined; and, for the outline, those up now with their asset, its level of detail and their
    // matrix's place in its storage, and the places as last uploaded.
    private WorldPick[] worldPicks = [];
    private readonly List<(WorldGpuAsset Asset, int Level, uint Row)> pickedDraws = [];
    private uint[] pickedRows = [];

    /// <summary>Outlines a placement; none outlines none.</summary>
    public void PickWorld(WorldPick? pick) => worldPicks = pick is null ? [] : [pick];

    /// <summary>Outlines these placements, the last the one the others are picked with.</summary>
    public void PickWorldPlacements(IEnumerable<WorldPick> picks) => worldPicks = [.. picks];

    /// <summary>The placement outlined; of several, the last picked.</summary>
    internal WorldPick? WorldPicked => worldPicks.Length > 0 ? worldPicks[^1] : null;

    /// <summary>The placements outlined, in the order they were picked.</summary>
    internal IReadOnlyList<WorldPick> WorldPicks => worldPicks;

    internal void CreatePickPipelines()
    {
        if (pickAssetLayout is not null)
            return;
        CreateWorldPipelines();
        pickAssetLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, HasDynamicOffset = true, MinBindingSize = 16 },
                },
            ],
        });
        // The outline's mask needs no material.
        Lazy<ShaderModule> shader = new(() => device.CreateShaderModule("world/pick"));
        var instance = WorldInstanceLayout();
        worldMask = gpu.Pipeline($"world-mask/{viewFormat}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor
            {
                BindGroupLayouts = [sceneLayout, worldEmptyLayout!, worldEmptyLayout!, worldInstanceLayout!],
            }),
            Vertex = new VertexState
            {
                Module = shader.Value,
                EntryPoint = "vs_world_mask",
                Buffers = [WorldVertex.Layout(0, 7), instance],
            },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState { Module = shader.Value, EntryPoint = "fs_world_mask", Targets = new[] { new ColorTargetState { Format = MaskFormat } } },
        }));
        pickReadback = device.CreateBuffer(new BufferDescriptor { Size = 256, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
        surfaceReadback = device.CreateBuffer(new BufferDescriptor { Size = 256, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
    }

    /// <summary>The layout a family's picking pipelines draw with, its material group second.</summary>
    internal PipelineLayout WorldPickLayout(BindGroupLayout material) => device.CreatePipelineLayout(new PipelineLayoutDescriptor
    {
        BindGroupLayouts = [sceneLayout, material, pickAssetLayout!, worldInstanceLayout!],
    });

    /// <summary>
    /// One of a family's pipelines into the id target (MaterialFamily.CreatePick). A decal's pushed towards the eye as
    /// the view's are (WorldSurfacePipeline), so one it draws over its surface is picked over it.
    /// </summary>
    internal RenderPipeline WorldPickPipeline(MaterialFamily family, PipelineLayout layout, Lazy<ShaderModule> shader, string vertexEntry, string fragment,
        bool decal) => gpu.Pipeline($"world-{family.Name}-{fragment}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = layout,
            Vertex = new VertexState { Module = shader.Value, EntryPoint = vertexEntry, Buffers = [WorldVertex.Layout(0, 3, 5, 7), WorldInstanceLayout()] },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState
            {
                Module = shader.Value,
                EntryPoint = fragment,
                Targets = new[] { new ColorTargetState { Format = PickFormat, WriteMask = ColorWriteMask.All } },
            },
            DepthStencil = new DepthStencilState
            {
                Format = DepthFormat,
                DepthWriteEnabled = OptionalBool.True,
                DepthCompare = CompareFunction.GreaterEqual,
                DepthBias = decal ? 2 : 0,
                DepthBiasSlopeScale = decal ? 1 : 0,
            },
        }));

    /// <summary>A family's decals into the outline's mask where they show, for a model of decals alone.</summary>
    internal RenderPipeline WorldDecalMaskPipeline(MaterialFamily family, PipelineLayout layout, Lazy<ShaderModule> shader) =>
        gpu.Pipeline($"world-{family.Name}-mask-decal/{viewFormat}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = layout,
            Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_world_pick", Buffers = [WorldVertex.Layout(0, 3, 5, 7), WorldInstanceLayout()] },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
            Fragment = new FragmentState { Module = shader.Value, EntryPoint = "fs_world_mask_decal", Targets = new[] { new ColorTargetState { Format = MaskFormat } } },
        }));

    /// <summary>
    /// The placement under a pixel of the view, as the last frame drew it: the nearest surface there, solid or blended
    /// (glass is picked as a pane), cut-outs where their alpha keeps them, and decals over what they lie on where they
    /// show; grass and water left out; null for nothing.
    /// </summary>
    public WorldPick? PickWorldAt(int x, int y)
    {
        if (!DrawPicked(x, y, [], surface: false))
            return null;
        pickReadback!.MapSync(MapMode.Read);
        uint[] picked = pickReadback.GetConstMappedRange<uint[], uint>(0, 2, span => span.ToArray());
        pickReadback.Unmap();
        uint id = picked[0], source = picked[1];
        if (id == 0 || worldAssets.Values.FirstOrDefault(asset => asset.Id == id) is not { } hit || source >= hit.Placements.Count)
            return null;
        var (node, instance) = hit.Placements[(int)source];
        return new WorldPick(hit.Key, node, instance, WorldTransformOf(node, instance));
    }

    // The surface under a pixel asked for: from where and which way the pixel looks, and how deep a depth of one is
    // along it; whether its answer is on its way (1), or there (2), or couldn't be read (3).
    private (Vector3 Eye, Vector3 Along) surfaceRay;
    private int surfaceState;

    /// <summary>
    /// Asks where the surface under a pixel of the view is, as the last frame drew it and as if the placements in
    /// <paramref name="except"/> (a node, and which of its instances, -1 for none) weren't there; <see cref="TakeWorldSurface"/> has the answer a few frames later. False,
    /// and nothing asked, while the last answer isn't taken.
    /// </summary>
    public bool AskWorldSurface(int x, int y, params ReadOnlySpan<(WorldLodNode Node, int Instance)> except)
    {
        if (Volatile.Read(ref surfaceState) != 0 || !DrawPicked(x, y, except, surface: true))
            return false;
        // Reversed Z: a depth is the near plane over how far along the view it is.
        (Vector3 eye, Vector3 direction) = sceneCamera.Ray(x, y, width, height);
        surfaceRay = (eye, direction * (sceneCamera.Near / Vector3.Dot(direction, sceneCamera.Forward)));
        Volatile.Write(ref surfaceState, 1);
        surfaceReadback!.Map(MapMode.Read, (status, _) => Volatile.Write(ref surfaceState, status == MapAsyncStatus.Success ? 2 : 3));
        return true;
    }

    /// <summary>
    /// Whether the surface last asked for is known, and where: null where there's none, only sky. It's told once.
    /// </summary>
    public bool TakeWorldSurface(out WorldSurface? at)
    {
        at = null;
        int state = Volatile.Read(ref surfaceState);
        if (state < 2)
            return false;
        if (state == 2)
        {
            (uint id, float depth, uint normal) = surfaceReadback!.GetConstMappedRange<(uint, float, uint), uint>(0, 4,
                span => (span[0], BitConverter.UInt32BitsToSingle(span[2]), span[3]));
            surfaceReadback.Unmap();
            if (id != 0 && depth > 0)
                at = new WorldSurface(surfaceRay.Eye + surfaceRay.Along / depth, WorldSurface.FaceNormal(normal, surfaceRay.Along));
        }
        Volatile.Write(ref surfaceState, 0);
        return true;
    }

    // The assets with a placement whose sphere the ray through a pixel goes through, a pixel's width allowed around it.
    private HashSet<WorldAssetKey> AssetsUnder(int x, int y)
    {
        (Vector3 eye, Vector3 direction) = sceneCamera.Ray(x, y, width, height);
        float pixel = 2 * sceneCamera.TanHalf / height;
        var under = new HashSet<WorldAssetKey>();
        WorldCullSet set = worldCull;
        for (int n = 0; n < set.Nodes.Length; n++)
        {
            Vector3 to = set.Center[n] - eye;
            float along = Math.Max(Vector3.Dot(to, direction), 0), reach = set.Radius[n] * 1.01f + along * pixel + (n < worldNodeSpread.Length ? worldNodeSpread[n] : 0);
            if ((to - direction * along).LengthSquared() <= reach * reach)
                under.Add(set.Nodes[n].Asset);
        }
        return under;
    }

    // Draws what's under a pixel into the target of that one pixel, and copies it to be read back.
    private bool DrawPicked(int x, int y, ReadOnlySpan<(WorldLodNode Node, int Instance)> except, bool surface)
    {
        if (!worldShown || width <= 0 || height <= 0 || x < 0 || y < 0 || x >= width || y >= height || listedAssets.Count == 0)
            return false;
        CreatePickPipelines();
        if (pickTexture is null)
        {
            pickTexture = device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(1, 1, 1),
                Format = PickFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            pickDepth = device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(1, 1, 1),
                Format = DepthFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
        }
        // Each asset's number in a slot of its own.
        if (listedAssets.Count > pickAssetCapacity)
        {
            pickAssets?.Destroy();
            pickAssetCapacity = Math.Max(256, listedAssets.Count * 2);
            pickAssets = device.CreateBuffer(new BufferDescriptor { Size = (ulong)pickAssetCapacity * PickSlot, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
            pickAssetGroup = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = pickAssetLayout!,
                Entries = [new BindGroupEntry { Binding = 0, Buffer = pickAssets, Size = 16 }],
            });
        }
        var slots = new uint[listedAssets.Count * PickSlot / 4];
        // Each with the day/night balance a night-only decal's alpha goes by.
        float balance = NightEmissives.Balance(Hours);
        uint night = BitConverter.SingleToUInt32Bits(balance);
        for (int i = 0; i < listedAssets.Count; i++)
        {
            slots[i * PickSlot / 4] = (uint)listedAssets[i].Id;
            slots[i * PickSlot / 4 + 1] = night;
        }
        queue.WriteBuffer(pickAssets!, 0, (ReadOnlySpan<uint>)slots);

        CommandEncoder encoder = device.CreateCommandEncoder();
        RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = pickTexture.CreateView(), LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new Color(0, 0, 0, 0) }],
            DepthStencilAttachment = new RenderPassDepthStencilAttachment
            {
                View = pickDepth!.CreateView(),
                DepthLoadOp = LoadOp.Clear,
                DepthStoreOp = StoreOp.Discard,
                DepthClearValue = 0,
            },
        });
        pass.SetBindGroup(0, SteadyScene);
        // Only the pixel asked for is needed: the view is moved so it's the target's.
        pass.SetViewport(-x, -y, width, height, 0, 1);
        HashSet<WorldAssetKey> under = AssetsUnder(x, y);
        // The rows of an asset's storage left out.
        HashSet<uint> left = [];
        // The surfaces first, then the decals, which lie on them: drawn after, they win where they're as near, and
        // only where they show.
        for (int decals = 0; decals < 2; decals++)
            for (int i = 0; i < listedAssets.Count; i++)
            {
                WorldGpuAsset asset = listedAssets[i];
                if (asset.Vertices is null || asset.SourceGroup is null || asset.Instances is null || asset.Data.Count == 0
                    || !under.Contains(asset.Key))
                    continue;
                left.Clear();
                // A cloth that hangs on its own is drawn by a stand-in, whose placements' rows are its asset's.
                foreach (var (node, instance) in except)
                    if ((asset.Whole ?? asset).Slots.TryGetValue(node, out WorldSourceSlot own))
                        left.Add((uint)(own.First + Math.Max(instance, 0)));
                bool bound = false;
                foreach (WorldMesh mesh in asset.Meshes)
                {
                    uint count = (uint)asset.LodCount[mesh.Level];
                    if (count == 0 || !mesh.Part.Shown || mesh.Decal != (decals == 1) || !mesh.Decal && !mesh.Opaque && !PickedBlended(mesh))
                        continue;
                    // Night-only, it's drawn as nothing while the day/night balance is nought (as its game's
                    // surface shader draws it), and so isn't picked: what's behind it is.
                    if (mesh.NightOnly && balance <= 0)
                        continue;
                    if (!bound)
                    {
                        pass.SetBindGroup(2, pickAssetGroup!, (uint)(i * PickSlot));
                        pass.SetBindGroup(3, asset.SourceGroup);
                        SetSlice(pass, 0, asset.Vertices.Value);
                        SetSlice(pass, 1, asset.Instances.Value);
                        SetIndexSlice(pass, asset.Indices!.Value);
                        bound = true;
                    }
                    mesh.Family.CreatePick();
                    pass.SetPipeline(mesh.Decal ? mesh.Family.DecalPick! : mesh.Mode == AlphaMode.Mask ? mesh.Family.MaskedPick! : mesh.Family.Pick!);
                    pass.SetBindGroup(1, mesh.Material);
                    // Its level's placements, but for those left out: the runs between them.
                    uint from = (uint)asset.LodStart[mesh.Level], end = from + count;
                    for (uint at = from; left.Count > 0 && at < end; at++)
                    {
                        if (!left.Contains(asset.Data.Values[at]))
                            continue;
                        if (at > from)
                            pass.DrawIndexed(mesh.Part.IndexCount, at - from, mesh.Part.FirstIndex, 0, from);
                        from = at + 1;
                    }
                    if (from < end)
                        pass.DrawIndexed(mesh.Part.IndexCount, end - from, mesh.Part.FirstIndex, 0, from);
                }
            }
        pass.End();
        encoder.CopyTextureToBuffer(new TexelCopyTextureInfo { Texture = pickTexture },
            new TexelCopyBufferInfo { Buffer = surface ? surfaceReadback! : pickReadback!, Layout = new TexelCopyBufferLayout { BytesPerRow = 256, RowsPerImage = 1 } },
            new Extent3D(1, 1, 1));
        queue.Submit(encoder.Finish());
        return true;
    }

    // A blended surface picked whole, as its pane: glass, and the like; not water, which is the world's, not a model's.
    private static bool PickedBlended(WorldMesh mesh) => mesh.Blended && !mesh.Family.Water;

    // The placements picked that are up, those of an asset at a level of detail together, and their rows on the GPU.
    private void FindPicked()
    {
        pickedDraws.Clear();
        foreach (WorldPick pick in worldPicks)
        {
            if (!worldAssets.TryGetValue(pick.Asset, out WorldGpuAsset? asset) || asset.Vertices is null || asset.SourceGroup is null
                || !asset.Slots.TryGetValue(pick.Node, out WorldSourceSlot slot))
                continue;
            int row = asset.Placements.FindIndex(slot.First, slot.Count, placement => placement.Instance == pick.Instance);
            if (row < 0)
                continue;
            // Its cloth as it hangs, when that moves.
            if (asset.Cloth?.Copies.GetValueOrDefault((pick.Node, pick.Instance)) is { Drawn.Listed: true } copy)
                asset = copy.Drawn;
            Vector3 center = pick.Instance >= 0 ? pick.Node.Instances[pick.Instance].Center : pick.Node.Center;
            pickedDraws.Add((asset, asset.Level(Vector3.DistanceSquared(center, Camera.Eye), pick.Node.LevelReach), (uint)row));
        }
        pickedDraws.Sort((a, b) => (a.Asset.Id, a.Level, a.Row).CompareTo((b.Asset.Id, b.Level, b.Row)));
        uint[] rows = [.. pickedDraws.Select(draw => draw.Row)];
        if (rows.Length == 0 || rows.AsSpan().SequenceEqual(pickedRows))
            return;
        if (pickedInstance is null || rows.Length > pickedCapacity)
        {
            pickedInstance?.Destroy();
            pickedCapacity = Math.Max(16, rows.Length * 2);
            pickedInstance = device.CreateBuffer(new BufferDescriptor { Size = (ulong)pickedCapacity * 4, Usage = BufferUsage.Vertex | BufferUsage.CopyDst });
        }
        queue.WriteBuffer(pickedInstance, 0, (ReadOnlySpan<uint>)rows);
        pickedRows = rows;
    }

    /// <summary>The picked placements' outline over the frame, once the world is drawn and tone-mapped: of those uploaded.</summary>
    private void DrawWorldOutline(CommandEncoder encoder)
    {
        if (worldPicks.Length == 0 || maskView is null || outlineGroup is null)
            return;
        FindPicked();
        if (pickedDraws.Count == 0)
            return;
        // What's picked from a list can be before anything is in the view.
        CreatePickPipelines();
        RenderPassEncoder masked = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = maskView, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new Color(0, 0, 0, 0) }],
        });
        masked.SetBindGroup(0, SteadyScene);
        masked.SetVertexBuffer(1, pickedInstance!);
        // At the hour it is now, not the one it was picked at: a night-only decal's outline fades with it by day.
        if (pickAssets is not null)
            queue.WriteBuffer(pickAssets, 4, (ReadOnlySpan<uint>)[BitConverter.SingleToUInt32Bits(NightEmissives.Balance(Hours))]);
        for (int first = 0, next; first < pickedDraws.Count; first = next)
        {
            (WorldGpuAsset asset, int level, _) = pickedDraws[first];
            for (next = first + 1; next < pickedDraws.Count && ReferenceEquals(pickedDraws[next].Asset, asset) && pickedDraws[next].Level == level;)
                next++;
            masked.SetPipeline(worldMask!);
            masked.SetBindGroup(1, worldEmptyGroup!);
            masked.SetBindGroup(2, worldEmptyGroup!);
            masked.SetBindGroup(3, asset.SourceGroup!);
            masked.SetVertexBuffer(0, asset.Vertices!.Value.Buffer, asset.Vertices.Value.Offset, asset.Vertices.Value.Size);
            masked.SetIndexBuffer(asset.Indices!.Value.Buffer, IndexFormat.Uint32, asset.Indices.Value.Offset, asset.Indices.Value.Size);
            // Its shape without its decals, whose quads go past what they show; a model of decals alone, by them where
            // they show, as they're picked (each through its game's decal test, with its material).
            bool decalsOnly = !asset.Meshes.Any(mesh => mesh.Level == level && !mesh.Decal);
            foreach (WorldMesh mesh in asset.Meshes)
            {
                if (mesh.Level != level || mesh.Decal != decalsOnly)
                    continue;
                if (decalsOnly && mesh.Family.DecalMask is { } decalMask && pickAssetGroup is not null)
                {
                    masked.SetPipeline(decalMask);
                    masked.SetBindGroup(1, mesh.Material);
                    masked.SetBindGroup(2, pickAssetGroup, 0);
                }
                masked.DrawIndexed(mesh.Part.IndexCount, (uint)(next - first), mesh.Part.FirstIndex, 0, (uint)first);
            }
        }
        masked.End();
        RenderPassEncoder outlined = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [new RenderPassColorAttachment { View = frameView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
        });
        outlined.SetPipeline(outlinePipeline!);
        outlined.SetBindGroup(0, SteadyScene);
        outlined.SetBindGroup(1, outlineGroup);
        outlined.Draw(3);
        outlined.End();
    }
}
