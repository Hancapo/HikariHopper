// Watch Dogs' VehicleLightHalo: meta\mesh_vehiclelighthalo.fx, an unlit forward program (its vertex stage's
// per-vertex terms taken per pixel), ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/VehicleLightHalo.cs says which), blended as BlendingType says. The vehicle is shown undamaged and
// with its lights on: the damage fade (DAMAGE), the electric power's flicker (ELECTRIC_MATERIAL, ELECTRIC_MESH: powered)
// and the run-time intensities (VehicleLightHaloModifier's HaloIntensities, set from which lights are lit: the
// material's own HaloIntensities0..4 stand in) are left out, as are skinning and instancing (bind pose), the vertex
// stage's pull of 5 cm towards the eye (a depth bias the fragment can't move), fog and the debug option.
// Put after common.wgsl.
//
// Constants (wd.v): 0 DiffuseColor1 and HDRMul, 1 DiffuseTiling1 (xy), NormalAttenuationPower and the alpha test's
// reference, 2-6 HaloIntensities0-4, 7 USE_INTENSITIES, ALPHA_TEST, pre-multiplied alpha (BlendingType 4), depth only
// (BlendingType 6, ZMask).
// Textures: t0 DiffuseTexture1.

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let use_intensities = on(wd.v[7].x);
    let alpha_test = on(wd.v[7].y);
    let premultiplied = on(wd.v[7].z);
    let z_mask = on(wd.v[7].w);

    // USE_UVS: the first UV set by DiffuseTiling1. Sampled up front: WGSL samples only where control flow is uniform.
    var final_color = textureSample(wd_t0, wd_sampler, input.uvs.xy * wd.v[1].xy);

    // Check if the mesh should be visible: the vertex's alpha picks its light's intensity, five vectors of four.
    var intensity = 1.0;
    if (use_intensities) {
        let id_inc = 1.0 / 20.0;
        let id = (input.colour.a + 0.5 * id_inc) * 5.0;
        var cst_idx = floor(id);
        var channel = id - cst_idx;
        cst_idx += 0.5;
        channel = channel * 4.0;

        var intensities = wd.v[2];
        intensities = select(intensities, wd.v[3], cst_idx > 1.0);
        intensities = select(intensities, wd.v[4], cst_idx > 2.0);
        intensities = select(intensities, wd.v[5], cst_idx > 3.0);
        intensities = select(intensities, wd.v[6], cst_idx > 4.0);

        intensity = intensities.x;
        intensity = select(intensity, intensities.y, channel > 1.0);
        intensity = select(intensity, intensities.z, channel > 2.0);
        intensity = select(intensity, intensities.w, channel > 3.0);
    }

    // The vertex stage collapses a light that is off.
    if (intensity <= 0.03 || z_mask) {
        discard;
    }

    let color = input.colour.rgb * intensity;

    // Fainter as it turns from the eye.
    let normal_attn = pow(saturate(dot(normalize(input.normal), wd_to_camera(input.relative))), wd.v[1].z);

    final_color = vec4f(final_color.rgb * wd.v[0].rgb * color, final_color.a);
    final_color = vec4f(final_color.rgb * wd.v[0].w, final_color.a);

    final_color *= normal_attn;

    // RETURNWITHALPHA2COVERAGE's clip(alpha - ALPHA_REF_VALUE) under ALPHA_TEST.
    if (alpha_test && final_color.a < wd.v[1].w) {
        discard;
    }

    // ApplyFog with no fog: by ExposureScale.
    var colour = final_color.rgb * wd_light.parameters.x;

    // Pre-multiplied (One, OneMinusSrcAlpha) as SrcAlpha, OneMinusSrcAlpha: the colour over its alpha.
    if (premultiplied) {
        colour = colour / max(final_color.a, 1.0 / 256.0);
    }
    return wd_output(colour, final_color.a);
}
