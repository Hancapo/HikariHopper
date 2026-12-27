// NeonSign scrolls, flashes or alternates its mask on the scene clock. The selected light curve
// switches time-sensitive signs by block. Electricity is assumed available.
//
// Constants (wd.v): 0 DiffuseTiling1 and MaskTiling1, 1 DiffuseColor1 and HDRMul, 2 ActiveMaskChannel and ChaosBias,
// 3 AnimSpeed, Threshold, Parameters.x (invert intensity) and the animation (0 SCROLLING, 1 FLASHING, 2 ALTERNATING,
// 3 ALTERNATING_THEN_FULL), 4 MASK_FROM_ALPHA_CHANNEL, BACK_AND_FORTH, FADE and the blending (0 opaque or by alpha,
// 1 added, 2 premultiplied alpha).
// Textures: t0 DiffuseTexture1, t1 MaskTexture1 (read by point).

// MaskTexture1's ColorPointWrap: the texel the coordinates fall in, wrapped.
float4 wd_neonsign_point(float2 uv)
{
    int2 size = (int2)(dimensions(wd_t1));
    int2 texel = clamp((int2)(floor(frac(uv) * (float2)size)), (int2)0, size - 1);
    return wd_t1.Load(int3(texel, 0));
}

// What the blending (wd.v[4].w) makes of the colour and its alpha for the viewer's blends: the game's additive one adds
// the colour whatever its alpha (One, One), a premultiplied one adds it under the alpha's cover.
float4 wd_neonsign_blend(float3 colour, float alpha, float blending)
{
    if (blending > 1.5) {
        return wd_output(colour / max(saturate(alpha), 1.0 / 1024.0), alpha);
    }
    if (blending > 0.5) {
        return wd_output(colour, 1.0);
    }
    return wd_output(colour, alpha);
}

float4 wd_shade(WdVaryings input, bool front)
{
    bool mask_from_alpha_channel = on(wd.v[4].x);
    bool back_and_forth = on(wd.v[4].y);
    bool fade = on(wd.v[4].z);
    float anim_type = wd.v[3].w;
    bool scrolling = anim_type < 0.5;
    bool flashing = anim_type > 0.5 && anim_type < 1.5;
    bool alternating = anim_type > 1.5 && anim_type < 2.5;
    bool alternating_then_full = anim_type > 2.5;
    float time = wd_light.parameters.w;

    // The vertex stage: HDRMul unfaded, the animation's time in [0,1].
    float hdr_mul_faded = wd.v[1].w * (on(wd.v[5].x) ? wd_switched_on(input.placement, wd.v[6]) : 1.0);
    float2 uv = input.uvs.xy;
    float local_time = time * wd.v[3].x;
    if (back_and_forth || (flashing && fade)) {
        // Triangle wave
        local_time = 1.0 - 2.0 * abs(0.5 - frac(local_time));
    }
    if (!alternating_then_full) {
        local_time = frac(local_time);
    }
    float threshold = wd.v[3].y;

    // The pixel stage.
    float2 diffuse_uvs = uv * wd.v[0].xy;
    float2 mask_uvs = uv * wd.v[0].zw;

    // Sample before branching so the texture gradients are defined.
    float4 diffuse_value = wd_t0.Sample(wd_sampler, diffuse_uvs);
    float4 mask_sample = wd_neonsign_point(mask_uvs);
    float3 final_color = diffuse_value.rgb;

    float mask = dot(mask_sample.rgb, wd.v[2].xyz);
    if (mask_from_alpha_channel) {
        mask = diffuse_value.a;
    }

    float color_mask = 0.0;

    if (scrolling) {
        if (mask > 0.05) {
            color_mask = frac(mask * wd.v[2].w - local_time);
        }
        // ENABLE_TRESHOLD
        if (!fade) {
            color_mask = step(threshold, color_mask);
        }
    }

    if (flashing) {
        if (mask > 0.05) {
            if (fade) {
                color_mask = local_time;
            } else {
                color_mask = floor(local_time * 2.0);
            }
        }
    }

    if (alternating || alternating_then_full) {
        if (mask > 0.01) {
            color_mask = frac(mask - local_time);
            if (color_mask < 0.9) {
                color_mask = 0.0;
            }
            if (alternating_then_full) {
                float coef = frac(local_time * 0.5) * 1.9;
                color_mask += floor(coef);
                color_mask = saturate(color_mask);
            }
        }
    }

    // Invert intensity if enabled
    color_mask = abs(wd.v[3].z - color_mask);

    final_color *= color_mask;
    final_color *= wd.v[1].rgb;
    final_color *= hdr_mul_faded;

    float4 output = float4(final_color.rgb, final_color.b);

    // ApplyFog with no fog (or BLACKFOG's factor): by ExposureScale.
    output = float4(output.rgb * wd_light.parameters.x, output.a);

    return wd_neonsign_blend(output.rgb, output.a, wd.v[4].w);
}
