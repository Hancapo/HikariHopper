using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.Games.Gta5.Rendering.Families;

/// <summary>
/// A kind of surface GTA V's world is drawn with: its materials are GTA V's (none of RDR2's), their values Gta5/surface.hlsl's
/// (SurfaceMaterial.Uniforms), drawn as the material says: blended as a decal, its cut-outs culling their backs as the
/// game's trees and glass do, night-only by day, a modulating decal multiplying what's under it.
/// </summary>
internal abstract partial class GtaFamily(ViewportRenderer renderer) : MaterialFamily<SurfaceMaterial>(renderer)
{
    internal sealed override bool Claims(SurfaceMaterial material) => Draws(material);

    internal override int UniformBytes => SurfaceMaterial.UniformBytes;

    // Another game's material the model viewer draws with GTA V's plain surface (a GPU that can't draw it its own way),
    // made once for each.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SceneMaterial, SurfaceMaterial> Plains = new();

    protected sealed override SurfaceMaterial As(SceneMaterial material) =>
        material as SurfaceMaterial ?? Plains.GetValue(material, SurfaceMaterial.PlainOf);

    /// <summary>Whether a material of GTA V's is this family's (the families are asked in order).</summary>
    protected abstract bool Draws(SurfaceMaterial material);

    internal override ReadOnlySpan<byte> Uniforms(SurfaceMaterial material, int copy) => MemoryMarshal.AsBytes(material.Uniforms.AsSpan());

    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset) => Surface.MaterialGroup(material, uniforms, offset);

    // Its plain surfaces' family, whose layout and group its others share.
    private protected GtaSurfaceFamily Surface => Renderer.Family<GtaSurfaceFamily>();

    internal override WorldMeshStyle Style(SurfaceMaterial material, bool tree) => new(Mode(material), Decal: material.Decal,
        NightOnly: material.NightOnly, CullsBack: material.CullsBack && !(tree && material.CutOutBucket) || material.Glass || material.MapGlass,
        Modulates: material.Modulates);

    /// <summary>How its surfaces are drawn: as the material says, a decal blended.</summary>
    protected virtual AlphaMode Mode(SurfaceMaterial material) => material.Decal ? AlphaMode.Blend : material.AlphaMode;

    // In the model viewer: made with the renderer, drawn as in the world; glass culls its back, and so do the cut-outs
    // that do in the game, but for trees: the viewer doesn't know the model's archetype, so a tree shader in the cut-out
    // bucket is taken as a tree's, as nearly all are, and drawn from both sides as the game draws a tree's.
    internal override bool ViewerWithRenderer => true;

    internal override AlphaMode ViewerMode(SurfaceMaterial material) => Mode(material);

    // Cut-out hair is drawn again, blended, for what isn't solid (SurfaceMaterial.HairFringe).
    internal override float[]? ViewerFringe(SurfaceMaterial material)
    {
        if (!material.HairFringe)
            return null;
        float[] blended = [.. material.Uniforms];
        blended[10] = (float)AlphaMode.Blend;
        return blended;
    }

    internal override bool ViewerCullsBack(SurfaceMaterial material) =>
        material.Glass || material.MapGlass || material.CullsBack && !material.CutOutBucket;

    // One of its viewer pipelines, drawn with the entry points named for name in the module given.
    private protected RenderPipeline ViewPipeline(string name, Lazy<ShaderModule> shader, CullMode cull, bool blend, bool reflected = false,
        bool modulate = false, bool subSampled = false) =>
        Renderer.ViewerSurfacePipeline(name, shader, Layout, cull, blend, reflected, modulate, subSampled);
}

/// <summary>GTA V's surfaces (Gta5/world.hlsl): what no other of its families draws.</summary>
internal sealed partial class GtaSurfaceFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-world";

    protected override bool Draws(SurfaceMaterial material) => true;

    protected override string WorldModule => "world/gta";

    internal override string WorldVertex => "vs_surface_world";

    internal override string WorldFragment => "fs_surface";

    // Its blended surfaces are drawn after its world's fog pass, and take the fog themselves.
    internal override string BlendedFragment => "fs_surface_world_fogged";

    internal override bool LeavesSubSampled => true;

    internal override bool Occludable => true;

    // Its trees are moved into the cascades by their billboards' size and alignment, or cards' centre.
    protected override (string Module, string Vertex, int[] Attributes)? MaskedCaster => ("world/gta-shadow-masked", "vs_gta_world_shadow_masked", [0, 2, 3, 4, 5, 7]);

    protected override bool PicksThroughMaterial => true;

    // The model viewer draws with it what no other family does: RDR2's materials on a device that can't bind theirs,
    // and GTA V's water.
    internal override bool ViewerFallback => true;

    // Gta5/surface.hlsl: solid leaving its sub-sampled alpha; its cut-outs cast through their material
    // (Gta5/shadow_masked.hlsl), a tree's caster reading its billboard's size and alignment, or its card's centre, besides.
    protected override void AssignViewer()
    {
        // Its sub-sampled alpha's combine, made with the renderer too (GtaSurfaceFamily.SubSampleAlpha.cs).
        SubSampledPipeline();
        Lazy<ShaderModule> shader = Renderer.LazyModule("gta5/surface");
        RenderPipeline Make(CullMode cull, bool blend, bool reflected = false, bool modulate = false) =>
            ViewPipeline("surface", shader, cull, blend, reflected, modulate, subSampled: true);
        ViewSolid = Make(CullMode.Back, blend: false);
        ViewDoubleSided = Make(CullMode.None, blend: false);
        ViewBlended = Make(CullMode.None, blend: true);
        ViewBlendedCulled = Make(CullMode.Back, blend: true);
        ViewModulated = Make(CullMode.None, blend: true, modulate: true);
        // Into the reflection map: nothing culled, as the paraboloid mirrors the winding and the map's halves differ.
        ViewReflected = ViewDoubleSidedReflected = Make(CullMode.None, blend: false, reflected: true);
        ViewBlendedReflected = Make(CullMode.None, blend: true, reflected: true);
        ViewMaskedShadow = Renderer.ViewerMaskedShadowPipeline("shadow-masked", "gta5/shadow-masked", "vs_shadow_masked", "fs_shadow_masked", Layout,
            [0, 2, 3, 4, 7]);
    }
}

