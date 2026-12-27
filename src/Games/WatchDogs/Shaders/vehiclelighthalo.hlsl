// Watch Dogs' VehicleLightHalo: meta\mesh_vehiclelighthalo.fx, an unlit forward program (its vertex stage's
// per-vertex terms taken per pixel), ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/VehicleLightHalo.cs says which), blended as BlendingType says. The vehicle is shown undamaged and
// with its lights on: the damage fade (DAMAGE), the electric power's flicker (ELECTRIC_MATERIAL, ELECTRIC_MESH: powered)
// and the run-time intensities (VehicleLightHaloModifier's HaloIntensities, set from which lights are lit: the
// material's own HaloIntensities0..4 stand in) are left out, as are skinning and instancing (bind pose), the vertex
// stage's pull of 5 cm towards the eye (a depth bias the fragment can't move), fog and the debug option.
// Put after common.hlsl.
//
// Constants (wd.v): 0 DiffuseColor1 and HDRMul, 1 DiffuseTiling1 (xy), NormalAttenuationPower and the alpha test's
// reference, 2-6 HaloIntensities0-4, 7 USE_INTENSITIES, ALPHA_TEST, pre-multiplied alpha (BlendingType 4), depth only
// (BlendingType 6, ZMask).
// Textures: t0 DiffuseTexture1.

float4 wd_shade(WdVaryings input, bool front)
{
    bool use_intensities = on(wd.v[7].x);
    bool alpha_test = on(wd.v[7].y);
    bool premultiplied = on(wd.v[7].z);
    bool z_mask = on(wd.v[7].w);

    // USE_UVS: the first UV set by DiffuseTiling1. Sample before branching so the texture gradients are defined.
    float4 final_color = wd_t0.Sample(wd_sampler, input.uvs.xy * wd.v[1].xy);

    // Check if the mesh should be visible: the vertex's alpha picks its light's intensity, five vectors of four.
    float intensity = 1.0;
    if (use_intensities) {
        float id_inc = 1.0 / 20.0;
        float id = (input.colour.a + 0.5 * id_inc) * 5.0;
        float cst_idx = floor(id);
        float channel = id - cst_idx;
        cst_idx += 0.5;
        channel = channel * 4.0;

        float4 intensities = wd.v[2];
        intensities = (cst_idx > 1.0 ? wd.v[3] : intensities);
        intensities = (cst_idx > 2.0 ? wd.v[4] : intensities);
        intensities = (cst_idx > 3.0 ? wd.v[5] : intensities);
        intensities = (cst_idx > 4.0 ? wd.v[6] : intensities);

        intensity = intensities.x;
        intensity = (channel > 1.0 ? intensities.y : intensity);
        intensity = (channel > 2.0 ? intensities.z : intensity);
        intensity = (channel > 3.0 ? intensities.w : intensity);
    }

    // The vertex stage collapses a light that is off.
    if (intensity <= 0.03 || z_mask) {
        discard;
    }

    float3 color = input.colour.rgb * intensity;

    // Fainter as it turns from the eye.
    float normal_attn = pow(saturate(dot(normalize(input.normal), wd_to_camera(input.relative))), wd.v[1].z);

    final_color = float4(final_color.rgb * wd.v[0].rgb * color, final_color.a);
    final_color = float4(final_color.rgb * wd.v[0].w, final_color.a);

    final_color *= normal_attn;

    // RETURNWITHALPHA2COVERAGE's clip(alpha - ALPHA_REF_VALUE) under ALPHA_TEST.
    if (alpha_test && final_color.a < wd.v[1].w) {
        discard;
    }

    // ApplyFog with no fog: by ExposureScale.
    float3 colour = final_color.rgb * wd_light.parameters.x;

    // Pre-multiplied (One, OneMinusSrcAlpha) as SrcAlpha, OneMinusSrcAlpha: the colour over its alpha.
    if (premultiplied) {
        colour = colour / max(final_color.a, 1.0 / 256.0);
    }
    return wd_output(colour, final_color.a);
}
