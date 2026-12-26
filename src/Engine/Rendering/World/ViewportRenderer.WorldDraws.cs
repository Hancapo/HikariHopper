using System.Runtime.InteropServices;
using HikariHopper.Core;
using HikariHopper.Rendering.World;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

// How the world is drawn: each asset's surfaces are written once as commands that hold all a draw needs (DrawCommand), and
// when the view changes, those with placements in it are copied into one list for each pass, with their counts. A pass
// then draws its list with one call for each pipeline, whatever it holds: thousands of draws cost the CPU as much as one
// asset's. Blended surfaces keep their exact far-to-near order and are drawn one by one each frame. A GPU that can't take
// a draw's material from a list (Device.GroupsByDraw) draws the same one by one.
internal sealed unsafe partial class ViewportRenderer
{
    // A pass's list of draws: the solid surfaces, the decals, then each cascade's casters that stay still, and each one's that move.
    private const int OpaquePass = 0, DecalPass = 1, ShadowPass = 2, MovingShadowPass = ShadowPass + WorldShadowCascades.Count;
    private const int WorldPassCount = MovingShadowPass + WorldShadowCascades.Count;

    // One of an asset's draws in a kind of pass (every cascade's are the same): what it draws with, which of the asset's
    // levels of detail it is, and its command, but for the counts.
    private readonly record struct WorldDraw(int Pipeline, int Level, BindGroup? Material, uint IndexCount, uint FirstIndex, DrawCommand Command);

    // The pipelines the draws use, by the numbers they have here.
    private readonly List<RenderPipeline> worldPipelines = [];

    // Every pass's commands, one pass after another, and on the GPU; and each pass's runs of them with one pipeline.
    private DrawCommand[] worldCommands = [];
    private Buffer? worldCommandBuffer;
    private ulong worldCommandCapacity;
    private readonly List<(int Pipeline, int First, int Count)>[] worldRuns = [.. Enumerable.Range(0, WorldPassCount).Select(_ => new List<(int, int, int)>())];
    private int[] worldPipelineCounts = [];

    // The listed assets' materials with textures the frame's passes write (a scene's copy, say), which each pass that draws
    // them moves to where shaders read them (BindGroup.Rests).
    private readonly List<BindGroup> worldRestless = [];

    /// <summary>
    /// Draws the world one draw at a time even where the GPU takes them in lists: for tests. Asked as a renderer makes its
    /// world's pipelines.
    /// </summary>
    internal static bool DirectWorldDraws { get; set; }

    // Whether the world's pipelines take a draw's material and placements with it, so its draws go in lists.
    private bool worldLists;

    // The pipelines are shared between renderers by their names: those drawn one by one have names of their own.
    private string WorldKey(string key) => worldLists ? key : key + "/direct";

    /// <summary>The world's draws in the last frame: into the shadow's cascades, and in the view (blended ones included).</summary>
    internal (int Shadow, int View) WorldDraws => (worldShadowDraws, worldViewDraws);

    private int worldShadowDraws, worldViewDraws;

    // The placements a level draws in a pass: its slice of the camera's list or a cascade's.
    private static (uint First, uint Count) LevelRange(WorldGpuAsset asset, int level, int pass)
    {
        if (pass < ShadowPass)
            return ((uint)asset.LodStart[level], (uint)asset.LodCount[level]);
        int slot = CascadeOf(pass) * WorldAsset.Lods + level;
        return ((uint)asset.ShadowStart[slot], (uint)asset.ShadowCount[slot]);
    }

    private static int CascadeOf(int pass) => (pass - ShadowPass) % WorldShadowCascades.Count;

    private static bool HasPassInstances(WorldGpuAsset asset, int pass)
    {
        if (pass < ShadowPass)
            return asset.Data.Count != 0;
        if (asset.MovesFor > 0 != pass >= MovingShadowPass)
            return false;
        int c = CascadeOf(pass) * WorldAsset.Lods;
        return (asset.ShadowCount[c] | asset.ShadowCount[c + 1] | asset.ShadowCount[c + 2] | asset.ShadowCount[c + 3]) != 0;
    }

