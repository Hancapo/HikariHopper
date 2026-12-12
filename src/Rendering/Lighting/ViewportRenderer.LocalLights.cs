using System.Runtime.InteropServices;
using HikariHopper.Rendering.World;
using RedFury.World;
using HikariHopper.Gpu;
using HikariHopper.Textures;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

// The local lights (RedFury's WebGpuRenderer.LocalLights, copied): in a world, the cut's static lights the streamer
// binds; in the viewer, the model's own, at the viewer's hour. Each frame the 512 nearest the camera that reach the
// screen go to the GPU with the screen tiles each touches, which Scene/light.wgsl's lighting walks (Rdr2/material.wgsl's
// local_irradiance for RDR2's materials).
internal sealed unsafe partial class ViewportRenderer
{
    private LocalLight[] localLights = [];
    private readonly LocalLightFrame localLightFrame = new();
    private Buffer? localLightBuffer, localLightTiles;

    // GTA V's LOD lights in a world (GtaLodLightSelection), and the frame's.
    private LocalLight[] lodLights = [];
    private readonly LodLightFrame lodLightFrame = new();
    private Buffer? lodLightBuffer, lodLightTiles;

    // The model's lights, in its own coordinates, and those lit at the hour last drawn.
    private IReadOnlyList<WorldLightDefinition> modelLights = [];
    // Their GTA V values (GtaLightRules), in their order; none for another game's.
    private IReadOnlyList<GtaLightValues> modelLightValues = [];
    private (int Hour, LocalLight[] Lights)? modelLit;

    // The clock GTA V's lights and coronas flash by (GtaLightFlash).
    private readonly System.Diagnostics.Stopwatch flashClock = System.Diagnostics.Stopwatch.StartNew();

    internal uint FlashMilliseconds => unchecked((uint)flashClock.ElapsedMilliseconds);

    // LightTextureLayer, made once.
    private Func<DictionaryTexture, int>? lightTextureLayer;

    /// <summary>The world's lights, copied: each frame draws at most 512, nearest the camera; none removes them all.</summary>
    public void SetLocalLights(IReadOnlyList<LocalLight> lights) => localLights = [.. lights];

    /// <summary>The lights drawn in the last frame.</summary>
    internal int LocalLightCount => localLightFrame.Count;

    /// <summary>GTA V's LOD lights, copied: each frame draws those that reach the screen; none removes them all.</summary>
    public void SetLodLights(IReadOnlyList<LocalLight> lights) => lodLights = [.. lights];

    /// <summary>The LOD lights drawn in the last frame.</summary>
    internal int LodLightCount => lodLightFrame.Count;

    // The shown model's lights that are on at the viewer's hour, where they are in it: a GTA V light by the game's rules
    // (GtaLightRules), outside an interior, kept through the last minute before an hour it comes on at.
    private LocalLight[] ModelLights()
    {
        int hour = Math.Clamp((int)MathF.Floor(Hours), 0, 23);
        if (modelLit is { } lit && lit.Hour == hour)
            return lit.Lights;
        var lights = new List<LocalLight>();
        bool gta = modelLightValues.Count == modelLights.Count && modelLights.Count > 0;
        for (int i = 0; i < modelLights.Count; i++)
        {
            WorldLightDefinition definition = modelLights[i];
            GtaLightValues? values = gta ? modelLightValues[i] : null;
            bool on = values is null ? WorldLightBinding.ActiveAt(definition, hour)
                : GtaLightRules.OnDuring(definition.TimeFlags, hour) && GtaLightRules.LightsScene(definition.Flags);
            if (on && WorldLightBinding.ToLocal(definition, System.Numerics.Matrix4x4.Identity, values) is { } light)
                lights.Add(light);
        }
        modelLit = (hour, [.. lights]);
        return modelLit.Value.Lights;
    }

    // This frame's lights and tiles, relative to where the scene is drawn from, before anything lit is drawn; the
    // projected textures they want drawn into their layers with the frame's encoder.
    private void WriteLocalLights(CommandEncoder encoder)
    {
        if (localLightBuffer is null || localLightTiles is null)
            return;
        BeginLightTextures(encoder);
        IReadOnlyList<LocalLight> lights = worldShown ? localLights : surfaceVertices is not null ? ModelLights() : [];
        localLightFrame.Update(lights, Camera.Eye, Camera.Forward, worldShown ? WorldShadowCascades.Near : OrbitCamera.NearPlane, Aspect,
            worldShown ? Camera.Eye : origin, Hours, FlashMilliseconds, lightTextureLayer ??= LightTextureLayer);
        if (localLightFrame.Count > 0)
            queue.WriteBuffer(localLightBuffer, 0, localLightFrame.LightData[..(localLightFrame.Count * LocalLightFrame.Bytes)]);
        queue.WriteBuffer(localLightTiles, 0, MemoryMarshal.AsBytes(localLightFrame.TileData));
        if (lodLightBuffer is null || lodLightTiles is null)
            return;
        // Those whose model's light this frame draws are left out.
        lodLightFrame.Update(worldShown ? lodLights : [], Camera.Eye, Camera.Forward, worldShown ? WorldShadowCascades.Near : OrbitCamera.NearPlane, Aspect,
            worldShown ? Camera.Eye : origin, localLightFrame.Selected);
        if (lodLightFrame.Count > 0)
            queue.WriteBuffer(lodLightBuffer, 0, lodLightFrame.LightData[..(lodLightFrame.Count * LocalLightFrame.Bytes)]);
        queue.WriteBuffer(lodLightTiles, 0, MemoryMarshal.AsBytes(lodLightFrame.TileData));
    }
}
