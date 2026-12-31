using HikariHopper.Gpu;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

/// <summary>
/// How a world's surface of a family is drawn, as its family reads it from the surface's material: blended, cut out or
/// solid; from both sides; as a decal over what it lies on (modulating it); only by night; with its back culled when
/// blended or cut out (glass and trees); its water foams' over-water and on-ground buckets; and whether it may leave
/// sub-sampled alpha.
/// </summary>
internal readonly record struct WorldMeshStyle(AlphaMode Mode, bool DoubleSided = false, bool Decal = false, bool NightOnly = false,
    bool CullsBack = false, bool Modulates = false, bool OverWater = false, bool OnGround = false, bool SubSampled = false);

/// <summary>Makes one of a family's world pipelines: culled or not, blended or not, as a decal, modulating what's under it.</summary>
internal delegate RenderPipeline WorldPipelineMaker(CullMode cull, bool blend, bool decal = false, bool modulate = false);

/// <summary>
/// A kind of surface a game draws its models and its world with, made with each renderer by its game's module
/// (GameModule.CreateMaterialFamilies): which materials are its, their material group's layout, values and group, how
/// a surface of it is drawn, and its pipelines, drawn, cast and picked, in the world and in the model viewer. The
/// renderer asks each game's families in turn which one a material is (ViewportRenderer.FamilyOf, ViewerFamilyOf), and
/// draws a surface with its family's pipelines.
/// </summary>
internal abstract class MaterialFamily(ViewportRenderer renderer)
{
    protected ViewportRenderer Renderer { get; } = renderer;

    /// <summary>Its name in the pipelines' keys.</summary>
    internal abstract string Name { get; }

    /// <summary>Whether a material is drawn with this family (the families of a game are asked in order).</summary>
    internal abstract bool Claims(SceneMaterial material);

    /// <summary>Its material group's layout.</summary>
    internal abstract BindGroupLayout Layout { get; }

    /// <summary>The bytes of a material's values in the uniform pages.</summary>
    internal abstract int UniformBytes { get; }

    /// <summary>
    /// How many copies of each surface it draws (fur's shells): each with its own values and group, the first alone
    /// casting.
    /// </summary>
    internal virtual int Copies => 1;

    /// <summary>A material's values, for the copy <paramref name="copy"/> of its surfaces.</summary>
    internal abstract ReadOnlySpan<byte> Uniforms(SceneMaterial material, int copy);

    /// <summary>A material's group, its values read from <paramref name="uniforms"/> at <paramref name="offset"/>.</summary>
    internal abstract BindGroup Group(SceneMaterial material, Buffer uniforms, ulong offset);

    /// <summary>The textures a material binds, uploaded with its asset.</summary>
    internal abstract IEnumerable<DictionaryTexture?> Textures(SceneMaterial material);

    /// <summary>How a surface with a material is drawn; <paramref name="tree"/> for a tree's model.</summary>
    internal abstract WorldMeshStyle Style(SceneMaterial material, bool tree);

    /// <summary>Water: blended after the copy of the scene behind it, and never picked.</summary>
    internal virtual bool Water => false;

    /// <summary>Blended surfaces that add light over the world in premultiplied colour.</summary>
    internal virtual bool WorldAdditive => false;

    // Its world shaders: the module, its entry points, and the fragment its blended surfaces take.
    protected abstract string WorldModule { get; }

    internal abstract string WorldVertex { get; }

    internal abstract string WorldFragment { get; }

    internal virtual string BlendedFragment => WorldFragment;

    /// <summary>
    /// Whether its solid surfaces write the second target: their sub-sampled alpha, or whether they sway, for the temporal
    /// anti-aliasing.
    /// </summary>
    internal virtual bool LeavesSubSampled => false;

    /// <summary>
    /// Whether what's blended of it moves by itself (water), which its fragment then says in the second target, for the
    /// temporal anti-aliasing.
    /// </summary>
    internal virtual bool MarksMoving => false;

    /// <summary>Whether its solid surfaces leave what the ambient occlusion takes out.</summary>
    internal virtual bool Occludable => false;

    /// <summary>The shader its cut-outs cast through, with their material: its module, vertex entry and the vertex's attributes; none for none.</summary>
    protected virtual (string Module, string Vertex, int[] Attributes)? MaskedCaster => null;