    // What its draws were written with changed (its materials, its buffers' ranges, its culling): written again as the
    // passes' lists next are, this frame when it's in them.
    private void ForgetWorldDraws(WorldGpuAsset asset)
    {
        asset.Draws = null;
        worldVisibilityDirty |= asset.Listed;
        if (asset.Copies is { } copies)
            foreach (WorldCopy copy in copies.Values)
                ForgetWorldDraws(copy.Drawn);
    }

    // An asset's draws in each kind of pass, in its surfaces' order.
    private void WriteWorldDraws(WorldGpuAsset asset)
    {
        asset.Restless = false;
        var draws = new WorldDraw[ShadowPass + 1][];
        var into = new List<WorldDraw>();
        for (int kind = 0; kind < draws.Length; kind++)
        {
            into.Clear();
            bool shadow = kind == ShadowPass;
            if (asset.Vertices is { } vertices && asset.SourceGroup is { } sources && (shadow ? asset.ShadowInstances : asset.Instances) is { } instances)
            {
                if (shadow)
                    foreach (WorldDepthRun run in asset.DepthRuns)
                        Add(worldShadow!, run.Level, null, run.IndexCount, run.FirstIndex);
                foreach (WorldMesh mesh in asset.Meshes)
                    if (Pipeline(mesh) is { } pipeline)
                    {
                        Add(pipeline, mesh.Level, mesh.Material, mesh.Part.IndexCount, mesh.Part.FirstIndex);
                        asset.Restless |= !mesh.Material.Rests;
                    }

                void Add(RenderPipeline pipeline, int level, BindGroup? material, uint indexes, uint first)
                {
                    int number = worldPipelines.IndexOf(pipeline);
                    if (number < 0)
                    {
                        number = worldPipelines.Count;
                        worldPipelines.Add(pipeline);
                    }
                    DrawCommand command = !worldLists ? default : new DrawCommand(material, sources, Range(vertices), WorldVertex.Size, Range(instances), sizeof(uint),
                        Range(asset.Indices!.Value)) { IndexCount = indexes, FirstIndex = first };
                    into.Add(new WorldDraw(number, level, material, indexes, first, command));
                }
            }
            draws[kind] = [.. into];

            // The pipeline a surface is drawn with in this kind of pass; null when it isn't.
            RenderPipeline? Pipeline(WorldMesh mesh)
            {
                MaterialFamily family = mesh.Family;
                if (shadow)
                    return mesh.MaskedCaster ? family.MaskedShadow : null;
                if (kind == DecalPass)
                    return !mesh.Decal || !mesh.Part.Shown ? null : mesh.Modulates ? family.Modulated : family.Decal;
                // Cut-outs (but the trees, which cull their backs as the game does), two-sided surfaces and mirrored
                // placements aren't culled, as RedFury has them.
                return !mesh.Opaque ? null : mesh.Mode == AlphaMode.Mask && !mesh.CullsBack || mesh.DoubleSided || asset.Reflected ? family.Unculled : family.Solid;
            }
        }
        asset.Draws = draws;

        static BufferRange Range(WorldSlice slice) => new(slice.Buffer, slice.Offset, slice.Size);
    }

    // Every pass's list for the placements the view has now, and onto the GPU.
    private void ListWorldDraws()
    {
        worldRestless.Clear();
        bool moving = false;
        foreach (WorldGpuAsset asset in listedAssets)
        {
            moving |= asset.MovesFor > 0;
            if (asset.Draws is null)
                WriteWorldDraws(asset);
            if (asset.Restless)
                foreach (WorldMesh mesh in asset.Meshes)
                    if (!mesh.Material.Rests)
                        worldRestless.Add(mesh.Material);
        }
        if (!worldLists)
            return;
        if (worldPipelineCounts.Length < worldPipelines.Count)
            worldPipelineCounts = new int[worldPipelines.Count + 16];
        int total = 0;
        for (int pass = 0; pass < WorldPassCount; pass++)
            if (pass < MovingShadowPass || moving)
                total = ListPass(pass, total);
            else
                worldRuns[pass].Clear();
        if (total == 0)
            return;
        if ((ulong)total > worldCommandCapacity)
        {
            worldCommandBuffer?.Destroy();
            worldCommandCapacity = (ulong)Math.Max(8192, total * 2);
            worldCommandBuffer = device.CreateBuffer(new BufferDescriptor { Size = worldCommandCapacity * (ulong)sizeof(DrawCommand), Usage = BufferUsage.Indirect | BufferUsage.CopyDst });
        }
        queue.WriteBuffer(worldCommandBuffer!, 0, (ReadOnlySpan<DrawCommand>)worldCommands.AsSpan(0, total));
    }

