// Watch Dogs' NeonSign: the colour pass of meta\mesh_neonsign.fx (with the vertex stage's animation time
// worked per pixel), ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/NeonSign.cs says which), blended as its BlendingType says (unlit.wgsl's blends, repeated
// here). Its colour goes out by ExposureScale as ApplyFog's pre-lerped fog (or BLACKFOG's factor) leaves it with no fog.
// Time is set in code: nought, so each animation stands at its start (a flashing sign without fading, and most of an
// alternating one, are off then). The lights are on (ELECTRIC_MATERIAL, ELECTRIC_MESH and AFFECTED_BY_TIMEOFDAY leave the
// colour as it is). Left out: the distance fade (FadeoutParams, from the object's world position: HDRMul unfaded), the
// fog, skinning, instancing, the paraboloid reflection, TEXTURE_ERROR's flashing and debug outputs. Put after
// common.wgsl.
//
// Constants (wd.v): 0 DiffuseTiling1 and MaskTiling1, 1 DiffuseColor1 and HDRMul, 2 ActiveMaskChannel and ChaosBias,
// 3 AnimSpeed, Threshold, Parameters.x (invert intensity) and the animation (0 SCROLLING, 1 FLASHING, 2 ALTERNATING,
// 3 ALTERNATING_THEN_FULL), 4 MASK_FROM_ALPHA_CHANNEL, BACK_AND_FORTH, FADE and the blending (0 opaque or by alpha,
// 1 added, 2 premultiplied alpha).
// Textures: t0 DiffuseTexture1, t1 MaskTexture1 (read by point).

// MaskTexture1's ColorPointWrap: the texel the coordinates fall in, wrapped.
fn wd_neonsign_point(uv: vec2f) -> vec4f {
    let size = vec2i(textureDimensions(wd_t1));
    let texel = clamp(vec2i(floor(fract(uv) * vec2f(size))), vec2i(0), size - 1);
    return textureLoad(wd_t1, texel, 0);
}

// What the blending (wd.v[4].w) makes of the colour and its alpha for the viewer's blends: the game's additive one adds
// the colour whatever its alpha (One, One), a premultiplied one adds it under the alpha's cover.
fn wd_neonsign_blend(colour: vec3f, alpha: f32, blending: f32) -> vec4f {
    if (blending > 1.5) {
        return wd_output(colour / max(saturate(alpha), 1.0 / 1024.0), alpha);
    }
    if (blending > 0.5) {
        return wd_output(colour, 1.0);
    }
    return wd_output(colour, alpha);
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let mask_from_alpha_channel = on(wd.v[4].x);
    let back_and_forth = on(wd.v[4].y);
    let fade = on(wd.v[4].z);
    let anim_type = wd.v[3].w;
    let scrolling = anim_type < 0.5;
    let flashing = anim_type > 0.5 && anim_type < 1.5;
    let alternating = anim_type > 1.5 && anim_type < 2.5;
    let alternating_then_full = anim_type > 2.5;
    // Time is set in code.
    let time = 0.0;

    // The vertex stage: HDRMul unfaded, the animation's time in [0,1].
    let hdr_mul_faded = wd.v[1].w;
    let uv = input.uvs.xy;
    var local_time = time * wd.v[3].x;
    if (back_and_forth || (flashing && fade)) {
        // Triangle wave
        local_time = 1.0 - 2.0 * abs(0.5 - fract(local_time));
    }
    if (!alternating_then_full) {
        local_time = fract(local_time);
    }
    let threshold = wd.v[3].y;

    // The pixel stage.
    let diffuse_uvs = uv * wd.v[0].xy;
    let mask_uvs = uv * wd.v[0].zw;

    // Sampled up front: WGSL samples only where control flow is uniform.
    let diffuse_value = textureSample(wd_t0, wd_sampler, diffuse_uvs);
    let mask_sample = wd_neonsign_point(mask_uvs);
    var final_color = diffuse_value.rgb;

    var mask = dot(mask_sample.rgb, wd.v[2].xyz);
    if (mask_from_alpha_channel) {
        mask = diffuse_value.a;
    }

    var color_mask = 0.0;

    if (scrolling) {
        if (mask > 0.05) {
            color_mask = fract(mask * wd.v[2].w - local_time);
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
            color_mask = fract(mask - local_time);
            if (color_mask < 0.9) {
                color_mask = 0.0;
            }
            if (alternating_then_full) {
                let coef = fract(local_time * 0.5) * 1.9;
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

    var output = vec4f(final_color.rgb, final_color.b);

    // ApplyFog with no fog (or BLACKFOG's factor): by ExposureScale.
    output = vec4f(output.rgb * wd_light.parameters.x, output.a);

    return wd_neonsign_blend(output.rgb, output.a, wd.v[4].w);
}
