// GTA V's sub-sampled alpha combine (PS_SubSampleAlphaSinglePass, the single pass the game runs on PC, checked against
// Enhanced's): after the frame's surfaces, coronas and lens flare, before the post-process. A cut-out's sub-sampled
// pixels (Gta5/surface.hlsl's sub_sample) hold it where its alpha isn't whole, and leave the checkerboard's other pixels to
// what is behind; each is blended with its neighbour to the right by the alpha it left, so both show the cut-out over
// what is behind it by that alpha. What no cut-out left is kept as it is. Standalone (no Scene/scene.hlsl).
//
// The HDR target holds premultiplied colour and coverage: where both pixels are covered (all of a world's frame) the
// colour is the game's own blend; where one is the backdrop, the covered one's colour is kept, its coverage blended.

// A copy of the HDR target as the frame's surfaces left it, and the sub-sampled alpha they left beside it.
Texture2D<float4> frame : register(t0, space1);
Texture2D<float4> sub_sampled : register(t1, space1);

float4 vs_subsample_alpha(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

// The alpha a cut-out left in sevenths, at least a thousandth; nought where none did.
float stored_alpha(int2 pixel)
{
    uint bits = uint(sub_sampled.Load(int3(pixel, 0)).r * 255.0 + 0.5);
    if ((bits & 8u) == 0u) {
        return 0.0;
    }
    return max(0.001, float(bits & 7u) * (1.0 / 7.0));
}

// The game's blend of two HDR colours, from under to over: their luminance in log, their colour over it linearly.
float3 combined(float3 under, float3 over, float amount)
{
    float3 weights = float3(0.3, 0.59, 0.11);
    float under_level = max(dot(under, weights), 0.0001);
    float over_level = max(dot(over, weights), 0.0001);
    float3 colour = lerp(under / under_level, over / over_level, amount);
    float level = exp2(lerp(log2(under_level * 0.4), log2(over_level * 0.4), amount)) * 2.5;
    return level * colour;
}

float3 unpremultiplied(float4 stored)
{
    return (stored.a > 0.0 ? stored.rgb / max(stored.a, 1e-6) : (float3)0.0);
}

float4 fs_subsample_alpha(float4 position : SV_Position) : SV_Target0
{
    int2 pixel = (int2)position.xy;
    int2 next = int2(min(pixel.x + 1, int(dimensions(sub_sampled).x) - 1), pixel.y);
    float own = stored_alpha(pixel);
    // Gta5/surface.hlsl's ssa_opaque_pixel: where the cut-out kept only what is whole.
    bool opaque = frac(dot(position.xy, (float2)0.5)) < 0.5;
    float amount = (float)0;
    if (opaque) {
        // What is behind, towards the cut-out beside it by that one's alpha; left alone where both are whole.
        float beside = stored_alpha(next);
        if (beside == 0.0 || (beside == 1.0 && own == 1.0)) {
            discard;
        }
        amount = beside;
    } else {
        // The cut-out, from what is behind it beside it, by its alpha.
        if (own == 0.0 || own == 1.0) {
            discard;
        }
        amount = own;
    }
    float4 here = frame.Load(int3(pixel, 0));
    float4 there = frame.Load(int3(next, 0));
    float4 under = (opaque ? here : there);
    float4 over = (opaque ? there : here);
    float3 colour = unpremultiplied((under.a <= 0.0 ? over : under));
    if (under.a > 0.0 && over.a > 0.0) {
        colour = combined(unpremultiplied(under), unpremultiplied(over), amount);
    }
    float coverage = lerp(under.a, over.a, amount);
    return float4(colour * coverage, coverage);
}
