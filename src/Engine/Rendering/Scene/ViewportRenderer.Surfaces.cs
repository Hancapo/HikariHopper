using System.Numerics;
using System.Runtime.CompilerServices;
using HikariHopper.Gpu;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;
using GameFormat = CommonFury.Textures.TextureFormat;

namespace HikariHopper.Rendering;

// Drawables: their surfaces drawn with their materials' families (MaterialFamily: each game's surfaces, terrain, fur
// grass, cables...) into the HDR target, solid parts first, then blended ones from far to near;
// ViewportRenderer.Lighting.cs lights and tone-maps them.
internal sealed unsafe partial class ViewportRenderer
{
    private static readonly BlendState AdditiveBlend = new()
    {
        Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.One },
        Alpha = new BlendComponent { Operation = BlendOperation.Max, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.One },
    };

    private readonly bool compressedTextures;
    private Sampler? surfaceSampler;
    private int anisotropy = Core.GraphicsSettings.DefaultAnisotropy;

    // What each material group was made with, to make it again with another surface sampler: the world's groups can't
    // be made from their materials again, as their textures' pixels are let go once they're up.
    private sealed record GroupMaking(BindGroupLayout Layout, BindGroupEntry[] Entries);
    private readonly ConditionalWeakTable<BindGroup, GroupMaking> groupMakings = new();
    // The materials shown, by index, to make their groups again with another sampler.
    private IReadOnlyList<SceneMaterial>? shownMaterials;

    /// <summary>
    /// The textures' anisotropic filtering, 1 (trilinear alone) to 16 (Core.GraphicsSettings.Anisotropies); a change
    /// makes the shown materials' groups again with the new sampler, from the textures and values they have, and the
    /// world's from what they bound.
    /// </summary>
    public int Anisotropy
    {
        get => anisotropy;
        set
        {
            value = Math.Clamp(value, 1, 16);
            if (value == anisotropy)
                return;
            anisotropy = value;
            if (surfaceSampler is not { } was)
                return;
            surfaceSampler = SurfaceSampler();
            RebuildMaterialGroups();
            ResampleWorldGroups(was, surfaceSampler);
        }
    }

    // A material's group, remembered as made (groupMakings).
    internal BindGroup MaterialBindGroup(BindGroupDescriptor descriptor)
    {
        BindGroup group = device.CreateBindGroup(descriptor);
        groupMakings.AddOrUpdate(group, new GroupMaking(descriptor.Layout, descriptor.Entries));
        return group;
    }

    // The group made again with another sampler where it binds the one given; itself where it doesn't.
    private BindGroup Resampled(BindGroup group, Sampler from, Sampler to)
    {
        if (!groupMakings.TryGetValue(group, out GroupMaking? making) || !making.Entries.Any(entry => ReferenceEquals(entry.Sampler, from)))
            return group;
        return MaterialBindGroup(new BindGroupDescriptor
        {
            Layout = making.Layout,
            Entries = [.. making.Entries.Select(entry => ReferenceEquals(entry.Sampler, from) ? entry with { Sampler = to } : entry)],
        });
    }

    // Repeating, trilinear, at the anisotropy asked for.
    private Sampler SurfaceSampler() => device.CreateSampler(new SamplerDescriptor
    {
        AddressModeU = AddressMode.Repeat,
        AddressModeV = AddressMode.Repeat,
        AddressModeW = AddressMode.Repeat,
        MagFilter = FilterMode.Linear,
        MinFilter = FilterMode.Linear,
        MipmapFilter = MipmapFilterMode.Linear,
        LodMinClamp = 0,
        LodMaxClamp = 32,
        MaxAnisotropy = (ushort)anisotropy,
    });
    private Sampler? paletteSampler;
    private TextureView? white;
    // What a _reflect shader reads where it has no environment of its kind: nothing, as a sphere map and as a cube.
    private TextureView? noEnvironment, noEnvironmentCube;
    private TextureView? missing;
    private TextureView? flat;
    // A missing second diffuse layer lays nothing over the paint.
    private TextureView? clear;
    private readonly Dictionary<DictionaryTexture, TextureView?> textures = new(ReferenceEqualityComparer.Instance);
    // Each uploaded texture's GPU texture, and its sRGB view, for the colour slots of RDR2's material.
    private readonly Dictionary<DictionaryTexture, HikariHopper.Gpu.Texture> uploadedOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DictionaryTexture, TextureView?> srgbViews = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<HikariHopper.Gpu.Texture> uploaded = new(ReferenceEqualityComparer.Instance);
    private Buffer? surfaceVertices;
    private Buffer? surfaceIndices;
    // Fringe: cut-out hair's material again, blended, for its second pass.
    // Culled: blended with its back culled (glass).
    private (SurfacePart Part, BindGroup Material, AlphaMode Mode, MaterialFamily Family, BindGroup? Fringe, bool Culled)[] surfaceParts = [];
    // Which of the parts are drawn: at first each drawable's most detailed level.
    private bool[] partsShown = [];
    // Which are night-only geometry (SceneMaterial.NightOnly), cast into the shadow only by night.
    private bool[] partNightOnly = [];
    private readonly List<Buffer> materialBuffers = [];
    // Each material's uniforms, and hair's second pass's, by material: what an edit of its values writes to.
    private Buffer[] materialUniforms = [];
    private Buffer?[] fringeUniforms = [];

    private void CreateSurfacePipelines()
    {
        surfaceSampler = SurfaceSampler();
        // A palette's texels are colours apart: each is read whole, and its edges don't wrap.
        paletteSampler = device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.ClampToEdge,
            AddressModeV = AddressMode.ClampToEdge,
            AddressModeW = AddressMode.ClampToEdge,
            MagFilter = FilterMode.Nearest,
            MinFilter = FilterMode.Nearest,
            MipmapFilter = MipmapFilterMode.Nearest,
            LodMinClamp = 0,
            LodMaxClamp = 32,
            MaxAnisotropy = 1,
        });
        // What a material without a map reads: white for diffuse and specular, a flat normal; a colour map it names but
        // that wasn't found reads a magenta and black checkerboard, so it stands out.
        white = Solid(255, 255, 255, 255);
        missing = Checker();
        flat = Solid(128, 128, 255, 255);
        clear = Solid(0, 0, 0, 0);
        noEnvironment = Solid(0, 0, 0, 255);
        noEnvironmentCube = SolidCube(0, 0, 0, 255);

        // The families whose pipelines are made with the renderer (GTA V's), so its drawables don't wait for them.
        foreach (MaterialFamily family in Families)
            if (family.ViewerWithRenderer)
                family.CreateViewer();
    }

    // The surface vertex's attributes, each at its location, as the viewer's surface pipelines read them (SurfaceVertex).
    private static readonly VertexAttribute[] SurfaceAttributes =
    [
        new VertexAttribute { ShaderLocation = 0, Offset = 0, Format = VertexFormat.Float32x3 },
        new VertexAttribute { ShaderLocation = 1, Offset = 12, Format = VertexFormat.Float32x3 },
        new VertexAttribute { ShaderLocation = 2, Offset = 24, Format = VertexFormat.Float32x4 },
        new VertexAttribute { ShaderLocation = 3, Offset = 40, Format = VertexFormat.Float32x2 },
        new VertexAttribute { ShaderLocation = 4, Offset = 48, Format = VertexFormat.Float32x2 },
        new VertexAttribute { ShaderLocation = 5, Offset = 56, Format = VertexFormat.Unorm8x4 },
        new VertexAttribute { ShaderLocation = 6, Offset = 60, Format = VertexFormat.Unorm8x4 },
        new VertexAttribute { ShaderLocation = 7, Offset = 64, Format = VertexFormat.Float32x2 },
    ];

    // The surface vertex with the attributes at the locations given; every one, without.
    private static VertexBufferLayout SurfaceVertexLayout(int[]? locations = null) => new()
    {
        ArrayStride = SurfaceVertex.Size,
        Attributes = locations is null ? SurfaceAttributes : [.. locations.Select(location => SurfaceAttributes[location])],
    };

    /// <summary>
    /// One of a family's viewer pipelines (MaterialFamily.CreateViewer): its parts drawn with the entry points named
    /// for <paramref name="name"/> (vs_name and fs_name; into the reflection map, vs_name_paraboloid and
    /// fs_name_reflected), culled or not, blended or not, modulating what's under them; solid, leaving their sub-sampled
    /// alpha where <paramref name="subSampled"/>.
    /// </summary>
    internal RenderPipeline ViewerSurfacePipeline(string name, Lazy<ShaderModule> shader, BindGroupLayout material, CullMode cull, bool blend,
        bool reflected = false, bool modulate = false, bool subSampled = false, string? variant = null, bool additive = false) =>
        gpu.Pipeline($"{variant ?? name}/{cull}/{blend}/{reflected}/{(additive ? "add/" : "")}{(modulate ? "modulate/" : "")}{viewFormat}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor
            {
                BindGroupLayouts = reflected ? [sceneLayout, material, lightLayout!, reflectionViewLayout!] : [sceneLayout, material, lightLayout!],
            }),
            Vertex = new VertexState
            {
                Module = shader.Value,
                EntryPoint = reflected ? $"vs_{name}_paraboloid" : $"vs_{name}",
                Buffers = [SurfaceVertexLayout()],
            },
            // The games' triangles face the camera when wound counter-clockwise.
            Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, FrontFace = FrontFace.CCW, CullMode = cull },
            Fragment = new FragmentState
            {
                Module = shader.Value,
                EntryPoint = reflected ? $"fs_{name}_reflected" : $"fs_{name}",
                Targets = ViewTargets(new ColorTargetState
                {
                    // Linear HDR with coverage, for the tone map.
                    Format = HdrFormat,
                    Blend = modulate ? new BlendState
                    {
                        Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Dst, DstFactor = BlendFactor.Zero },
                        Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Zero, DstFactor = BlendFactor.One },
                    } : additive ? AdditiveBlend : blend ? new BlendState
                    {
                        Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.SrcAlpha, DstFactor = BlendFactor.OneMinusSrcAlpha },
                        Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.OneMinusSrcAlpha },
                    } : null,
                    WriteMask = ColorWriteMask.All,
                }, reflected, subSampled: !blend && subSampled),
            },
            DepthStencil = new DepthStencilState
            {
                Format = DepthFormat,
                DepthWriteEnabled = blend ? OptionalBool.False : OptionalBool.True,
                // The main view's depth is reversed; the reflection map's is the distance.
                DepthCompare = reflected ? CompareFunction.LessEqual : CompareFunction.GreaterEqual,
            },
        }));

    /// <summary>
    /// A family's cut-outs into a cascade of the sun's shadow in the viewer, each through its material: its depth where
    /// its alpha test keeps it, from the shader <paramref name="module"/>, its vertex reading the attributes at
    /// <paramref name="attributes"/>.
    /// </summary>
    internal RenderPipeline ViewerMaskedShadowPipeline(string key, string module, string vertex, string fragment, BindGroupLayout material,
        int[] attributes) =>
        gpu.Pipeline($"{key}/{viewFormat}", () =>
        {
            ShaderModule shader = device.CreateShaderModule(module);
            return device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [shadowViewLayout!, material] }),
                Vertex = new VertexState { Module = shader, EntryPoint = vertex, Buffers = [SurfaceVertexLayout(attributes)] },
                Fragment = new FragmentState { Module = shader, EntryPoint = fragment, Targets = [] },
                Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
                DepthStencil = new DepthStencilState { Format = DepthFormat, DepthWriteEnabled = OptionalBool.True, DepthCompare = CompareFunction.Less },
            });
        });

    /// <summary>The family the model viewer draws a material with: the first to claim it there, else the fallback.</summary>
    /// <exception cref="NotSupportedException">No game's family draws it.</exception>
    internal MaterialFamily ViewerFamilyOf(SceneMaterial material)
    {
        MaterialFamily? fallback = null;
        foreach (MaterialFamily family in Families)
        {
            if (family.ClaimsInViewer(material))
            {
                family.CreateViewer();
                return family;
            }
            if (family.ViewerFallback)
                fallback ??= family;
        }
        if (fallback is null)
            throw new NotSupportedException($"No family draws the material {material.Shader}.");
        fallback.CreateViewer();
        return fallback;
    }

    /// <summary>A shown material's values in a uniform buffer of its own, let go with the drawable.</summary>
    internal Buffer MaterialBuffer(int bytes, ReadOnlySpan<byte> values)
    {
        Buffer uniforms = device.CreateBuffer(new BufferDescriptor { Size = (ulong)bytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        materialBuffers.Add(uniforms);
        queue.WriteBuffer(uniforms, 0, values);
        return uniforms;
    }

    // What a family's material groups read: the surface sampler, at the anisotropy asked for; the palettes' sampler; and
    // what a material reads where it has no map: a magenta and black checkerboard for a colour map it names that wasn't
    // found, no environment as a sphere map and as a cube.
    internal Sampler MaterialSampler => surfaceSampler!;
    internal Sampler PaletteSampler => paletteSampler!;
    internal TextureView Missing => missing!;
    internal TextureView NoEnvironment => noEnvironment!;
    internal TextureView NoEnvironmentCube => noEnvironmentCube!;

    /// <summary>Draws only the drawable's parts marked true, one flag per <see cref="DrawableScene.Parts"/>.</summary>
    public void ShowParts(IReadOnlyList<bool> shown)
    {
        if (shown.Count == partsShown.Length)
            for (int i = 0; i < shown.Count; i++)
                partsShown[i] = shown[i];
    }

    /// <summary>Shows a drawable's surfaces in place of anything before; null shows none.</summary>
    public void Show(DrawableScene? drawable)
    {
        Show((ViewportMesh?)null);
        if (drawable is null || drawable.Indices.Length == 0)
            return;
        origin = drawable.Origin;
        modelLights = drawable.Lights;
        modelLightRules = drawable.LightRules;
        modelLit = null;
        surfaceVertices = Upload((ReadOnlySpan<SurfaceVertex>)drawable.Vertices, SurfaceVertex.Size);
        surfaceIndices = Upload((ReadOnlySpan<uint>)drawable.Indices, sizeof(uint), BufferUsage.Index);
        ShowModelCloth(drawable);
        var groups = new BindGroup[drawable.Materials.Count];
        var fringes = new BindGroup?[drawable.Materials.Count];
        var families = new MaterialFamily[drawable.Materials.Count];
        materialUniforms = new Buffer[groups.Length];
        fringeUniforms = new Buffer?[groups.Length];
        for (int i = 0; i < groups.Length; i++)
        {
            SceneMaterial material = drawable.Materials[i];
            MaterialFamily family = families[i] = ViewerFamilyOf(material);
            materialUniforms[i] = MaterialBuffer(family.UniformBytes, family.ViewerUniforms(material));
            groups[i] = family.Group(material, materialUniforms[i], 0);
            // What's drawn again, blended, for what isn't solid (GTA V's hair).
            if (family.ViewerFringe(material) is { } values)
            {
                Buffer fringe = MaterialBuffer(family.UniformBytes, System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()));
                fringeUniforms[i] = fringe;
                fringes[i] = family.Group(material, fringe, 0);
            }
        }
        // Each drawn as its family says: decals blend over what they lie on; terrain is always solid, and so is fur,
        // which cuts its own shells out; cables blend.
        surfaceParts = [.. drawable.Parts.Select(part =>
        {
            SceneMaterial material = drawable.Materials[part.Material];
            MaterialFamily family = families[part.Material];
            return (part, groups[part.Material], family.ViewerMode(material), family, fringes[part.Material], family.ViewerCullsBack(material));
        })];
        partsShown = [.. drawable.Parts.Select(part => part.Primary)];
        partNightOnly = [.. drawable.Parts.Select(part => drawable.Materials[part.Material].NightOnly)];
        shownMaterials = drawable.Materials;
        FitShadow(Math.Max(drawable.Box.Size.Length() / 2, .25f));
        ThrowIfFailed();
    }

    // Hair's second pass: its uniforms, blended.
    // Each material's group (and hair's second pass's) made again, as after a change of sampler: from the same
    // textures, reading the same uniform buffers, so edited values stay.
    private void RebuildMaterialGroups()
    {
        if (shownMaterials is not { } materials || materials.Count != materialUniforms.Length)
            return;
        var groups = new BindGroup[materials.Count];
        var fringes = new BindGroup?[materials.Count];
        for (int i = 0; i < materials.Count; i++)
        {
            SceneMaterial material = materials[i];
            MaterialFamily family = ViewerFamilyOf(material);
            groups[i] = family.Group(material, materialUniforms[i], 0);
            if (fringeUniforms[i] is { } fringe)
                fringes[i] = family.Group(material, fringe, 0);
        }
        surfaceParts = [.. surfaceParts.Select(p => (p.Part, groups[p.Part.Material], p.Mode, p.Family, fringes[p.Part.Material], p.Culled))];
    }

    /// <summary>
    /// Draws a material with its uniforms as <paramref name="material"/> has them now, after its values were edited: its
    /// textures and how it blends stay as they were shown.
    /// </summary>
    public void UpdateMaterial(int index, SceneMaterial material)
    {
        if (index < 0 || index >= materialUniforms.Length)
            return;
        queue.WriteBuffer(materialUniforms[index], 0, ViewerFamilyOf(material).ViewerUniforms(material));
        if (fringeUniforms[index] is { } fringe && ViewerFamilyOf(material).ViewerFringe(material) is { } values)
            queue.WriteBuffer(fringe, 0, (ReadOnlySpan<float>)values);
    }

    private void ClearSurfaces()
    {
        // The GPU memory goes now, not whenever the handles are collected.
        surfaceVertices?.Destroy();
        surfaceIndices?.Destroy();
        foreach (Buffer buffer in materialBuffers)
            buffer.Destroy();
        materialBuffers.Clear();
        materialUniforms = [];
        fringeUniforms = [];
        shownMaterials = null;
        surfaceVertices = surfaceIndices = null;
        ShowModelCloth(null);
        Animate(null);
        ShowOverlays([]);
        ShowSolid([]);
        ShowBones([]);
        shadowRadius = 0;
        surfaceParts = [];
        partsShown = [];
        partNightOnly = [];
        partsPicked = [];
        foreach (HikariHopper.Gpu.Texture texture in uploaded)
            texture.Destroy();
        uploaded.Clear();
        textures.Clear();
        uploadedOf.Clear();
        srgbViews.Clear();
    }

    // In the main view (with the frame's encoder), the pass goes on after RDR2's sub-sampled cut-outs are put together,
    // between what's solid and what blends; the pass to go on with is returned.
    private RenderPassEncoder DrawSurfaces(RenderPassEncoder pass, bool reflected = false, CommandEncoder? encoder = null)
    {
        if (surfaceVertices is null || surfaceIndices is null || surfaceParts.Length == 0)
            return pass;
        pass.SetVertexBuffer(0, surfaceVertices);
        pass.SetIndexBuffer(surfaceIndices, IndexFormat.Uint32);
        // Solid parts cull their backs, as in the game; masked ones (leaves, fences) are seen from both sides, but for the
        // trees, which cull theirs. Each is drawn only into the passes its model's mask names (a tree's shadow proxy,
        // into none of these).
        for (int i = 0; i < surfaceParts.Length; i++)
        {
            var (part, group, mode, family, _, culled) = surfaceParts[i];
            if (mode != AlphaMode.Blend && partsShown[i] && Drawn(part, reflected))
            {
                pass.SetPipeline(part.TwoSided && !reflected && family.ViewDoubleSided is { } both ? both
                    : family.ViewerSolid(shownMaterials![part.Material], mode, culled, reflected));
                pass.SetBindGroup(1, group);
                // Fur: one instance a shell.
                pass.DrawIndexed(part.IndexCount, family.ViewerInstances, part.FirstIndex, part.BaseVertex, 0);
            }
        }
        // Sub-sampled cut-outs put together before anything is drawn over them (RDR2's).
        if (encoder is { } frame)
            foreach (MaterialFamily family in Families)
                if (family.CombinesInPass(world: false))
                {
                    pass = family.CombineInPass(pass, frame);
                    pass.SetVertexBuffer(0, surfaceVertices);
                    pass.SetIndexBuffer(surfaceIndices, IndexFormat.Uint32);
                }
        // Then what blends, furthest first: blended parts, and hair's second pass, which keeps the depth its first wrote
        // where it is solid and blends the rest in by its alpha, so hair covers a pixel as much as its alpha says, as the
        // game's noise-dropped hair does once its TAA has averaged it.
        // Cables among them, but not into the reflection map. Glass culls its back, as in the game, but into the
        // reflection map, whose paraboloid mirrors the winding.
        Vector3 eye = Camera.Eye - origin;
        // decal_normal_only multiplies the frame, and is left out of the reflection map.
        foreach (var (part, group, family, culled) in surfaceParts.Where((p, i) => (p.Mode == AlphaMode.Blend || p.Fringe is not null) && partsShown[i]
                && Drawn(p.Part, reflected) && !(reflected && !p.Family.BlendsReflected) && !(reflected && Modulates(p.Part)))
            .OrderByDescending(p => Vector3.DistanceSquared(p.Part.Center, eye)).Select(p => (p.Part, p.Fringe ?? p.Material, p.Family, p.Culled)))
        {
            pass.SetPipeline(family.ViewerBlended(shownMaterials![part.Material], Modulates(part), culled, reflected));
            pass.SetBindGroup(1, group);
            pass.DrawIndexed(part.IndexCount, 1, part.FirstIndex, part.BaseVertex, 0);
        }
        return pass;
    }

    // Whether a part is a decal multiplied over the frame (SceneMaterial.Modulates).
    private bool Modulates(SurfacePart part) => shownMaterials is { } materials && part.Material < materials.Count && materials[part.Material].Modulates;

    // Whether a part's model is drawn into the main view, or into the reflection map, by its render mask.
    internal static bool Drawn(SurfacePart part, bool reflected) =>
        reflected ? part.Reflected : part.Shown;

    /// <summary>The size of the missing-texture checkerboard, and how many of its squares cross a texture.</summary>
    internal const int CheckerSize = 64, CheckerSquares = 4;

    /// <summary>
    /// The missing-texture checkerboard: magenta and black squares, four across a texture, with every mip, the small
    /// ones the two mixed, so it reads as a checkerboard close up and a dark magenta far off, without shimmering.
    /// </summary>
    internal static byte[][] CheckerMips()
    {
        var mips = new List<byte[]>();
        for (int size = CheckerSize; size >= 1; size /= 2)
        {
            int square = size / CheckerSquares;
            var pixels = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    bool magenta = square == 0 || (x / square + y / square) % 2 == 0;
                    byte level = square == 0 ? (byte)128 : magenta ? (byte)255 : (byte)0;
                    int at = (y * size + x) * 4;
                    (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (level, 0, level, 255);
                }
            mips.Add(pixels);
        }
        return [.. mips];
    }

    private TextureView Checker()
    {
        byte[][] mips = CheckerMips();
        HikariHopper.Gpu.Texture texture = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(CheckerSize, CheckerSize, 1),
            Format = TextureFormat.RGBA8Unorm,
            MipLevelCount = (uint)mips.Length,
            SampleCount = 1,
        });
        for (int level = 0; level < mips.Length; level++)
        {
            uint size = (uint)(CheckerSize >> level);
            var copy = new TexelCopyTextureInfo { Texture = texture, MipLevel = (uint)level, Aspect = TextureAspect.All };
            var layout = new TexelCopyBufferLayout { BytesPerRow = 4 * size, RowsPerImage = size };
            queue.WriteTexture(copy, (ReadOnlySpan<byte>)mips[level], layout, new Extent3D(size, size, 1));
        }
        return texture.CreateView();
    }

    internal TextureView Solid(byte r, byte g, byte b, byte a)
    {
        HikariHopper.Gpu.Texture texture = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(1, 1, 1),
            Format = TextureFormat.RGBA8Unorm,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        var copy = new TexelCopyTextureInfo { Texture = texture, Aspect = TextureAspect.All };
        var layout = new TexelCopyBufferLayout { BytesPerRow = 4, RowsPerImage = 1 };
        var size = new Extent3D(1, 1, 1);
        queue.WriteTexture(copy, (ReadOnlySpan<byte>)[r, g, b, a], layout, size);
        return texture.CreateView();
    }

    // One colour on each face of a cube.
    private TextureView SolidCube(byte r, byte g, byte b, byte a)
    {
        HikariHopper.Gpu.Texture texture = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(1, 1, 6),
            Format = TextureFormat.RGBA8Unorm,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        var copy = new TexelCopyTextureInfo { Texture = texture, Aspect = TextureAspect.All };
        var layout = new TexelCopyBufferLayout { BytesPerRow = 4, RowsPerImage = 1 };
        queue.WriteTexture(copy, (ReadOnlySpan<byte>)[r, g, b, a, r, g, b, a, r, g, b, a, r, g, b, a, r, g, b, a, r, g, b, a], layout, new Extent3D(1, 1, 6));
        return ShapedView(texture);
    }

    /// <summary>A game texture's GPU texture viewed as the shaders read it: a cube's six layers as a cube.</summary>
    private static TextureView ShapedView(HikariHopper.Gpu.Texture texture) => texture.GetDepthOrArrayLayers() == 6
        ? texture.CreateView(new TextureViewDescriptor
        {
            Format = texture.GetFormat(),
            Dimension = TextureViewDimension.Cube,
            MipLevelCount = texture.GetMipLevelCount(),
            ArrayLayerCount = 6,
            Aspect = TextureAspect.All,
        })
        : texture.CreateView();

    /// <summary>
    /// A game image on the GPU, uploaded once per scene; null when its format or shape can't be drawn, a cube among
    /// them (<see cref="CubeView"/>).
    /// </summary>
    internal TextureView? View(DictionaryTexture? texture) => texture is { Shape.Dimension: CommonFury.Textures.TextureDimension.Cube } ? null : Uploaded(texture);

    /// <summary>A game cube on the GPU, as <see cref="View"/> has an image; null for anything else.</summary>
    internal TextureView? CubeView(DictionaryTexture? texture) => texture is { Shape.Dimension: CommonFury.Textures.TextureDimension.Cube } ? Uploaded(texture) : null;

    private TextureView? Uploaded(DictionaryTexture? texture)
    {
        if (texture is null)
            return null;
        if (textures.TryGetValue(texture, out TextureView? known))
            return known;
        TextureView? view = Upload(texture);
        textures[texture] = view;
        return view;
    }

    private TextureView? Upload(DictionaryTexture source)
    {
        if (CreateTexture(source) is not var (texture, block))
            return null;
        for (int level = 0; level < source.MipCount; level++)
            WriteLevel(source, texture, block, level);
        return Register(source, texture);
    }

    /// <summary>
    /// A game texture's GPU texture, made but not written, and its formats' block size; null when its format or shape
    /// can't be drawn.
    /// </summary>
    internal (HikariHopper.Gpu.Texture Texture, int Block)? CreateTexture(DictionaryTexture source)
    {
        // The shaders read texels as stored (albedo is squared by the lighting, as in the game), so sRGB formats are
        // read through their plain counterparts.
        (TextureFormat format, int block)? mapped = source.Format switch
        {
            GameFormat.BC1Unorm or GameFormat.BC1UnormSrgb => (TextureFormat.BC1RGBAUnorm, 4),
            GameFormat.BC2Unorm or GameFormat.BC2UnormSrgb => (TextureFormat.BC2RGBAUnorm, 4),
            GameFormat.BC3Unorm or GameFormat.BC3UnormSrgb => (TextureFormat.BC3RGBAUnorm, 4),
            GameFormat.BC4Unorm => (TextureFormat.BC4RUnorm, 4),
            GameFormat.BC5Unorm => (TextureFormat.BC5RGUnorm, 4),
            GameFormat.BC6HUf16 => (TextureFormat.BC6HRGBUfloat, 4),
            GameFormat.BC7Unorm or GameFormat.BC7UnormSrgb => (TextureFormat.BC7RGBAUnorm, 4),
            GameFormat.R8G8B8A8Unorm or GameFormat.R8G8B8A8UnormSrgb => (TextureFormat.RGBA8Unorm, 1),
            GameFormat.B8G8R8A8Unorm or GameFormat.B8G8R8A8UnormSrgb or GameFormat.B8G8R8X8Unorm or GameFormat.B8G8R8X8UnormSrgb => (TextureFormat.BGRA8Unorm, 1),
            GameFormat.R8G8Unorm => (TextureFormat.RG8Unorm, 1),
            GameFormat.R8Unorm => (TextureFormat.R8Unorm, 1),
            GameFormat.A8Unorm => (TextureFormat.A8Unorm, 1),
            _ => null,
        };
        // A plain image, or a cube (a _cubemap_reflect shader's environment), its faces six layers.
        bool cube = source.Shape.Dimension == CommonFury.Textures.TextureDimension.Cube && source.Width == source.Height;
        if (mapped is not var (format, block) || source.Shape.Dimension != CommonFury.Textures.TextureDimension.TwoD && !cube || source.Shape.ArraySize != 1
            || source.Width <= 0 || source.Height <= 0 || source.Width % block != 0 || source.Height % block != 0 || (block > 1 && !compressedTextures))
            return null;
        // Viewable as sRGB too, where the format has a variant: a material may read its colours so (RDR2's does).
        TextureFormat? srgb = SrgbOf(format);
        HikariHopper.Gpu.Texture texture = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)source.Width, (uint)source.Height, cube ? 6u : 1u),
            Format = format,
            MipLevelCount = (uint)source.MipCount,
            SampleCount = 1,
            ViewFormats = srgb is { } variant ? [variant] : [],
        });
        return (texture, block);
    }

    /// <summary>One mip level of a game texture into its GPU texture; how many bytes that was.</summary>
    internal long WriteLevel(DictionaryTexture source, HikariHopper.Gpu.Texture texture, int block, int level)
    {
        long bytes = 0;
        for (int first = 0; ;)
        {
            var (written, done, rows) = WriteRows(source, texture, block, level, first, int.MaxValue);
            bytes += written;
            first += rows;
            if (done)
                return bytes;
        }
    }

    /// <summary>
    /// Rows of one mip level (rows of blocks, for a compressed format) into its GPU texture, from <paramref name="first"/>
    /// at most <paramref name="rows"/>, within one face of a cube (its faces' rows one after another): how many bytes
    /// that was, whether the level is done, and how many rows.
    /// </summary>
    private (long Bytes, bool Done, int Rows) WriteRows(DictionaryTexture source, HikariHopper.Gpu.Texture texture, int block, int level, int first, int rows)
    {
        int faces = source.Shape.Faces;
        CommonFury.Textures.TextureSubresource part = source.Surface.GetSubresource(level);
        // A mip smaller than a block is still a whole block.
        uint width = (uint)((part.Mip.Width + block - 1) / block * block), height = (uint)((part.Mip.Height + block - 1) / block * block);
        int total = (int)height / block, pitch = part.Mip.RowPitch;
        int face = first / total, start = first % total;
        int count = Math.Min(rows, total - start);
        var copy = new TexelCopyTextureInfo
        {
            Texture = texture,
            MipLevel = (uint)level,
            Origin = new Origin3D(0, (uint)(start * block), (uint)face),
            Aspect = TextureAspect.All,
        };
        var layout = new TexelCopyBufferLayout { BytesPerRow = (uint)pitch, RowsPerImage = (uint)count };
        var size = new Extent3D(width, (uint)(count * block), 1);
        ReadOnlySpan<byte> data = source.Surface.GetEncodedSlice(level, 0, face).Span.Slice(start * pitch, count * pitch);
        queue.WriteTexture(copy, data, layout, size);
        return (data.Length, first + count == total * faces, count);
    }

    /// <summary>The bytes a row of a game texture's mip level holds (a row of blocks, for a compressed format).</summary>
    private static int RowBytes(DictionaryTexture source, int level) => source.Surface.GetSubresource(level).Mip.RowPitch;

    // A format's sRGB variant, where it has one.
    private static TextureFormat? SrgbOf(TextureFormat format) => format switch
    {
        TextureFormat.BC1RGBAUnorm => TextureFormat.BC1RGBAUnormSrgb,
        TextureFormat.BC2RGBAUnorm => TextureFormat.BC2RGBAUnormSrgb,
        TextureFormat.BC3RGBAUnorm => TextureFormat.BC3RGBAUnormSrgb,
        TextureFormat.BC7RGBAUnorm => TextureFormat.BC7RGBAUnormSrgb,
        TextureFormat.RGBA8Unorm => TextureFormat.RGBA8UnormSrgb,
        TextureFormat.BGRA8Unorm => TextureFormat.BGRA8UnormSrgb,
        _ => null,
    };

    /// <summary>A texture read as sRGB, decoded to linear as it's sampled; as stored where its format has no sRGB variant.</summary>
    internal TextureView? SrgbView(DictionaryTexture? texture)
    {
        if (View(texture) is not { } plain)
            return null;
        if (srgbViews.TryGetValue(texture!, out TextureView? known))
            return known;
        HikariHopper.Gpu.Texture gpuTexture = uploadedOf[texture!];
        TextureView view = SrgbOf(gpuTexture.GetFormat()) is { } srgb
            ? gpuTexture.CreateView(new TextureViewDescriptor
            {
                Format = srgb,
                Dimension = TextureViewDimension.D2,
                BaseMipLevel = 0,
                MipLevelCount = gpuTexture.GetMipLevelCount(),
                BaseArrayLayer = 0,
                ArrayLayerCount = 1,
                Aspect = TextureAspect.All,
            })
            : plain;
        srgbViews[texture!] = view;
        return view;
    }

    /// <summary>A written texture, kept for the scene (or the world) and viewed.</summary>
    private TextureView Register(DictionaryTexture source, HikariHopper.Gpu.Texture texture)
    {
        uploaded.Add(texture);
        uploadedOf[source] = texture;
        return ShapedView(texture);
    }
}
