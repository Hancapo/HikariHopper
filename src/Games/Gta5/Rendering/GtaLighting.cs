using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using HikariHopper.Textures;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// GTA V's own in a renderer's light group (Gta5/lighting.hlsl, Gta5/world_fog.hlsl): the fog over its world and its fog
/// rays (GtaLighting.WorldFog.cs), what its water reflects, its ripples and its waves (.WaterReflection.cs,
/// .WaterRipples.cs, .WaterWaves.cs), its lights' projected textures (.LightTextures.cs) and its LOD lights (.LodLights.cs); and in the light buffer, the
/// view the water's reflection is drawn from and the waves' square. Made with the renderer, as its light group is.
/// </summary>
internal sealed partial class GtaLighting : GameLighting
{
    private readonly ViewportRenderer renderer;
    private readonly GpuDevice gpu;
    private readonly Device device;
    private readonly Queue queue;

    internal GtaLighting(ViewportRenderer renderer)
    {
        this.renderer = renderer;
        gpu = renderer.GpuDevice;
        device = renderer.Device;
        queue = renderer.Queue;
        CreateWorldFogBuffer();
        CreateLightTextures();
        (lodLightBuffer, lodLightTiles) = CreateLodLightBuffers();
    }

    // GTA V's passes (GtaWorldPasses.cs), whose sky the water's reflection, ripples and waves are drawn with.
    private GtaWorldPasses? Gta => renderer.WorldPasses as GtaWorldPasses;

    internal override IEnumerable<BindGroupLayoutEntry> LayoutEntries { get; } =
    [
        // GTA V's fog over its world and its fog rays' map (Gta5/world_fog.hlsl, GtaLighting.WorldFog.cs).
        new BindGroupLayoutEntry
        {
            Binding = 9,
            Visibility = ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WorldFogBytes },
        },
        new BindGroupLayoutEntry
        {
            Binding = 10,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        },
        // What its water reflects, its ripples, and its waves' heights and foam (GtaLighting.WaterReflection.cs,
        // .WaterRipples.cs, .WaterWaves.cs).
        new BindGroupLayoutEntry
        {
            Binding = 13,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        },
        new BindGroupLayoutEntry
        {
            Binding = 14,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        },
        new BindGroupLayoutEntry
        {
            Binding = 15,
            Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.UnfilterableFloat, ViewDimension = TextureViewDimension.D2 },
        },
        new BindGroupLayoutEntry
        {
            Binding = 16,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        },
        // Its lights' projected textures (GtaLighting.LightTextures.cs).
        new BindGroupLayoutEntry
        {
            Binding = 17,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2Array },
        },
        new BindGroupLayoutEntry { Binding = 18, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
        // Its LOD lights and their clusters' lists (GtaLighting.LodLights.cs).
        new BindGroupLayoutEntry
        {
            Binding = 11,
            Visibility = ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = GtaLodLightFrame.LightBytes },
        },
        new BindGroupLayoutEntry
        {
            Binding = 12,
            Visibility = ShaderStage.Fragment,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.ReadOnlyStorage, MinBindingSize = GtaLodLightFrame.TileBytes },
        },
    ];

    internal override IEnumerable<BindGroupEntry> GroupEntries() =>
    [
        new BindGroupEntry { Binding = 9, Buffer = worldFogBuffer!, Size = WorldFogBytes },
        new BindGroupEntry { Binding = 10, TextureView = FogRayView() },
        new BindGroupEntry { Binding = 13, TextureView = WaterReflectionView() },
        new BindGroupEntry { Binding = 14, TextureView = WaterRippleView() },
        new BindGroupEntry { Binding = 15, TextureView = WaveHeightView() },
        new BindGroupEntry { Binding = 16, TextureView = WaveFoamView() },
        new BindGroupEntry { Binding = 17, TextureView = lightTexturesView! },
        new BindGroupEntry { Binding = 18, Sampler = lightTextureSampler! },
        new BindGroupEntry { Binding = 11, Buffer = lodLightBuffer, Size = GtaLodLightFrame.LightBytes },
        new BindGroupEntry { Binding = 12, Buffer = lodLightTiles, Size = GtaLodLightFrame.TileBytes },
    ];

    internal override void HdrResized() => CreateFogRayTargets();

    // Its block of the light's game vectors, as Gta5/lighting.hlsl reads it (GTA_LIGHT and the accessors after it).
    internal override Range LightBlock => 0..11;

    // The timecycle's occlusion multipliers, its water's light and its artificial ambient; the view the water's
    // reflection is drawn from, for it to be read by; and the waves' square and whether they're simulated this frame.
    internal override void WriteLight(Span<Vector4> block)
    {
        TimecycleLight cycle = renderer.Cycle;
        block[0] = new Vector4(cycle.OcclusionProp, cycle.OcclusionVehicle, cycle.OcclusionPed, cycle.PedRim);
        (float ripples, float still) = Gta?.OceanBumps ?? default;
        block[1] = new Vector4(cycle.WaterSpecular, cycle.WaterFogLight, ripples, still);
        // With the timecycle's light_ambient_bake_ramp (gBakeAdjust), and what the game's alpha pass keeps of the sun
        // (one less cloud_shadow_opacity: forward surfaces have no cloud shadow of their own).
        block[2] = new Vector4(cycle.ArtificialDown, cycle.BakeRamp);
        block[3] = new Vector4(cycle.ArtificialUp, 1 - cycle.CloudShadowOpacity);
        Matrix4x4 reflection = WaterReflectionViewProjection();
        MemoryMarshal.Write(MemoryMarshal.AsBytes(block[4..8]), in reflection);
        block[8] = new Vector4(WaveCorner(), 1, WavesSimulated ? 1 : 0);
        block[9] = new Vector4(cycle.InteriorDown, 0);
        block[10] = new Vector4(cycle.InteriorUp, 0);
    }

    internal override void BeginFrame(CommandEncoder encoder) => BeginLightTextures(encoder);

    internal override Func<DictionaryTexture, int> TextureLayer => textureLayer ??= LightTextureLayer;

    // LightTextureLayer, made once.
    private Func<DictionaryTexture, int>? textureLayer;

    public override void Dispose()
    {
        DestroyWaterReflection();
        DestroyWaterRipples();
        DestroyWaterWaves();
        lightTextures?.Destroy();
        lodLightBuffer.Destroy();
        lodLightTiles.Destroy();
    }
}
