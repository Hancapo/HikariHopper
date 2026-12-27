// GTA V's water ripples, as the game simulates them on the GPU every frame (waterTex.fxc's UpdateBump): a 256 by 256
// field of heights and velocities around a half, tiling, each texel pulled towards its neighbours and back to level and
// pushed by the noise map at a new random offset each frame; and the bump the water reads, from each texel's lowest
// neighbours across it, the field's slope (GtaLighting.WaterRipples.cs). Its mips are made by
// Gta5/water_ripple_mip.hlsl.

struct Ripples {
    // WaterBumpParams[0]: how strongly a texel follows its neighbours, how strongly it settles back to level, the wind's
    // share (unused) and how much of its pull goes into its velocity.
    float4 params0;
    // WaterBumpParams[1]: the weather's RippleVelocityTransfer and RippleDisturb, the elapsed seconds, and the frame's
    // step times the weather's RippleSpeed.
    float4 params1;
    // This frame's random offset into the noise map.
    float4 offset;
};

ConstantBuffer<Ripples> ripples : register(b0, space1);
Texture2D<float4> ripple_state : register(t1, space1);
Texture2D<float4> ripple_noise : register(t2, space1);
static const SamplerState ripple_wrap = samplers[samplerIndices0[3]];

static const int RIPPLE_SIDE = 256;

float4 vs_water_ripples(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

// A texel's height, the field tiling.
float ripple_height(int2 texel)
{
    return ripple_state.Load(int3((texel % RIPPLE_SIDE + RIPPLE_SIDE) % RIPPLE_SIDE, 0)).r;
}

struct RippleOut {
    // The new height and velocity.
    float4 state : SV_Target0;
    // The bump: the field's slope across the texel, around a half.
    float4 bump : SV_Target1;
};

RippleOut fs_water_ripples(float4 position : SV_Position)
{
    int2 texel = (int2)position.xy;
    float4 current = ripple_state.Load(int3(texel, 0));
    float height = current.r;
    // The four beside it, then the four across its corners.
    float4 side = float4(ripple_height(texel + int2(1, 0)), ripple_height(texel + int2(0, 1)),
        ripple_height(texel + int2(-1, 0)), ripple_height(texel + int2(0, -1)));
    float4 corner = float4(ripple_height(texel + int2(1, 1)), ripple_height(texel + int2(1, -1)),
        ripple_height(texel + int2(-1, -1)), ripple_height(texel + int2(-1, 1)));
    // The lowest around each side, two texels out with the corners and itself.
    float4 low = side;
    low = min(low, float4(ripple_height(texel + int2(2, 0)), corner.x, height, corner.y));
    low = min(low, float4(corner.x, ripple_height(texel + int2(0, 2)), corner.w, height));
    low = min(low, float4(height, corner.w, ripple_height(texel + int2(-2, 0)), corner.z));
    low = min(low, float4(corner.y, height, corner.z, ripple_height(texel + int2(0, -2))));
    float2 bump = (low.zw - low.xy) * 3.0;
    float average = dot(side * 0.18 + corner * 0.07, (float4)1.0);
    float2 uv = ((float2)texel + 0.5) / float(RIPPLE_SIDE);
    float disturb = 2.0 * ripple_noise.SampleLevel(ripple_wrap, uv + ripples.offset.xy, 0.0).g - 1.0;
    float4 p0 = ripples.params0;
    float4 p1 = ripples.params1;
    float velocity = (0.5 - height) * p0.y + (average - height) * p0.x + disturb * p1.y;
    float next = height + (current.g - 0.5) * p1.x * p1.w + velocity * 0.5 * p0.w * p1.w * p1.w;
    float speed = current.g + velocity * p0.w * p1.w;
    RippleOut result = (RippleOut)0;
    result.state = float4(next, speed, 1.0, 1.0);
    result.bump = float4(bump + 0.5, 1.0, 1.0);
    return result;
}