    // Its pipelines into the world's view (null until made, and while only compiling).
    internal RenderPipeline? Solid { get; private protected set; }
    internal RenderPipeline? Unculled { get; private protected set; }
    internal RenderPipeline? Blended { get; private protected set; }
    internal RenderPipeline? BlendedCulled { get; private protected set; }
    internal RenderPipeline? Decal { get; private protected set; }
    internal RenderPipeline? Modulated { get; private protected set; }
    internal RenderPipeline? MaskedShadow { get; private set; }

    /// <summary>
    /// Its pipelines, made the first time one of its surfaces comes in. With <paramref name="prepare"/>, they only start
    /// compiling in the background (GpuDevice.Prepare), for when its first surface comes in.
    /// </summary>
    internal void CreateWorld(bool prepare = false)
    {
        if (Solid is not null)
            return;
        Renderer.CreateWorldPipelines();
        BindGroupLayout material = Layout;
        PipelineLayout layout = Renderer.WorldPipelineLayout(material);
        Lazy<ShaderModule> shader = Renderer.LazyModule(WorldModule);
        AssignWorld((cull, blend, decal, modulate) => Renderer.WorldSurfacePipeline(this, layout, shader, cull, blend, decal, modulate, prepare));
        if (MaskedCaster is { } caster)
            MaskedShadow = Renderer.WorldMaskedShadowPipeline(this, material, caster.Module, caster.Vertex, caster.Attributes, prepare);
    }

    /// <summary>
    /// Its pipelines from <paramref name="pipeline"/>: solid (back faces culled), unculled, blended (unculled, or with
    /// their back culled, as glass is) and as decals, plain or modulating.
    /// </summary>
    protected virtual void AssignWorld(WorldPipelineMaker pipeline)
    {
        Solid = pipeline(CullMode.Back, blend: false);
        Unculled = pipeline(CullMode.None, blend: false);
        Blended = pipeline(CullMode.None, blend: true);
        BlendedCulled = pipeline(CullMode.Back, blend: true);
        Decal = pipeline(CullMode.None, blend: true, decal: true);
        Modulated = pipeline(CullMode.None, blend: true, decal: true, modulate: true);
    }

    /// <summary>Every slot one pipeline: blended, seen from both sides (water, cables).</summary>
    protected void AssignBlendedOnly(WorldPipelineMaker pipeline) =>
        Solid = Unculled = Decal = Modulated = Blended = BlendedCulled = pipeline(CullMode.None, blend: true);

    // Its picking shaders: the module and the plain pick's entry points; whether its cut-outs and decals are picked
    // through their material (only each game's surfaces: their materials have the test to read).
    protected virtual string PickModule => "world/gta-pick";

    protected virtual (string Vertex, string Fragment) PickEntries => ("vs_world_pick", "fs_world_pick");

    protected virtual bool PicksThroughMaterial => false;

    // Its pipelines into the picking ids, and the decal-only outline's mask.
    internal RenderPipeline? Pick { get; private set; }
    internal RenderPipeline? MaskedPick { get; private set; }
    internal RenderPipeline? DecalPick { get; private set; }
    internal RenderPipeline? DecalMask { get; private set; }

    /// <summary>Its pipelines into the id target: everything solid, and cut-outs through their game's alpha test.</summary>
    internal void CreatePick()
    {
        if (Pick is not null)
            return;
        Renderer.CreatePickPipelines();
        Lazy<ShaderModule> shader = Renderer.LazyModule(PickModule);
        PipelineLayout layout = Renderer.WorldPickLayout(Layout);
        RenderPipeline Make(string vertex, string fragment, bool decal = false) => Renderer.WorldPickPipeline(this, layout, shader, vertex, fragment, decal);
        Pick = Make(PickEntries.Vertex, PickEntries.Fragment);
        MaskedPick = PicksThroughMaterial ? Make("vs_world_pick", "fs_world_pick_masked") : Pick;
        DecalPick = PicksThroughMaterial ? Make("vs_world_pick", "fs_world_pick_decal", decal: true) : Pick;
        // A model of decals alone is outlined where they show, not by their quads.
        if (PicksThroughMaterial)
            DecalMask = Renderer.WorldDecalMaskPipeline(this, layout, shader);
    }

