// Red Dead Redemption 2's parallax occlusion mapping, as its _pxm programs compile it (standard_pxm's PS_DeferredTextured,
// standard_2lyr_pxm's and terrain_uber_4lyr_pxm_hbb's PS_TexturedDeferred): the heights marched along the view in tangent
// space, and what stands towards the sun shading what's behind it. The heights are the second material map's blue (its green
// for standard_tnt_pxm, a map of their own for normal_*_pxm), the terrain's each layer's material map's. All of it goes with
// the distance, gone at 30 m. How many steps the game takes is its settings': PARALLAX_STEPS, fewer the further and the
// straighter down. Put after Rdr2/material.hlsl, which declares what it calls here.

static const float PARALLAX_STEPS = 24.0;
static const float PARALLAX_REACH = 30.0;

// Where a pixel's heights are read: each layer's UVs, how fast they go across the screen, and whose heights they are, a layer's
// or, for 4, all of them by their weights.
struct ParallaxHeights {
    float2 uv[4];
    float2 dx[4];
    float2 dy[4];
    float4 weights;
    uint layer;
};

float terrain_height_of(uint layer, float2 uv, float2 dx, float2 dy)
{
    if (layer == 1u) { return material1_texture.SampleGrad(material_sampler, uv, dx, dy).b; }
    if (layer == 2u) { return material2_texture.SampleGrad(material_sampler, uv, dx, dy).b; }
    if (layer == 3u) { return material3_texture.SampleGrad(material_sampler, uv, dx, dy).b; }
    return material0_texture.SampleGrad(material_sampler, uv, dx, dy).b;
}

float parallax_height(ParallaxHeights heights, float2 offset)
{
    if ((terrain_flags() & 1u) != 0u) {
        if (heights.layer < 4u) {
            return terrain_height_of(heights.layer, heights.uv[heights.layer] + offset, heights.dx[heights.layer], heights.dy[heights.layer]);
        }
        float height = 0.0;
        for (uint i = 0u; i < 4u; i++) {
            if (heights.weights[i] > 0.0) {
                height += heights.weights[i] * terrain_height_of(i, heights.uv[i] + offset, heights.dx[i], heights.dy[i]);
            }
        }
        return height;
    }
    float4 value;
    if (heights.layer == 1u) {
        value = material_b1_texture.SampleGrad(material_sampler, heights.uv[1] + offset, heights.dx[1], heights.dy[1]);
    } else {
        value = material_b0_texture.SampleGrad(material_sampler, heights.uv[0] + offset, heights.dx[0], heights.dy[0]);
    }
    return dot(value.rgb, material.parallax_channel.rgb);
}

// A pixel's noise, another each frame it's anti-aliased over (Jimenez's interleaved gradient noise, by the golden ratio).
float parallax_noise(float2 pixel)
{
    float noise = frac(52.982918 * frac(dot(pixel, float2(0.067111, 0.005837))));
    return frac(noise + float((uint)scene.eye.w & 63u) * 1.618034);
}

// The offset to the UVs where the view meets the heights: from start, as high as they go, by reach to as low; it stops at
// the first step under them, and meets them between that step and the last.
float2 parallax_march(ParallaxHeights heights, float2 start, float2 reach, int steps, float extra)
{
    float step = 1.0 / (float(steps) + extra);
    float2 offset = start;
    float layer = 1.0, previous_layer = 1.0;
    float h = parallax_height(heights, offset) + 0.000001;
    float previous_h = h;
    [loop]
    for (int i = 0; i < steps && h < layer; i++) {
        previous_layer = layer;
        previous_h = h;
        layer -= step;
        offset += reach * step;
        h = parallax_height(heights, offset);
    }
    float after = layer - h, before = previous_layer - previous_h;
    float met = h;
    if (before - after > 0.0) {
        met = (layer * before - after * previous_layer) / (before - after);
    }
    return start + reach * (1.0 - saturate(met));
}

// How much of the sun what stands towards it keeps from a point of the heights: the rises over the point at six places
// along the way, the nearer the more. Anti-aliased over time, the places move from frame to frame.
float parallax_shade(ParallaxHeights heights, float2 offset, float2 along, float noise)
{
    static const float places[6] = { 0.005, 0.0332, 0.0999, 0.2185, 0.4007, 0.6577 };
    static const float still[6] = { 5.0, 4.0, 4.0, 3.0, 1.0, 1.0 };
    static const float moving[6] = { 10.0, 8.0, 8.0, 6.0, 5.0, 5.0 };
    bool temporal = scene.eye.w > 0.0;
    if (temporal) {
        along *= 2.0 * noise;
    }
    float here = parallax_height(heights, offset), shade = 0.0;
    for (int i = 0; i < 6; i++) {
        shade += max(parallax_height(heights, offset + along * places[i]) - here, -0.02) * (temporal ? moving[i] : still[i]);
    }
    return saturate(shade);
}

