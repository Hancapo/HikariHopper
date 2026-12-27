// Watch Dogs' ambient light (lightprobes.inc.fx, lightprobes.fx): its light probes around the camera, a window of fine
// volumes within one of coarse ones, and past them the probe the game takes for everywhere else.
// Put after light.hlsl and atmosphere.hlsl.

struct WdProbes {
    // The windows' corners in the world, the fine one's and the coarse one's.
    float4 corners;
    // Whether a world's probes light it, rather than a model.
    float4 parameters;
    // The probe for everywhere else, along the four directions.
    float4 elsewhere[4];
    // The fine window's cells, then the coarse one's: the slot in the atlases (below nought for none), and the height of
    // the volume's floor and its depth.
    float4 cells[106];
};

// The first three directions' colours, the fourth's in the alphas.
Texture3D<float4> probe_red : register(t19, space3);
Texture3D<float4> probe_green : register(t20, space3);
Texture3D<float4> probe_blue : register(t21, space3);
ConstantBuffer<WdProbes> wd_probes : register(b22, space3);

struct WdProbe {
    float4 red;
    float4 green;
    float4 blue;
};

WdProbe MakeWdProbe(float4 red, float4 green, float4 blue)
{
    WdProbe value = { red, green, blue };
    return value;
}

WdProbe wd_mix_probes(WdProbe a, WdProbe b, float t)
{
    return MakeWdProbe(lerp(a.red, b.red, t), lerp(a.green, b.green, t), lerp(a.blue, b.blue, t));
}

// EvaluateLightProbeColour: the colours of the directions the normal faces.
float3 wd_probe_light(WdProbe probe, float3 normal)
{
    float4 weights = saturate(float4(
        dot(normal, float3(-0.408248, -0.707107, 0.5773503)), dot(normal, float3(-0.408248, 0.707107, 0.5773503)),
        dot(normal, float3(0.816497, 0.0, 0.5773503)), -normal.z));
    float3 sum = weights.x * probe.red.rgb + weights.y * probe.green.rgb + weights.z * probe.blue.rgb
        + weights.w * float3(probe.red.a, probe.green.a, probe.blue.a);
    return sum / max(weights.x + weights.y + weights.z + weights.w, 0.0001);
}

// The probe a volume has at a point, and how much of it to take: none past its top, over whose last 30 m it fades out.
float4 wd_volume_probe(float4 cell, float2 corner, float size, float3 pointPos, float3 normal)
{
    // Sampled off the surface along its normal, so a wall takes the light in front of it; never downwards near or below the
    // eye, where the probes under a floor are.
    float2 within = (pointPos.xy - corner) / size;
    float2 nudge = normal.xy * (0.3 / 23.0) * saturate((0.5 - abs(within - 0.5)) * 500.0);
    float2 xy = (saturate(within + nudge) + 0.5 / 24.0) * (23.0 / 24.0);
    float bias = lerp(1.0, -1.0, saturate((pointPos.z - scene.eye.z) * 0.5 + 0.5));
    float lift = (normal.z + bias) / (1.0 + abs(bias)) * 0.2;
    // Sixteen even layers of 3.5 m, then three that spread out to the top.
    float height = clamp(pointPos.z - cell.y, 0.0, cell.z);
    float spread = max(cell.z - 56.0, 0.001);
    float layer = min(height / 3.5, 16.0) + pow(saturate((height - 56.0) / spread), 0.625) * 3.0;
    float z = clamp(layer + lift, 0.0, 19.0) + 0.5;
    uint slot = uint(cell.x);
    float3 texel = float3(xy * 24.0 + (float2)(uint2(slot % 10u, slot / 10u) * 24u), z);
    return float4(texel / float3(240.0, 264.0, 20.0), saturate((cell.y + cell.z - pointPos.z) / 30.0));
}

WdProbe wd_probe_at(float3 uvw)
{
    return MakeWdProbe(probe_red.SampleLevel(reflection_sampler, uvw, 0.0),
        probe_green.SampleLevel(reflection_sampler, uvw, 0.0),
        probe_blue.SampleLevel(reflection_sampler, uvw, 0.0));
}

// The probes at a point: the fine window's, fading into the coarse one's, fading into everywhere else's.
WdProbe wd_probe(float3 pointPos, float3 normal)
{
    float4 other[4] = wd_probes.elsewhere;
    WdProbe probe = MakeWdProbe(float4(other[0].rgb, other[3].r), float4(other[1].rgb, other[3].g), float4(other[2].rgb, other[3].b));
    float2 fine = (pointPos.xy - wd_probes.corners.xy) / 128.0;
    float4 fine_cell = (float4)-1.0;
    float fine_weight = 0.0;
    if (all(fine >= (float2)0.0) && all(fine < (float2)5.0)) {
        uint2 at = (uint2)fine;
        fine_cell = wd_probes.cells[at.y * 5u + at.x];
        float edge = min(min(fine.x, fine.y), min(5.0 - fine.x, 5.0 - fine.y));
        fine_weight = (fine_cell.x >= 0.0 ? saturate(edge * 8.0) : 0.0);
    }
    float2 coarse = (pointPos.xy - wd_probes.corners.zw) / 256.0;
    if (fine_weight < 1.0 && all(coarse >= (float2)0.0) && all(coarse < (float2)9.0)) {
        uint2 at = (uint2)coarse;
        float4 cell = wd_probes.cells[25u + at.y * 9u + at.x];
        if (cell.x >= 0.0) {
            float4 place = wd_volume_probe(cell, wd_probes.corners.zw + (float2)at * 256.0, 256.0, pointPos, normal);
            float edge = min(min(coarse.x, coarse.y), min(9.0 - coarse.x, 9.0 - coarse.y));
            probe = wd_mix_probes(probe, wd_probe_at(place.xyz), place.w * saturate(edge * 4.0));
        }
    }
    if (fine_weight > 0.0) {
        float4 place = wd_volume_probe(fine_cell, wd_probes.corners.xy + floor(fine) * 128.0, 128.0, pointPos, normal);
        probe = wd_mix_probes(probe, wd_probe_at(place.xyz), place.w * fine_weight);
    }
    return probe;
}

// Ambient.inc.fx's EvaluateAmbientSkyLight, high contrast: what lights a model in the viewer, which has no probes.
float3 wd_ambient_sky_light(float3 normal, float3 upper, float3 lower)
{
    float2 weights = normal.z * float2(0.5, -0.5) + float2(0.5, 0.5);
    weights *= weights;
    return upper * weights.x + lower * weights.y;
}

// The ambient light on a surface facing the normal, leaning a little towards what the eye sees reflected.
float3 wd_ambient(float3 normal, float3 to_camera, float3 relative)
{
    if (wd_probes.parameters.x < 0.5) {
        return wd_ambient_sky_light(normal, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb);
    }
    float3 leaning = normalize(lerp(normal, reflect(-to_camera, normal), 0.25));
    return wd_probe_light(wd_probe(relative + scene.origin.xyz, normal), leaning);
}