    // A pass's commands from the given place in the list on; where they end. Each pipeline's together, in the order the
    // assets are listed, near first; but for the decals, which blend over each other, and stay in the assets' own order.
    private int ListPass(int pass, int first)
    {
        List<(int Pipeline, int First, int Count)> runs = worldRuns[pass];
        runs.Clear();
        int kind = Math.Min(pass, ShadowPass), end = first;
        bool ordered = pass == DecalPass;
        Span<int> next = worldPipelineCounts.AsSpan(0, worldPipelines.Count);
        if (!ordered)
            next.Clear();
        Span<(uint First, uint Count)> levels = stackalloc (uint, uint)[WorldAsset.Lods];
        foreach (WorldGpuAsset asset in listedAssets)
        {
            WorldDraw[] draws = asset.Draws![kind];
            if (draws.Length == 0 || !HasPassInstances(asset, pass))
                continue;
            Levels(asset, levels);
            foreach (ref readonly WorldDraw draw in draws.AsSpan())
                if (levels[draw.Level].Count != 0)
                {
                    end++;
                    if (!ordered)
                        next[draw.Pipeline]++;
                    else if (runs.Count > 0 && runs[^1].Pipeline == draw.Pipeline)
                        runs[^1] = runs[^1] with { Count = runs[^1].Count + 1 };
                    else
                        runs.Add((draw.Pipeline, end - 1, 1));
                }
        }
        if (end == first)
            return end;
        if (end > worldCommands.Length)
            Array.Resize(ref worldCommands, Math.Max(8192, end * 2));
        if (!ordered)
        {
            int at = first;
            for (int pipeline = 0; pipeline < next.Length; pipeline++)
            {
                int count = next[pipeline];
                if (count > 0)
                    runs.Add((pipeline, at, count));
                next[pipeline] = at;
                at += count;
            }
        }
        int place = first;
        foreach (WorldGpuAsset asset in listedAssets)
        {
            WorldDraw[] draws = asset.Draws![kind];
            if (draws.Length == 0 || !HasPassInstances(asset, pass))
                continue;
            Levels(asset, levels);
            foreach (ref readonly WorldDraw draw in draws.AsSpan())
            {
                (uint instances, uint count) = levels[draw.Level];
                if (count == 0)
                    continue;
                ref DrawCommand command = ref worldCommands[ordered ? place++ : next[draw.Pipeline]++];
                command = draw.Command;
                command.FirstInstance = instances;
                command.InstanceCount = count;
            }
        }
        return end;

        void Levels(WorldGpuAsset asset, Span<(uint First, uint Count)> levels)
        {
            for (int level = 0; level < levels.Length; level++)
                levels[level] = LevelRange(asset, level, pass);
        }
    }

