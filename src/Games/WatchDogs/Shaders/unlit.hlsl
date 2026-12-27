// Unlit animates the texture UVs on the scene clock and applies the selected time-of-day curve.
// DiffuseTexture1 stands in for video. Reflections and depth intersection highlights are omitted.
//
// Constants (wd.v): 0 DiffuseTiling1, DiffuseUV1 and HDRMul, 1 DiffuseColor1 and InverseNormalAttenuation,
// 2 UVAnimControlFlags (scrolling, flipbook, ping-pong scrolling, rotation), 3 UVAnimControlParams (speed U, speed V,
// angular speed, flipbook speed), 4 NormalAttenuationPower, the alpha test's reference and the blending (0 opaque or by
// alpha, 1 added, 2 premultiplied alpha, 3 no colour: ZMask and WaterMask), 5 VERTEX_COLOR, ATTENUATION, ALPHA_TEST,
// AFFECTED_BY_EXPOSURE, 6 AFFECTED_BY_TIMEOFDAY, 7 LightIntensityCurveSel, 8 LightOffColor.
// Textures: t0 DiffuseTexture1.

// What the blending (wd.v[4].z) makes of the colour and its alpha for the viewer's blends: the game's additive one adds
// the colour whatever its alpha (One, One), a premultiplied one adds it under the alpha's cover.
float4 wd_unlit_blend(float3 colour, float alpha, float blending)
{
    if (blending > 2.5) {
        discard;
    }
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
    bool vertex_color = on(wd.v[5].x);
    bool attenuation = on(wd.v[5].y);
    bool alpha_test = on(wd.v[5].z);
    bool affected_by_exposure = on(wd.v[5].w);
    float4 uv_anim_control_flags = wd.v[2];
    float4 uv_anim_control_params = wd.v[3];
    float time = wd_light.parameters.w;

    // The vertex stage's UVs, on the set DiffuseUV1 picks, animated.
    float2 uv = (wd.v[0].z != 0.0 ? input.uvs.zw : input.uvs.xy);
    if (uv_anim_control_flags.x > 0.0) {
        uv.x += time * uv_anim_control_params.x;
        uv.y += time * uv_anim_control_params.y;
    }
    if (uv_anim_control_flags.y > 0.0) {
        uv.x = (uv.x + floor(time * uv_anim_control_params.x)) * uv_anim_control_params.w;
        uv.y += time * uv_anim_control_params.y;
    }
    if (uv_anim_control_flags.z > 0.0) {
        uv.x += cos(time) * uv_anim_control_params.x;
        uv.y += sin(time) * uv_anim_control_params.y;
    }
    if (uv_anim_control_flags.w > 0.0) {
        float angular_speed = uv_anim_control_params.z;
        float2 rotated_uv = (float2)0;
        rotated_uv.x = (cos(time * angular_speed) * uv.x) - (sin(time * angular_speed) * uv.y);
        rotated_uv.y = (sin(time * angular_speed) * uv.x) + (cos(time * angular_speed) * uv.y);
        uv = rotated_uv;
    }
    uv = uv * wd.v[0].xy;

    // Sample before branching so the texture gradients are defined.
    float4 final_color = wd_t0.Sample(wd_sampler, uv);

    // The vertex stage's colour: DiffuseColor1 by HDRMul (unfaded), by the vertex's, faded by facing.
    float hdr_mul_faded = wd.v[0].w;
    float4 color = float4(wd.v[1].rgb * hdr_mul_faded, 1.0);
    if (vertex_color) {
        color = float4(color.rgb * input.colour.rgb, input.colour.a);
    }
    if (attenuation) {
        float3 vertex_to_camera_ws = wd_to_camera(input.relative);
        color *= pow(abs(wd.v[1].w - abs(dot(normalize(input.normal), vertex_to_camera_ws))), wd.v[4].x);
    }

    final_color *= color;

    // Not affected by exposure: by ExposedWhitePointOverExposureScale, which ApplyFog's ExposureScale then leaves at the
    // exposed white point (set in code: one). Not affected by auto exposure either: the viewer has none to cancel.
    float3 rgb = final_color.rgb;
    float exposed_white_point_over_exposure_scale = 1.0 / wd_light.parameters.x;
    if (on(wd.v[6].x)) {
        // Switched off, by LightOffColor with the exposure cancelled, so that it looks the same at any hour.
        rgb *= lerp(wd.v[8].rgb * exposed_white_point_over_exposure_scale, (float3)1.0, wd_switched_on(input.placement, wd.v[7]));
    }
    if (!affected_by_exposure) {
        rgb *= exposed_white_point_over_exposure_scale;
    }

    // ApplyFog with no fog: by ExposureScale.
    rgb *= wd_light.parameters.x;

    // APPLYALPHA2COVERAGE: ALPHA_TEST's clip.
    if (alpha_test && final_color.a < wd.v[4].y) {
        discard;
    }

    return wd_unlit_blend(rgb, final_color.a, wd.v[4].z);
}