/// <summary>GTA V's terrain (Gta5/world_terrain.hlsl): solid ground, as the model viewer draws it, never cut out.</summary>
internal sealed partial class GtaTerrainFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-terrain-world";

    protected override bool Draws(SurfaceMaterial material) => material.Terrain;

    protected override AlphaMode Mode(SurfaceMaterial material) => AlphaMode.Opaque;

    protected override string WorldModule => "world/gta-terrain";

    internal override string WorldVertex => "vs_terrain_world";

    internal override string WorldFragment => "fs_terrain";

    internal override string BlendedFragment => "fs_terrain_world_fogged";

    internal override bool LeavesSubSampled => true;

    internal override bool Occludable => true;

    // Gta5/terrain.hlsl: solid ground, its backs culled, leaving its sub-sampled alpha.
    protected override void AssignViewer()
    {
        Lazy<ShaderModule> shader = Renderer.LazyModule("gta5/terrain");
        ViewSolid = ViewDoubleSided = ViewPipeline("terrain", shader, CullMode.Back, blend: false, subSampled: true);
        ViewReflected = ViewDoubleSidedReflected = ViewPipeline("terrain", shader, CullMode.None, blend: false, reflected: true, subSampled: true);
    }
}

/// <summary>GTA V's cables (Gta5/world_cable.hlsl): only ever blended, and they cast nothing.</summary>
internal sealed partial class GtaCableFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-cable-world";

    protected override bool Draws(SurfaceMaterial material) => material.Cable;

    protected override AlphaMode Mode(SurfaceMaterial material) => AlphaMode.Blend;

    protected override string WorldModule => "world/gta-cable";

    internal override string WorldVertex => "vs_cable_world";

    internal override string WorldFragment => "fs_cable_world";

    protected override void AssignWorld(WorldPipelineMaker pipeline) => AssignBlendedOnly(pipeline);

    // Gta5/cable.hlsl: blended, and left out of the reflection map, as their width is the camera's.
    internal override bool BlendsReflected => false;

    protected override void AssignViewer() =>
        ViewBlended = ViewBlendedCulled = ViewModulated = ViewBlendedReflected =
            ViewPipeline("cable", Renderer.LazyModule("gta5/cable"), CullMode.None, blend: true);
}

/// <summary>GTA V's vertex-lit map glass (Gta5/world_glass_pv.hlsl): only ever blended, with its back culled, and casts nothing.</summary>
internal sealed class GtaGlassPvFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-glass-pv-world";

    protected override bool Draws(SurfaceMaterial material) => material.VertexLitGlass;

    internal override BindGroupLayout Layout => Surface.Layout;

    protected override string WorldModule => "world/gta-glass-pv";

    internal override string WorldVertex => "vs_glass_pv_world";

    internal override string WorldFragment => "fs_glass_pv_world";

    protected override void AssignWorld(WorldPipelineMaker pipeline)
    {
        Solid = Unculled = Decal = Blended = pipeline(CullMode.None, blend: true);
        BlendedCulled = pipeline(CullMode.Back, blend: true);
    }

    // Gta5/glass_pv.hlsl: blended with its back culled, as the other glass, and left out of the reflection map; what of
    // it isn't blended is drawn as GTA V's other surfaces.
    internal override bool BlendsReflected => false;

    protected override void AssignViewer()
    {
        GtaSurfaceFamily surface = Surface;
        surface.CreateViewer();
        (ViewSolid, ViewDoubleSided, ViewReflected, ViewDoubleSidedReflected) =
            (surface.ViewSolid, surface.ViewDoubleSided, surface.ViewReflected, surface.ViewDoubleSidedReflected);
        ViewBlended = ViewBlendedCulled = ViewModulated = ViewBlendedReflected =
            ViewPipeline("glasspv", Renderer.LazyModule("gta5/glass-pv"), CullMode.Back, blend: true);
    }
}