    internal void CreateWorldPipelines()
    {
        if (worldInstanceLayout is not null)
            return;
        worldLists = device.GroupsByDraw && !DirectWorldDraws;
        // An asset's placements (the local lights are the light group's).
        worldInstanceLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Vertex,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = 128 },
                },
            ],
        });
        worldEmptyLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = [] });
        worldEmptyGroup = device.CreateBindGroup(new BindGroupDescriptor { Layout = worldEmptyLayout, Entries = [] });

        // Into the shadow: solid casters' depth alone, whatever their game. Both sides cast.
        worldShadow = SolidCaster("world-shadow", CullMode.None);
        // Into a local light's maps their backs don't, as the game has it: a lamp's housing lets out the light inside it.
        worldLocalShadow = SolidCaster("world-local-shadow", CullMode.Back);

        RenderPipeline SolidCaster(string key, CullMode cull) => gpu.Pipeline(WorldKey(key), () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [shadowViewLayout!, worldEmptyLayout, worldEmptyLayout, worldInstanceLayout], GroupsByDraw = worldLists }),
            Vertex = new VertexState
            {
                Module = device.CreateShaderModule("world/shadow"),
                EntryPoint = "vs_world_shadow",
                Buffers = [WorldVertex.Layout(0, 7), WorldInstanceLayout()],
            },
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, FrontFace = FrontFace.CCW, CullMode = cull },
            DepthStencil = CasterDepth(),
        }));
    }

    // Which of the asset's placements each instance is.
    private static VertexBufferLayout WorldInstanceLayout() => new()
    {
        ArrayStride = sizeof(uint),
        StepMode = VertexStepMode.Instance,
        Attributes = [new VertexAttribute { ShaderLocation = 8, Offset = 0, Format = VertexFormat.Uint32 }],
    };

    /// <summary>The layout a family's world pipelines draw with, its material group second.</summary>
    internal PipelineLayout WorldPipelineLayout(BindGroupLayout material) => device.CreatePipelineLayout(new PipelineLayoutDescriptor
    {
        BindGroupLayouts = [sceneLayout, material, lightLayout!, worldInstanceLayout!],
        GroupsByDraw = worldLists,
    });

    /// <summary>A shader module, made when it's first asked for.</summary>
    internal Lazy<ShaderModule> LazyModule(string module) =>
        new(() => device.CreateShaderModule(module));

    /// <summary>
    /// One of a family's world pipelines (MaterialFamily.CreateWorld): its surfaces drawn culled or not, blended or not,
    /// as decals, modulating what's under them. With <paramref name="prepare"/>, it only starts compiling in the
    /// background (GpuDevice.Prepare), null until it's asked for.
    /// </summary>
    internal RenderPipeline WorldSurfacePipeline(MaterialFamily family, PipelineLayout layout, Lazy<ShaderModule> shader, CullMode cull, bool blend,
        bool decal, bool modulate, bool prepare) =>
        Compile(WorldKey($"{family.Name}/{cull}/{blend}/{decal}/{(modulate ? "modulate/" : "")}{viewFormat}"), () => new RenderPipelineDescriptor
        {
            Layout = layout,
            Vertex = new VertexState { Module = shader.Value, EntryPoint = family.WorldVertex, Buffers = [WorldVertex.Layout(), WorldInstanceLayout()] },
            // Both games' triangles face the camera when wound counter-clockwise.
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, FrontFace = FrontFace.CCW, CullMode = cull },
            Fragment = new FragmentState
            {
                Module = shader.Value,
                // GTA V's blended surfaces are drawn after its world's fog pass, and take the fog themselves.
                EntryPoint = blend && !decal ? family.BlendedFragment : family.WorldFragment,
                // Decals are pulled towards the camera a little, as RedFury's are, over the surface they lie on.
                // A modulating decal (decal_normal_only) multiplies the frame by its colour, its alpha left as it was.
                Targets = HdrTargets(new ColorTargetState
                {
                    Format = HdrFormat,
                    Blend = modulate ? new BlendState
                    {
                        Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Dst, DstFactor = BlendFactor.Zero },
                        Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Zero, DstFactor = BlendFactor.One },
                    } : blend && family.WorldAdditive ? AdditiveBlend : blend ? new BlendState
                    {
                        Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.SrcAlpha, DstFactor = BlendFactor.OneMinusSrcAlpha },
                        Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.OneMinusSrcAlpha },
                    } : null,
                    WriteMask = ColorWriteMask.All,
                }, subSampled: blend ? !decal && family.MarksMoving : family.LeavesSubSampled,
                    // The solid surfaces leave what the ambient occlusion takes out; water and the blended don't.
                    occludable: !blend && family.Occludable),
            },
            DepthStencil = new DepthStencilState
            {
                Format = DepthFormat,
                DepthWriteEnabled = blend ? OptionalBool.False : OptionalBool.True,
                DepthCompare = CompareFunction.GreaterEqual,
                DepthBias = decal ? 2 : 0,
                DepthBiasSlopeScale = decal ? 1 : 0,
            },
        }, prepare);

    /// <summary>A family's cut-outs into the shadow, through their material's alpha.</summary>
    internal RenderPipeline WorldMaskedShadowPipeline(MaterialFamily family, BindGroupLayout material, string module, string vertex, int[] attributes,
        bool prepare) =>
        Compile(WorldKey($"{family.Name}-shadow-masked"), () =>
        {
            ShaderModule shader = device.CreateShaderModule(module);
            return new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [shadowViewLayout!, material, worldEmptyLayout!, worldInstanceLayout!], GroupsByDraw = worldLists }),
                Vertex = new VertexState { Module = shader, EntryPoint = vertex, Buffers = [WorldVertex.Layout(attributes), WorldInstanceLayout()] },
                Fragment = new FragmentState { Module = shader, EntryPoint = "fs_world_shadow_masked", Targets = [] },
                Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
                DepthStencil = CasterDepth(),
            };
        }, prepare);

    // A pipeline from the shared ones, compiled now if it isn't (or waited for if it's compiling); or, preparing, only
    // started compiling in the background, null until it's asked for.
    internal RenderPipeline Compile(string key, Func<RenderPipelineDescriptor> describe, bool prepare)
    {
        if (!prepare)
            return gpu.Pipeline(key, () => device.CreateRenderPipelineSync(describe()));
        gpu.Prepare(key, () => device.CreateRenderPipelineAsync(describe()));
        return null!;
    }

    /// <summary>
    /// Starts compiling a game's world pipelines in the background as its world is shown, so the first assets in don't
    /// wait for them on the UI thread (about two seconds for GTA V's, compiled one after another); and what else its
    /// world draws (GameModule.PrepareWorld).
    /// </summary>
    internal void PrepareWorld(GameModule game)
    {
        foreach (MaterialFamily family in FamiliesOf(game))
            family.CreateWorld(prepare: true);
        game.PrepareWorld(this);
    }

    /// <summary>Starts compiling every game's world pipelines (GpuDevice's warm-up).</summary>
    internal void PrepareWorlds()
    {
        foreach (GameModule game in Core.GameCatalog.Modules)
            PrepareWorld(game);
    }

    // RedFury's casters' depth: less or equal, pushed back by 2 and 2.5 times the slope, so surfaces don't shadow
    // themselves.
    private static DepthStencilState CasterDepth() => new()
    {
        Format = DepthFormat,
        DepthWriteEnabled = OptionalBool.True,
        DepthCompare = CompareFunction.LessEqual,
        DepthBias = 2,
        DepthBiasSlopeScale = 2.5f,
    };

    // A pass's world draws, into the colour targets or a cascade: its list of them, a run for each pipeline, or one by one.
    private void DrawWorldPass(RenderPassEncoder pass, int which)
    {
        if (worldInstanceLayout is null || listedAssets.Count == 0)
            return;
        bool shadow = which >= ShadowPass;
        pass.SetBindGroup(0, shadow ? shadowGroups[CascadeOf(which)] : sceneGroup);
        pass.SetBindGroup(2, shadow ? worldEmptyGroup! : lightGroup!);
        int drawn = 0;
        if (worldLists)
        {
            if (worldRuns[which].Count == 0)
                return;
            foreach (Buffer page in VertexPages.All)
                pass.Use(page, BufferUsage.Vertex);
            if (worldCopyPages is { } cloths)
                foreach (Buffer page in cloths.All)
                    pass.Use(page, BufferUsage.Vertex);
            foreach (Buffer page in IndexPages.All)
                pass.Use(page, BufferUsage.Index);
            foreach (Buffer page in StoragePages.All)
                pass.Use(page, BufferUsage.Storage);
            foreach (BindGroup material in worldRestless)
                pass.Use(material);
            foreach (var (pipeline, first, count) in worldRuns[which])
            {
                pass.SetPipeline(worldPipelines[pipeline]);
                pass.DrawList(worldCommandBuffer!, (ulong)first * (ulong)sizeof(DrawCommand), (uint)count);
                drawn += count;
            }
        }
        else
            foreach (WorldGpuAsset asset in listedAssets)
                if (HasPassInstances(asset, which))
                    drawn += DrawWorldAsset(pass, asset, which);
        if (shadow)
            worldShadowDraws += drawn;
        else
            worldViewDraws += drawn;
    }

    // An asset's draws in a pass, one by one; how many.
    private int DrawWorldAsset(RenderPassEncoder pass, WorldGpuAsset asset, int which)
    {
        WorldDraw[] draws = asset.Draws![Math.Min(which, ShadowPass)];
        if (draws.Length == 0)
            return 0;
        pass.SetBindGroup(1, worldEmptyGroup!);
        pass.SetBindGroup(3, asset.SourceGroup!);
        SetSlice(pass, 0, asset.Vertices!.Value);
        SetSlice(pass, 1, (which >= ShadowPass ? asset.ShadowInstances : asset.Instances)!.Value);
        SetIndexSlice(pass, asset.Indices!.Value);
        int current = -1, drawn = 0;
        foreach (WorldDraw draw in draws)
        {
            var (first, count) = LevelRange(asset, draw.Level, which);
            if (count == 0)
                continue;
            if (draw.Pipeline != current)
                pass.SetPipeline(worldPipelines[current = draw.Pipeline]);
            if (draw.Material is { } material)
                pass.SetBindGroup(1, material);
            pass.DrawIndexed(draw.IndexCount, count, draw.FirstIndex, 0, first);
            drawn++;
        }
        return drawn;
    }

    /// <summary>
    /// The placements in view, as RedFury draws them: the solid surfaces, each instanced over its level's placements;
    /// the decals over them, the same way, as each lies on its own placement, and GTA V's shore foam with them; then the
    /// water, over a copy of the scene behind it, the sky's cloud hat, and the other blended surfaces, one placement at a
    /// time, far to near. Returns the pass to go on with.
    /// </summary>
    private RenderPassEncoder DrawWorld(RenderPassEncoder pass, CommandEncoder encoder)
    {
        WorldPasses? passes = ShownPasses;
        if (listedAssets.Count == 0 || worldInstanceLayout is null)
            return passes?.DrawBeforeBlended(pass, encoder, depthCopied: false) ?? pass;
        DrawWorldPass(pass, OpaquePass);
        // Sub-sampled cut-outs put together before anything is drawn over them (RDR2's).
        foreach (MaterialFamily family in Families)
            if (family.CombinesInPass(world: true))
                pass = family.CombineInPass(pass, encoder);
        // The ambient occlusion over the solid surfaces, before the decals and the fog (ViewportRenderer.AmbientOcclusion.cs).
        if (AmbientOcclusion)
            pass = ApplyAmbientOcclusion(pass, encoder);
        DrawWorldPass(pass, DecalPass);
        // GTA V's shore foam on the ground, as the game's decal on the terrain: before the water, which covers it where
        // it's under the water, and the fog, which fogs it with the ground.
        if (worldShoreFoamDraws.Count > 0)
        {
            pass.SetBindGroup(0, sceneGroup);
            pass.SetBindGroup(2, lightGroup!);
            DrawBlended(pass, worldShoreFoamDraws);
        }
        // The game's fog over what's drawn so far (WorldPasses.DrawFog, where its game has one): the rest of
        // the pass reads the depth, which nothing after writes.
        bool fog = passes is { Fogs: true };
        // Or what the world's game lays over it (WorldPasses.DrawOverlay, such as an aerial perspective).
        bool aerial = !fog && passes is { Overlays: true };
        bool overlaid = fog || aerial;
        // The water over what's behind it, which it refracts and reflects: the pass ends while that's copied. With the
        // fog it ends here anyway, and the depth is copied for the cloud hats to fade against.
        bool depthCopied = false;
        bool water = worldWaterDraws.Count > 0 || passes is { HasOpenWater: true };
        if (water || worldRiverFoamDraws.Count > 0 || overlaid)
        {
            pass.End();
            if (water || worldRiverFoamDraws.Count > 0)
                CopyWaterBackground(encoder);
            else
                encoder.CopyTextureToTexture(new TexelCopyTextureInfo { Texture = hdrDepth!, Aspect = TextureAspect.DepthOnly },
                    new TexelCopyTextureInfo { Texture = waterDepth!, Aspect = TextureAspect.DepthOnly }, new Extent3D((uint)hdrWidth, (uint)hdrHeight, 1));
            depthCopied = true;
            if (fog)
                passes!.DrawBeforeFog(encoder);
            pass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = HdrAttachments(clear: false),
                DepthStencilAttachment = overlaid
                    ? new RenderPassDepthStencilAttachment { View = hdrDepthView!, DepthReadOnly = true }
                    : new RenderPassDepthStencilAttachment { View = hdrDepthView!, DepthLoadOp = LoadOp.Load, DepthStoreOp = StoreOp.Store },
            });
            if (fog)
                passes!.DrawFog(pass);
        }
        worldViewDraws += worldShoreFoamDraws.Count + worldWaterDraws.Count + worldRiverFoamDraws.Count + worldBlendedDraws.Count;
        // A new pass has nothing bound.
        pass.SetBindGroup(0, sceneGroup);
        pass.SetBindGroup(2, lightGroup!);
        DrawBlended(pass, worldWaterDraws);
        // What the game draws of its water over that (GTA V's open water near the camera, as the waves raise it); then the
        // rivers' foam over all of it.
        if (water)
            passes?.DrawWater(pass);
        DrawBlended(pass, worldRiverFoamDraws);
        // The game's overlay over the solid surfaces and the water, which writes no depth: it takes the haze of what's
        // under it.
        if (aerial)
        {
            passes!.DrawOverlay(pass);
            pass.SetBindGroup(0, sceneGroup);
            pass.SetBindGroup(2, lightGroup!);
        }
        // GTA V's cloud hats after the water, as the game draws them after its sky, before the other blended surfaces.
        if (passes is not null)
            pass = passes.DrawBeforeBlended(pass, encoder, depthCopied);
        DrawBlended(pass, worldBlendedDraws);
        return pass;
    }

    /// <summary>
    /// The game data of the water drawn this frame that is a <typeparamref name="T"/> (GTA V's water quads), each
    /// placement's once, with its surface's material, in the order they're drawn.
    /// </summary>
    private readonly HashSet<WorldGpuAsset> waterSeen = new(ReferenceEqualityComparer.Instance);

    internal void WaterDrawn<T>(List<(T Data, BindGroup Material)> into) where T : class
    {
        into.Clear();
        waterSeen.Clear();
        foreach (WorldBlendedDraw draw in worldWaterDraws)
            if (draw.Asset.GameData is T data && waterSeen.Add(draw.Asset))
                into.Add((data, draw.Mesh.Material));
    }

    // Blended surfaces one placement at a time, in the order given.
    private void DrawBlended(RenderPassEncoder pass, List<WorldBlendedDraw> draws)
    {
        RenderPipeline? current = null;
        WorldGpuAsset? boundAsset = null;
        BindGroup? boundMaterial = null;
        foreach (WorldBlendedDraw draw in draws)
        {
            if ((draw.Mesh.CullsBack ? draw.Mesh.Family.BlendedCulled : draw.Mesh.Family.Blended) is not { } blended)
                continue;
            if (blended != current)
            {
                pass.SetPipeline(blended);
                current = blended;
            }
            if (draw.Asset != boundAsset)
            {
                pass.SetBindGroup(3, draw.Asset.SourceGroup!);
                SetSlice(pass, 0, draw.Asset.Vertices!.Value);
                SetSlice(pass, 1, draw.Asset.Instances!.Value);
                SetIndexSlice(pass, draw.Asset.Indices!.Value);
                boundAsset = draw.Asset;
            }
            if (draw.Mesh.Material != boundMaterial)
            {
                pass.SetBindGroup(1, draw.Mesh.Material);
                boundMaterial = draw.Mesh.Material;
            }
            pass.DrawIndexed(draw.Mesh.Part.IndexCount, 1, draw.Mesh.Part.FirstIndex, 0, draw.Instance);
        }
    }
}