// Finds where the view meets the surface: every map is read there from here on (layer_uv), and the sun is let through by
// parallax_sun. Weights are the layers', before.
void find_parallax(MaterialVertexOutput input, float4 weights)
{
    parallax_offset = (float2)0.0;
    parallax_offset_second = (float2)0.0;
    parallax_sun = 1.0;
    if ((material.flags.w & RDR2_PARALLAX) == 0u) {
        return;
    }
    // Every layer's, before anything is decided, as derivatives need uniform control flow.
    ParallaxHeights heights;
    for (uint i = 0u; i < 4u; i++) {
        heights.uv[i] = layer_uv(input, i);
        heights.dx[i] = ddx(heights.uv[i]);
        heights.dy[i] = ddy(heights.uv[i]);
    }
    heights.weights = weights;
    heights.layer = 0u;
    bool terrain = (terrain_flags() & 1u) != 0u;
    float flat_water = 0.0;
    if (terrain && (terrain_flags() & 256u) != 0u) {
        flat_water = sample_rage(terrain_tint_normal, clamp_sampler, input.uv).b;
    }

    float3 to_eye = rdr2_eye() - input.world_position;
    float near = 1.0 - saturate(length(to_eye) / PARALLAX_REACH);
    float keep = near * (1.0 - saturate(input.layers.z)) * (1.0 - flat_water);
    if (keep <= 0.0) {
        return;
    }
    float3x3 frame = float3x3(input.tangent, input.bitangent, normalize(input.normal));
    float3 view = normalize(mul(frame, to_eye));
    float3 sun = mul(frame, light.sun_direction.xyz);
    float facing = abs(view.z);
    float sideways = saturate((1.0 - facing) * 4.0);
    float noise = parallax_noise(input.position.xy);
    float extra = (scene.eye.w > 0.0 ? noise * near : 0.0);
    float shaded = material.parallax.z;

    if (terrain) {
        // The layer there's the most of alone, the less of it the less; or the heights of all of them.
        float most = max(max(weights.x, weights.y), max(weights.z, weights.w));
        heights.layer = (weights.x == most ? 0u : (weights.y == most ? 1u : (weights.z == most ? 2u : 3u)));
        float scale = weights[heights.layer] * material.terrain_pxm_scale[heights.layer], bias = material.terrain_pxm_bias[heights.layer];
        if (material.parallax.w != 0.0) {
            heights.layer = 4u;
            scale = dot(weights, material.terrain_pxm_scale);
            bias = dot(weights, material.terrain_pxm_bias);
        } else {
            scale *= most * most * most;
        }
        int steps = int(trunc(lerp(PARALLAX_STEPS, 1.0, 0.2 + 0.8 * (1.0 - near))) * keep);
        float amount = keep * scale * 0.02;
        if (steps < 1 || amount <= 0.0) {
            return;
        }
        float2 slant = view.xy / max(0.5 + 2.0 * input.layers.y, facing) * amount;
        parallax_offset = parallax_march(heights, slant * bias, -slant * sideways, steps, extra);
        shaded *= saturate((near * (1.0 - saturate(input.layers.z)) - 0.35) * 10.0);
        if (shaded > 0.0) {
            parallax_sun = 1.0 - shaded * parallax_shade(heights, parallax_offset, sun.xy * amount / max(abs(sun.z), 0.1), noise * near);
        }
        return;
    }

    int steps = int(lerp(PARALLAX_STEPS, 1.0, 0.2 * facing + 0.8 * (1.0 - near)));
    float2 slant = view.xy / max(clamp(1.0 - input.layers.y, 0.1, 1.0), view.z) * keep;
    float2 towards = sun.xy * keep / max(abs(sun.z), 0.1);
    if (two_layers()) {
        slant = view.xy / max(view.z, 0.1) * keep;
    }
    if (weights.x > 0.0) {
        parallax_offset = parallax_march(heights, slant * material.parallax.y, -slant * material.parallax.x * sideways, steps, extra);
        if (shaded > 0.0) {
            parallax_sun = 1.0 - shaded * parallax_shade(heights, parallax_offset, towards * material.parallax.x, noise);
        }
    }
    if (two_layers() && weights.y > 0.0) {
        heights.layer = 1u;
        parallax_offset_second = parallax_march(heights, slant * material.parallax_second.y, -slant * material.parallax_second.x * sideways, steps, extra);
        if (shaded > 0.0) {
            float second = 1.0 - shaded * parallax_shade(heights, parallax_offset_second, towards * material.parallax_second.x, noise);
            parallax_sun = lerp(parallax_sun, second, weights.y);
        }
    }
}
