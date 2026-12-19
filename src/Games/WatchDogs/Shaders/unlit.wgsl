// Watch Dogs' Unlit: the colour pass of meta\mesh_unlit.fx (its forward MainPS, with the vertex stage's
// colour and UVs worked per pixel), ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/Unlit.cs says which), blended as its BlendingType says. Its colour goes out by ExposureScale as
// ApplyFog's pre-lerped fog leaves it with no fog. Time is set in code: nought, so the UV animations stand at their start.
// The lights are on (ELECTRIC_MATERIAL, ELECTRIC_MESH and AFFECTED_BY_TIMEOFDAY leave the colour as it is). Left out: the
// video texture (VIDEO_MAP_BASE: DiffuseTexture1 stands in for the Bink video), the static cube reflection (REFLECTION),
// the depth intersection highlight (it reads the depth buffer), the distance fade (FadeoutParams, from the object's world
// position), the fog, skinning, instancing, the paraboloid reflection and debug passes. Put after common.wgsl.
//
// Constants (wd.v): 0 DiffuseTiling1, DiffuseUV1 and HDRMul, 1 DiffuseColor1 and InverseNormalAttenuation,
// 2 UVAnimControlFlags (scrolling, flipbook, ping-pong scrolling, rotation), 3 UVAnimControlParams (speed U, speed V,
// angular speed, flipbook speed), 4 NormalAttenuationPower, the alpha test's reference and the blending (0 opaque or by
// alpha, 1 added, 2 premultiplied alpha, 3 no colour: ZMask and WaterMask), 5 VERTEX_COLOR, ATTENUATION, ALPHA_TEST,
// AFFECTED_BY_EXPOSURE.
// Textures: t0 DiffuseTexture1.

// What the blending (wd.v[4].z) makes of the colour and its alpha for the viewer's blends: the game's additive one adds
// the colour whatever its alpha (One, One), a premultiplied one adds it under the alpha's cover.
fn wd_unlit_blend(colour: vec3f, alpha: f32, blending: f32) -> vec4f {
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

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let vertex_color = on(wd.v[5].x);
    let attenuation = on(wd.v[5].y);
    let alpha_test = on(wd.v[5].z);
    let affected_by_exposure = on(wd.v[5].w);
    let uv_anim_control_flags = wd.v[2];
    let uv_anim_control_params = wd.v[3];
    // Time is set in code.
    let time = 0.0;

    // The vertex stage's UVs, on the set DiffuseUV1 picks, animated.
    var uv = select(input.uvs.xy, input.uvs.zw, wd.v[0].z != 0.0);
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
        let angular_speed = uv_anim_control_params.z;
        var rotated_uv: vec2f;
        rotated_uv.x = (cos(time * angular_speed) * uv.x) - (sin(time * angular_speed) * uv.y);
        rotated_uv.y = (sin(time * angular_speed) * uv.x) + (cos(time * angular_speed) * uv.y);
        uv = rotated_uv;
    }
    uv = uv * wd.v[0].xy;

    // Sampled up front: WGSL samples only where control flow is uniform.
    var final_color = textureSample(wd_t0, wd_sampler, uv);

    // The vertex stage's colour: DiffuseColor1 by HDRMul (unfaded), by the vertex's, faded by facing.
    let hdr_mul_faded = wd.v[0].w;
    var color = vec4f(wd.v[1].rgb * hdr_mul_faded, 1.0);
    if (vertex_color) {
        color = vec4f(color.rgb * input.colour.rgb, input.colour.a);
    }
    if (attenuation) {
        let vertex_to_camera_ws = wd_to_camera(input.relative);
        color *= pow(abs(wd.v[1].w - abs(dot(normalize(input.normal), vertex_to_camera_ws))), wd.v[4].x);
    }

    final_color *= color;

    // Not affected by exposure: by ExposedWhitePointOverExposureScale, which ApplyFog's ExposureScale then leaves at the
    // exposed white point (set in code: one). Not affected by auto exposure either: the viewer has none to cancel.
    var rgb = final_color.rgb;
    if (!affected_by_exposure) {
        let exposed_white_point = 1.0;
        rgb *= exposed_white_point / wd_light.parameters.x;
    }

    // ApplyFog with no fog: by ExposureScale.
    rgb *= wd_light.parameters.x;

    // APPLYALPHA2COVERAGE: ALPHA_TEST's clip.
    if (alpha_test && final_color.a < wd.v[4].y) {
        discard;
    }

    return wd_unlit_blend(rgb, final_color.a, wd.v[4].z);
}