/// <summary>
/// GTA V's grass (Gta5/world_grass.hlsl): the plants of its batches, swaying and leaning in the wind and lit as leaves, cut
/// out by their own alpha test and seen from both sides. They cast as the other cut-outs do, standing still.
/// </summary>
internal sealed class GtaGrassFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-grass-world";

    protected override bool Draws(SurfaceMaterial material) => material.Grass;

    internal override BindGroupLayout Layout => Surface.Layout;

    internal override WorldMeshStyle Style(SurfaceMaterial material, bool tree) => new(AlphaMode.Mask, DoubleSided: true);

    protected override AlphaMode Mode(SurfaceMaterial material) => AlphaMode.Mask;

    protected override string WorldModule => "world/gta-grass";

    internal override string WorldVertex => "vs_grass_world";

    internal override string WorldFragment => "fs_grass";

    // None of its own, but over what a cut-out behind it left.
    internal override bool LeavesSubSampled => true;

    internal override bool Occludable => true;

    protected override (string Module, string Vertex, int[] Attributes)? MaskedCaster => ("world/gta-shadow-masked", "vs_gta_world_shadow_masked", [0, 2, 3, 4, 5, 7]);

    protected override bool PicksThroughMaterial => true;

    protected override void AssignWorld(WorldPipelineMaker pipeline) =>
        Solid = Unculled = Blended = BlendedCulled = Decal = Modulated = pipeline(CullMode.None, blend: false);

    protected override void AssignViewer()
    {
        GtaSurfaceFamily surface = Surface;
        surface.CreateViewer();
        Lazy<ShaderModule> shader = Renderer.LazyModule("gta5/grass");
        ViewSolid = ViewDoubleSided = ViewBlended = ViewBlendedCulled = ViewModulated = ViewPipeline("grass", shader, CullMode.None, blend: false, subSampled: true);
        ViewReflected = ViewDoubleSidedReflected = ViewBlendedReflected = ViewPipeline("grass", shader, CullMode.None, blend: false, reflected: true);
        ViewMaskedShadow = surface.ViewMaskedShadow;
    }
}

/// <summary>
/// GTA V's fur grass (Gta5/world_fur.hlsl): a copy of each surface per shell, each with its own copy of the material's
/// values saying which shell it is (the model viewer draws the shells as instances, which here are the placements),
/// solid, seen from both sides, each shell cut out by its own pixels; the first shell alone casts, without its material.
/// </summary>
internal sealed partial class GtaFurFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    /// <summary>The fur grass's shells, drawn as instances of one draw (Gta5/fur.hlsl's SHELLS).</summary>
    internal const uint Shells = 8;

    // Where in a fur material's values the shell a world's copy draws is (Gta5/fur.hlsl's fade.z).
    private const int ShellValue = 38;

    internal override string Name => "gta-fur-world";

    protected override bool Draws(SurfaceMaterial material) => material.Fur;

    internal override int Copies => (int)Shells;

    internal override ReadOnlySpan<byte> Uniforms(SurfaceMaterial material, int copy)
    {
        float[] values = [.. material.Uniforms];
        values[ShellValue] = copy;
        return MemoryMarshal.AsBytes(values.AsSpan());
    }

    internal override WorldMeshStyle Style(SurfaceMaterial material, bool tree) => new(AlphaMode.Opaque, DoubleSided: true);

    protected override string WorldModule => "world/gta-fur";

    internal override string WorldVertex => "vs_fur_world";

    internal override string WorldFragment => "fs_fur_world";

    internal override bool LeavesSubSampled => true;

    internal override bool Occludable => true;

    protected override void AssignWorld(WorldPipelineMaker pipeline) =>
        Solid = Unculled = Blended = Decal = pipeline(CullMode.None, blend: false);

    // Fur as its surface where it's drawn at all: not past its fade's far end.
    protected override string PickModule => "world/gta-pick-fur";

    protected override (string Vertex, string Fragment) PickEntries => ("vs_world_pick_fur", "fs_world_pick_fur");

    // In the model viewer (Gta5/fur.hlsl): its values as they are, its shells instances of one draw, solid and seen
    // from both sides as the other cut-out surfaces.
    internal override ReadOnlySpan<byte> ViewerUniforms(SurfaceMaterial material) => MemoryMarshal.AsBytes(material.Uniforms.AsSpan());

    protected override AlphaMode Mode(SurfaceMaterial material) => AlphaMode.Opaque;

    internal override uint ViewerInstances => Shells;

    protected override void AssignViewer()
    {
        Lazy<ShaderModule> shader = Renderer.LazyModule("gta5/fur");
        ViewSolid = ViewDoubleSided = ViewPipeline("fur", shader, CullMode.None, blend: false);
        ViewReflected = ViewDoubleSidedReflected = ViewPipeline("fur", shader, CullMode.None, blend: false, reflected: true);
    }
}