    /// <summary>Whether the device can draw its materials (it binds as many textures as they read).</summary>
    internal virtual bool Supported => true;

    // The model viewer's: which materials it draws there, how, and with what.

    /// <summary>Whether the model viewer draws a material with this family: as the world does, unless it says otherwise.</summary>
    internal abstract bool ClaimsInViewer(SceneMaterial material);

    /// <summary>Whether the model viewer draws with it what no family claims there (a game's plain surface).</summary>
    internal virtual bool ViewerFallback => false;

    /// <summary>Whether its viewer pipelines are made with the renderer; else the first time one of its materials is shown.</summary>
    internal virtual bool ViewerWithRenderer => false;

    /// <summary>A material's values in the model viewer.</summary>
    internal abstract ReadOnlySpan<byte> ViewerUniforms(SceneMaterial material);

    /// <summary>How a material's parts are drawn in the model viewer: as the material says, a decal blended.</summary>
    internal abstract AlphaMode ViewerMode(SceneMaterial material);

    /// <summary>Whether a material's blended (or cut-out, but for trees) parts cull their backs in the model viewer, as glass does.</summary>
    internal abstract bool ViewerCullsBack(SceneMaterial material);

    /// <summary>The instances of each of its parts' draws (fur's shells).</summary>
    internal virtual uint ViewerInstances => 1;

    /// <summary>A material's values for its blended second pass in the model viewer (cut-out hair's fringe); null for none.</summary>
    internal abstract float[]? ViewerFringe(SceneMaterial material);

    /// <summary>
    /// Whether, once the solid surfaces of a world's view (<paramref name="world"/>) or of the model's are drawn, the HDR
    /// pass stops for its sub-sampled cut-outs to be put together with what's behind them (<see cref="CombineInPass"/>).
    /// </summary>
    internal virtual bool CombinesInPass(bool world) => false;

    /// <summary>
    /// Ends <paramref name="pass"/>, puts its sub-sampled cut-outs together with what's behind them, and gives the HDR
    /// pass begun again where it was, its scene and light bound.
    /// </summary>
    internal virtual RenderPassEncoder CombineInPass(RenderPassEncoder pass, CommandEncoder encoder) => pass;

    /// <summary>
    /// Once the frame's surfaces and what's drawn over them are drawn, before the post-process: its sub-sampled cut-outs
    /// blended with their neighbours; <paramref name="drawable"/> when a model is shown.
    /// </summary>
    internal virtual void CombineAfterOver(CommandEncoder encoder, bool drawable)
    {
    }

    /// <summary>Whether its blended parts are drawn into the reflection map.</summary>
    internal virtual bool BlendsReflected => true;

    // Its viewer pipelines (null until made): solid (backs culled), from both sides, blended (from both sides, or with
    // their backs culled), modulating what's under them, and into the reflection map.
    internal RenderPipeline? ViewSolid { get; private protected set; }
    internal RenderPipeline? ViewDoubleSided { get; private protected set; }
    internal RenderPipeline? ViewBlended { get; private protected set; }
    internal RenderPipeline? ViewBlendedCulled { get; private protected set; }
    internal RenderPipeline? ViewModulated { get; private protected set; }
    internal RenderPipeline? ViewReflected { get; private protected set; }
    internal RenderPipeline? ViewDoubleSidedReflected { get; private protected set; }
    internal RenderPipeline? ViewBlendedReflected { get; private protected set; }

    /// <summary>Its cut-outs' caster into the viewer's shadow, through their material; none casts them as solid depth.</summary>
    internal RenderPipeline? ViewMaskedShadow { get; private protected set; }

    private bool viewerMade;

    /// <summary>Its viewer pipelines, made once.</summary>
    internal void CreateViewer()
    {
        if (viewerMade)
            return;
        viewerMade = true;
        AssignViewer();
    }

    /// <summary>Its viewer pipelines (ViewportRenderer.ViewerSurfacePipeline); none for a family the viewer doesn't draw.</summary>
    protected virtual void AssignViewer()
    {
    }

    /// <summary>
    /// The pipeline a solid or cut-out part of a material is drawn with: cut-outs from both sides, but those that cull
    /// their backs (trees); into the reflection map, nothing culled, as the paraboloid mirrors the winding.
    /// </summary>
    internal abstract RenderPipeline ViewerSolid(SceneMaterial material, AlphaMode mode, bool culled, bool reflected);

