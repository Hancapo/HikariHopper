using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

// GTA V's LOD lights in a world (GtaLodLightSelection): each frame, those that reach the screen but where the frame's
// local lights are (GtaLodLightFrame), with the clusters each reaches, which Gta5/lighting.hlsl's gta_lod_lights walks.
internal sealed partial class GtaLighting
{
    private LocalLight[] lodLights = [];
    private readonly GtaLodLightFrame lodLightFrame = new();
    private readonly Buffer lodLightBuffer, lodLightTiles;

    /// <summary>The LOD lights, copied: each frame in a world draws those that reach the screen; none removes them all.</summary>
    internal void SetLodLights(IReadOnlyList<LocalLight> lights) => lodLights = [.. lights];

    /// <summary>The LOD lights drawn in the last frame.</summary>
    internal int LodLightCount => lodLightFrame.Count;

    private (Buffer Lights, Buffer Tiles) CreateLodLightBuffers() =>
        (device.CreateBuffer(new BufferDescriptor { Size = GtaLodLightFrame.LightBytes, Usage = BufferUsage.Storage | BufferUsage.CopyDst }),
            device.CreateBuffer(new BufferDescriptor { Size = GtaLodLightFrame.TileBytes, Usage = BufferUsage.Storage | BufferUsage.CopyDst }));

    // Those whose model's light the frame draws are left out; outside a world, none.
    internal override void LocalLightsLaidOut(ReadOnlySpan<LocalLight> drawn, float near, Vector3 relativeTo)
    {
        OrbitCamera camera = renderer.Camera;
        lodLightFrame.Update(renderer.WorldShown ? lodLights : [], camera.Eye, camera.Forward, near, camera.TanHalf, renderer.Aspect, relativeTo, drawn);
        if (lodLightFrame.Count > 0)
            queue.WriteBuffer(lodLightBuffer, 0, lodLightFrame.LightData[..(lodLightFrame.Count * LocalLightFrame.Bytes)]);
        queue.WriteBuffer(lodLightTiles, 0, MemoryMarshal.AsBytes(lodLightFrame.TileData));
    }
}
