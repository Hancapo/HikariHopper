using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

/// <summary>
/// A kind of surface GTA V's world is drawn with: its materials are GTA V's (none of RDR2's), their values Gta5/surface.wgsl's
/// (SurfaceMaterial.Uniforms), drawn as the material says: blended as a decal, its cut-outs culling their backs as the
/// game's trees and glass do, night-only by day, a modulating decal multiplying what's under it.
/// </summary>
internal abstract class GtaFamily(ViewportRenderer renderer) : MaterialFamily(renderer)
{
    internal sealed override bool Claims(SurfaceMaterial material) => material.Rdr2 is null && Draws(material);

    /// <summary>Whether a material of GTA V's is this family's (the families are asked in order).</summary>
    protected abstract bool Draws(SurfaceMaterial material);

    internal override ReadOnlySpan<byte> Uniforms(SurfaceMaterial material, int copy) => MemoryMarshal.AsBytes(material.Uniforms.AsSpan());

    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset) =>
        Renderer.MaterialGroup(material, material.Uniforms, uniforms, offset);

    internal override WorldMeshStyle Style(SurfaceMaterial material, bool tree) => new(Mode(material), Decal: material.Decal,
        NightOnly: material.NightOnly, CullsBack: material.CullsBack && !(tree && material.CutOutBucket) || material.Glass || material.MapGlass,
        Modulates: material.Modulates);

    /// <summary>How its surfaces are drawn: as the material says, a decal blended.</summary>
    protected virtual AlphaMode Mode(SurfaceMaterial material) => material.Decal ? AlphaMode.Blend : material.AlphaMode;
}

/// <summary>GTA V's surfaces (Gta5/world.wgsl): what no other of its families draws.</summary>
internal sealed class GtaSurfaceFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-world";

    protected override bool Draws(SurfaceMaterial material) => true;

    internal override BindGroupLayout Layout => Renderer.SurfaceLayout;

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
}

/// <summary>GTA V's terrain (Gta5/world_terrain.wgsl): solid ground, as the model viewer draws it, never cut out.</summary>
internal sealed class GtaTerrainFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-terrain-world";

    protected override bool Draws(SurfaceMaterial material) => material.Terrain;

    internal override BindGroupLayout Layout => Renderer.TerrainLayout;

    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset) => Renderer.TerrainGroup(material, uniforms, offset);

    protected override AlphaMode Mode(SurfaceMaterial material) => AlphaMode.Opaque;

    protected override string WorldModule => "world/gta-terrain";

    internal override string WorldVertex => "vs_terrain_world";

    internal override string WorldFragment => "fs_terrain";

    internal override string BlendedFragment => "fs_terrain_world_fogged";

    internal override bool LeavesSubSampled => true;

    internal override bool Occludable => true;
}

/// <summary>GTA V's cables (Gta5/world_cable.wgsl): only ever blended, and they cast nothing.</summary>
internal sealed class GtaCableFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-cable-world";

    protected override bool Draws(SurfaceMaterial material) => material.Cable;

    internal override BindGroupLayout Layout => Renderer.CableLayout;

    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset) => Renderer.CableGroup(material, uniforms, offset);

    protected override AlphaMode Mode(SurfaceMaterial material) => AlphaMode.Blend;

    protected override string WorldModule => "world/gta-cable";

    internal override string WorldVertex => "vs_cable_world";

    internal override string WorldFragment => "fs_cable_world";

    protected override void AssignWorld(WorldPipelineMaker pipeline) => AssignBlendedOnly(pipeline);
}

/// <summary>GTA V's vertex-lit map glass (Gta5/world_glass_pv.wgsl): only ever blended, with its back culled, and casts nothing.</summary>
internal sealed class GtaGlassPvFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    internal override string Name => "gta-glass-pv-world";

    protected override bool Draws(SurfaceMaterial material) => material.VertexLitGlass;

    internal override BindGroupLayout Layout => Renderer.SurfaceLayout;

    protected override string WorldModule => "world/gta-glass-pv";

    internal override string WorldVertex => "vs_glass_pv_world";

    internal override string WorldFragment => "fs_glass_pv_world";

    protected override void AssignWorld(WorldPipelineMaker pipeline)
    {
        Solid = Unculled = Decal = Blended = pipeline(CullMode.None, blend: true);
        BlendedCulled = pipeline(CullMode.Back, blend: true);
    }
}

/// <summary>
/// GTA V's fur grass (Gta5/world_fur.wgsl): a copy of each surface per shell, each with its own copy of the material's
/// values saying which shell it is (the model viewer draws the shells as instances, which here are the placements),
/// solid, seen from both sides, each shell cut out by its own pixels; the first shell alone casts, without its material.
/// </summary>
internal sealed class GtaFurFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    // Where in a fur material's values the shell a world's copy draws is (Gta5/fur.wgsl's fade.z).
    private const int ShellValue = 38;

    internal override string Name => "gta-fur-world";

    protected override bool Draws(SurfaceMaterial material) => material.Fur;

    internal override BindGroupLayout Layout => Renderer.FurLayout;

    internal override int Copies => (int)ViewportRenderer.FurShells;

    internal override ReadOnlySpan<byte> Uniforms(SurfaceMaterial material, int copy)
    {
        float[] values = [.. material.Uniforms];
        values[ShellValue] = copy;
        return MemoryMarshal.AsBytes(values.AsSpan());
    }

    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset) => Renderer.FurGroup(material, uniforms, offset);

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
}