    /// <summary>The pipeline a blended part is drawn with: a modulating decal multiplying what's under it.</summary>
    internal virtual RenderPipeline ViewerBlended(SceneMaterial material, bool modulates, bool culled, bool reflected) =>
        modulates ? ViewModulated! : reflected ? ViewBlendedReflected! : culled ? ViewBlendedCulled! : ViewBlended!;
}

/// <summary>
/// A family of one game's materials (<typeparamref name="TMaterial"/>): it claims only those, and reads each as the game's
/// own; a game's fallback family in the model viewer reads another game's as its own too (<see cref="As"/>).
/// </summary>
internal abstract class MaterialFamily<TMaterial>(ViewportRenderer renderer) : MaterialFamily(renderer) where TMaterial : SceneMaterial
{
    /// <summary>A material it draws, as its game's: itself; a fallback family makes another game's one of its own.</summary>
    protected virtual TMaterial As(SceneMaterial material) => (TMaterial)material;

    internal sealed override bool Claims(SceneMaterial material) => material is TMaterial own && Claims(own);

    /// <summary>Whether a material of its game's is drawn with this family (the families of a game are asked in order).</summary>
    internal abstract bool Claims(TMaterial material);

    internal sealed override ReadOnlySpan<byte> Uniforms(SceneMaterial material, int copy) => Uniforms(As(material), copy);

    internal abstract ReadOnlySpan<byte> Uniforms(TMaterial material, int copy);

    internal sealed override BindGroup Group(SceneMaterial material, Buffer uniforms, ulong offset) => Group(As(material), uniforms, offset);

    internal abstract BindGroup Group(TMaterial material, Buffer uniforms, ulong offset);

    internal sealed override IEnumerable<DictionaryTexture?> Textures(SceneMaterial material) => Textures(As(material));

    internal virtual IEnumerable<DictionaryTexture?> Textures(TMaterial material) => material.BoundTextures();

    internal sealed override WorldMeshStyle Style(SceneMaterial material, bool tree) => Style(As(material), tree);

    internal abstract WorldMeshStyle Style(TMaterial material, bool tree);

    internal sealed override bool ClaimsInViewer(SceneMaterial material) => material is TMaterial own && ClaimsInViewer(own);

    /// <summary>Whether the model viewer draws a material of its game's with this family: as the world does, unless it says otherwise.</summary>
    internal virtual bool ClaimsInViewer(TMaterial material) => Claims(material);

    internal sealed override ReadOnlySpan<byte> ViewerUniforms(SceneMaterial material) => ViewerUniforms(As(material));

    internal virtual ReadOnlySpan<byte> ViewerUniforms(TMaterial material) => Uniforms(material, 0);

    internal sealed override AlphaMode ViewerMode(SceneMaterial material) => ViewerMode(As(material));

    internal virtual AlphaMode ViewerMode(TMaterial material) => material.Decal ? AlphaMode.Blend : material.AlphaMode;

    internal sealed override bool ViewerCullsBack(SceneMaterial material) => ViewerCullsBack(As(material));

    internal virtual bool ViewerCullsBack(TMaterial material) => false;

    internal sealed override float[]? ViewerFringe(SceneMaterial material) => ViewerFringe(As(material));

    internal virtual float[]? ViewerFringe(TMaterial material) => null;

    internal sealed override RenderPipeline ViewerSolid(SceneMaterial material, AlphaMode mode, bool culled, bool reflected) =>
        ViewerSolid(As(material), mode, culled, reflected);

    /// <summary>
    /// The pipeline a solid or cut-out part of a material is drawn with: cut-outs from both sides, but those that cull
    /// their backs (trees); into the reflection map, nothing culled, as the paraboloid mirrors the winding.
    /// </summary>
    internal virtual RenderPipeline ViewerSolid(TMaterial material, AlphaMode mode, bool culled, bool reflected) =>
        reflected ? (mode == AlphaMode.Mask ? ViewDoubleSidedReflected! : ViewReflected!)
            : mode == AlphaMode.Mask && !culled ? ViewDoubleSided! : ViewSolid!;
}
