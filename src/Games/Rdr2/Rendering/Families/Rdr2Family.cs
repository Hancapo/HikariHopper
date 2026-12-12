using HikariHopper.Gpu;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

/// <summary>
/// A kind of surface Red Dead Redemption 2's world is drawn with: RedFury's material (Rdr2Material, Rdr2/surface.wgsl's
/// values and slots), drawn from both sides where it says, blended as a decal, its cut-outs perhaps leaving their
/// sub-sampled alpha.
/// </summary>
internal abstract class Rdr2Family(ViewportRenderer renderer) : MaterialFamily(renderer)
{
    internal override BindGroupLayout Layout => Renderer.Rdr2Layout;

    internal override int UniformBytes => Rdr2Material.UniformBytes;

    internal override ReadOnlySpan<byte> Uniforms(SurfaceMaterial material, int copy) => material.Rdr2!.Uniforms;

    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset) => Renderer.Rdr2Group(material.Rdr2!, uniforms, offset);

    internal override IEnumerable<DictionaryTexture?> Textures(SurfaceMaterial material) => material.Rdr2!.Textures;

    internal override WorldMeshStyle Style(SurfaceMaterial material, bool tree) =>
        new(Water ? AlphaMode.Blend : material.Decal ? AlphaMode.Blend : material.AlphaMode, DoubleSided: material.Rdr2!.DoubleSided,
            Decal: material.Decal && !Water, SubSampled: material.Rdr2.SubSampled);
}

/// <summary>RDR2's surfaces (Rdr2/world.wgsl): what isn't its water.</summary>
internal sealed class Rdr2SurfaceFamily(ViewportRenderer renderer) : Rdr2Family(renderer)
{
    internal override string Name => "rdr2-world";

    internal override bool Claims(SurfaceMaterial material) => material.Rdr2 is not null;

    protected override string WorldModule => "world/rdr2";

    internal override string WorldVertex => "vs_rdr2_world";

    internal override string WorldFragment => "fs_rdr2_world";

    internal override bool Occludable => true;

    protected override (string Module, string Vertex, int[] Attributes)? MaskedCaster => ("world/rdr2-shadow-masked", "vs_world_shadow_masked", [0, 3, 5]);

    protected override string PickModule => "world/rdr2-pick";

    protected override bool PicksThroughMaterial => true;
}

/// <summary>RDR2's water (Rdr2/water.wgsl): only ever blended, over the copy of the scene behind it, and never picked.</summary>
internal sealed class Rdr2WaterFamily(ViewportRenderer renderer) : Rdr2Family(renderer)
{
    internal override string Name => "rdr2-water-world";

    internal override bool Claims(SurfaceMaterial material) => material.Rdr2 is { Water: true };

    internal override bool Water => true;

    protected override string WorldModule => "world/rdr2-water";

    internal override string WorldVertex => "vs_rdr2_world";

    internal override string WorldFragment => "fs_rdr2_world_water";

    protected override void AssignWorld(WorldPipelineMaker pipeline) => AssignBlendedOnly(pipeline);
}
