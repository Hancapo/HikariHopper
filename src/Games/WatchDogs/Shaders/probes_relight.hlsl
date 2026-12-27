// The light probes' colours at the hour (lightprobesupdate.fx's ProcessProbe): what the sky and the sun bounce towards
// each probe, what the sky lights it with itself and the static lights' own light, along the probe's four directions.
// Works through the volumes listed, each a slot of the source and of the atlases (WatchDogsLightProbes.cs).

struct WdRelight {
    // The sky's light in spherical harmonics (constant, y, z, x), a colour each: what lights the probes and what bounces.
    float4 sky_direct[3];
    float4 sky_bounce[3];
    // The sun's or the moon's, the way towards it, and the scale of it all.
    float4 sun_bounce[3];
    float4 sun_direction;
    // The static lights' multiplier.
    float4 parameters;
};

// 64 bytes a probe: its transfer as signed halves over 1024, its static light as unsigned halves over 8192, its sky
// visibility as unsigned halves over 32767.
ConstantBuffer<WdRelight> relight : register(b0, space1);
ByteAddressBuffer probe_source : register(t1, space1);
ByteAddressBuffer relit_slots : register(t2, space1);
RWTexture3D<float4> probe_red_out : register(u3, space1);
RWTexture3D<float4> probe_green_out : register(u4, space1);
RWTexture3D<float4> probe_blue_out : register(u5, space1);

static const uint3 WD_GRID = uint3(24u, 24u, 20u);
static const uint WD_ATLAS_ACROSS = 10u;

float4 wd_signed(uint word)
{
    int2 a = asint(uint2(probe_source.Load<uint>(word * 4), probe_source.Load<uint>((word + 1u) * 4)));
    return (float4)(int4(((a.x << 16) >> 16), ((a.x << 0) >> 16), ((a.y << 16) >> 16), ((a.y << 0) >> 16)));
}

float4 wd_unsigned(uint word)
{
    uint2 a = uint2(probe_source.Load<uint>(word * 4), probe_source.Load<uint>((word + 1u) * 4));
    return (float4)(uint4(a.x & 0xffffu, a.x >> 16u, a.y & 0xffffu, a.y >> 16u));
}

float3 wd_projected(float4 light[3], float4 onto)
{
    return max(float3(dot(light[0], onto), dot(light[1], onto), dot(light[2], onto)), (float3)0.0);
}

[numthreads(4, 4, 4)]
void cs_relight(uint3 id : SV_DispatchThreadID)
{
    uint slot = relit_slots.Load<uint>((id.z / WD_GRID.z) * 4);
    uint3 place = uint3(id.xy, id.z % WD_GRID.z);
    uint word = (slot * WD_GRID.x * WD_GRID.y * WD_GRID.z + (place.z * WD_GRID.y + place.y) * WD_GRID.x + place.x) * 16u;
    // The probe's directions in spherical harmonics.
    float4 directions[4] = {
        float4(0.282095, -0.345495, 0.282095, -0.199471), float4(0.282095, 0.345495, 0.282095, -0.199471),
        float4(0.282095, 0.0, 0.282095, 0.398943), float4(0.282095, 0.0, -0.488603, 0.0) };
    float4 visibility = wd_unsigned(word + 14u) / 32767.0;
    float3 colours[4] = (float3[4])0;
    for (uint i = 0u; i < 4u; i++) {
        float4 transfer = wd_signed(word + i * 2u) / 1024.0;
        // The sun's bounce kept to the way the light mostly comes from.
        float3 along = transfer.wyz / max(length(transfer.wyz), 0.000001);
        float tightness = pow(max(dot(relight.sun_direction.xyz, along), 0.0), 4.0);
        colours[i] = wd_projected(relight.sky_bounce, transfer) + wd_projected(relight.sun_bounce, transfer) * tightness
            + wd_projected(relight.sky_direct, directions[i]) * visibility[i];
    }
    float still = relight.parameters.x / 8192.0;
    float scale = relight.sun_direction.w;
    float3 last = colours[3];
    int3 texel = (int3)(place + uint3(slot % WD_ATLAS_ACROSS, slot / WD_ATLAS_ACROSS, 0u) * WD_GRID);
    probe_red_out[texel] = (float4(colours[0], last.r) + wd_unsigned(word + 8u) * still) * scale;
    probe_green_out[texel] = (float4(colours[1], last.g) + wd_unsigned(word + 10u) * still) * scale;
    probe_blue_out[texel] = (float4(colours[2], last.b) + wd_unsigned(word + 12u) * still) * scale;
}
