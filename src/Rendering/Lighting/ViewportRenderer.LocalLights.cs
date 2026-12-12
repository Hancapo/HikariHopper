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
    // The game's rules on them (GTA V's); none for lights shown as their definitions say.
    private DrawableLightRules? modelLightRules;
    private (int Hour, LocalLight[] Lights)? modelLit;

    // The clock GTA V's lights and coronas flash by (LightFlash).
    private readonly System.Diagnostics.Stopwatch flashClock = System.Diagnostics.Stopwatch.StartNew();

    internal uint FlashMilliseconds => unchecked((uint)flashClock.ElapsedMilliseconds);

    /// <summary>The world's lights, copied: each frame draws at most 512, nearest the camera; none removes them all.</summary>
    public void SetLocalLights(IReadOnlyList<LocalLight> lights) => localLights = [.. lights];

    /// <summary>The lights drawn in the last frame.</summary>
    internal int LocalLightCount => localLightFrame.Count;

    /// <summary>GTA V's LOD lights, copied: each frame draws those that reach the screen; none removes them all.</summary>
    public void SetLodLights(IReadOnlyList<LocalLight> lights) => lodLights = [.. lights];

    /// <summary>The LOD lights drawn in the last frame.</summary>
    internal int LodLightCount => lodLightFrame.Count;

    // The shown model's lights that are on at the viewer's hour, where they are in it: by the game's rules where it has
    // them (DrawableLightRules), outside an interior, kept through the last minute before an hour it comes on at.
    private LocalLight[] ModelLights()
    {
        int hour = Math.Clamp((int)MathF.Floor(Hours), 0, 23);
        if (modelLit is { } lit && lit.Hour == hour)
            return lit.Lights;
        var lights = new List<LocalLight>();
        DrawableLightRules? rules = modelLightRules is { } r && r.Count == modelLights.Count ? r : null;
        for (int i = 0; i < modelLights.Count; i++)
        {
            WorldLightDefinition definition = modelLights[i];
            bool on = rules is null ? WorldLightBinding.ActiveAt(definition, hour)
                : rules.OnDuring(i, definition, hour) && rules.LightsScene(i, definition);
            if (on && WorldLightBinding.ToLocal(definition, System.Numerics.Matrix4x4.Identity, rules, i) is { } light)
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
        foreach (GameLighting lighting in gameLighting)
            lighting.BeginFrame(encoder);
        IReadOnlyList<LocalLight> lights = worldShown ? localLights : surfaceVertices is not null ? ModelLights() : [];
        localLightFrame.Update(lights, Camera.Eye, Camera.Forward, worldShown ? WorldShadowCascades.Near : OrbitCamera.NearPlane, Aspect,
            worldShown ? Camera.Eye : origin, Hours, FlashMilliseconds, textureLayer);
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
