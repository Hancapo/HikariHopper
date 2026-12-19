// Watch Dogs' DriverCarPaint: the G-buffer pass of meta\mesh_drivercarpaint.fx, ported line for line, with
// its variations as flags rather than defines (Rendering/WatchDogs/DriverCarPaint.cs says which), then the deferred
// lighting (common.wgsl). The vehicle is shown undamaged, unburnt and clean: the damage morphing and damage
// texture (DAMAGE_LAST_SPHERE_INDEX, DAMAGE_LAST_PLANE_INDEX, set at run time from collisions), the burn state
// (InstanceMaterialValues.z, zero) and the debug options are left out. The weather is dry: the raindrop ripples and the
// rain occluder are left out, as are skinning (bind pose) and the GlobalReflectionTexture the game picks between (the
// viewer's reflection map stands in). TopBrightening and RimLight are declared but the program never reads them.
// Put after common.wgsl.
//
// Constants (wd.v): 0 SpecularUVTiling1, 1 DamageUVTiling1, 2 DecalUVTiling, 3 DiffuseColor1 and BottomDarkening,
// 4 DiffuseColor2 and Reflectance, 5 SpecularPower (power, a second one, both over 8192), 6 Maskcoef (defects, dust
// opacity, the ripples' intensity, the dual paint's power), 7 DustColor and the alpha test's reference, 8 Intensities
// (the decal's saturation, the damage's normal offset) and DualCarpaint, 9 SPECULARMAP, DECALMAP, ALPHA_TEST.
// Textures: t0 SpecularTexture1 (the wear mask), t1 DamageTexture1 (its blue the alpha test's cut-out), t2 DecalTexture.

// ArtisticConstants.inc.fx's LuminanceCoefficients.
const wd_drivercarpaint_luminance_coefficients = vec3f(0.2125, 0.7154, 0.0721);

fn wd_drivercarpaint_gbuffer(input: WdVaryings, front: bool) -> WdGBuffer {
    let specular_map = on(wd.v[9].x);
    let decal_map = on(wd.v[9].y);
    let alpha_test = on(wd.v[9].z);
    let dual_carpaint = on(wd.v[8].z);
    // GetMaskCoef, GetSpecularPower, GetDiffuseColor1/2 and GetDustColor at burn state zero: the values as they are.
    let mask_coef = wd.v[6];
    let specular_power = wd.v[5];

    let specular_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let damage_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    let delca_uv = switch_group_and_tiling(input.uvs, wd.v[2]);

    // Sampled up front: WGSL samples only where control flow is uniform.
    let mask = textureSample(wd_t0, wd_sampler, specular_uv);
    let damage = textureSample(wd_t1, wd_sampler, damage_uv);
    var decal = textureSample(wd_t2, wd_sampler, delca_uv);

    // The bump map's derivatives (USE_BUMP_MAP, on PC with SPECULARMAP), taken here for the same reason. Undamaged, the
    // bump map's UVs are the mask's.
    let position_ws = input.relative;
    let dp1 = dpdx(position_ws);
    let dp2 = dpdy(position_ws);
    let duv1 = dpdx(specular_uv);
    let duv2 = dpdy(specular_uv);

    var vertex_normal = normalize(input.normal);
    if (!front) {
        vertex_normal = -vertex_normal;
    }
    var normal = vertex_normal;

    let vertex_to_camera_ws = wd_to_camera(input.relative);
    let v_dot_n = dot(vertex_to_camera_ws, normal);

    var albedo = wd.v[3].rgb;
    if (dual_carpaint) {
        albedo = mix(albedo, wd.v[4].rgb, pow(saturate(v_dot_n), mask_coef.w));
    }

    albedo *= 0.5;

    // fake darkening (the vertex stage's): darker facing down, and towards the bottom of the object by BottomDarkening.
    var darkening_factor = input.normal.z * 0.5 + 0.5;
    let darkening_from_height = mix(1.0, saturate(input.relative.z), wd.v[3].w);
    darkening_factor *= darkening_from_height;

    albedo *= darkening_factor;

    var normal_offset = vec3f(0.0, 0.0, 0.5);

    var g = wd_gbuffer();

    g.specular_mask = 1.0;
    g.reflectance = wd.v[4].w;

    if (decal_map) {
        let luminance = dot(wd_drivercarpaint_luminance_coefficients, decal.rgb);
        decal = vec4f(mix(vec3f(luminance), decal.rgb, wd.v[8].x), decal.a);
        // GetDecalAlbedo unburnt: the decal over the paint by its alpha.
        albedo = mix(albedo, decal.rgb, decal.a);
    }

    if (specular_map) {
        // Dust
        let dust_intensity = mask.z * mask_coef.y;
        albedo = mix(albedo, wd.v[7].rgb, dust_intensity);
        g.specular_mask *= 1.0 - dust_intensity;

        // Defect
        let defect_intensity = mask.x * mask_coef.x;
        g.specular_mask *= 1.0 - defect_intensity;

        normal_offset = vec3f(defect_intensity * (mask.yw * 2.0 - 1.0), normal_offset.z);
    }

    // Damage: undamaged, only the alpha test reads the damage texture (its blue the cut-out).
    if (alpha_test) {
        g.alpha = 1.0 - damage.z;
    }

    g.albedo = albedo;
    g.ambient_occlusion = input.colour.a;

    // Using Christian Schuler work to compute cotangent frame.
    // http://www.thetenthplanet.de/archives/1180
    if (specular_map) {
        let normal_ws = normal;

        let dp1perp = cross(normal_ws, dp1);
        let dp2perp = cross(dp2, normal_ws);

        var tangent_ws = dp2perp * duv1.x + dp1perp * duv2.x;
        var bitangent_ws = dp2perp * duv1.y + dp1perp * duv2.y;

        // To avoid NaN when UVs are not changing much on the surface (ddx/ddy = 0)
        tangent_ws.z += 0.00000000001;
        bitangent_ws.z += 0.00000000001;

        tangent_ws = normalize(tangent_ws);
        bitangent_ws = normalize(bitangent_ws);

        normal = normalize(normal_offset.x * tangent_ws + normal_offset.y * bitangent_ws + normal_offset.z * normal_ws);
    }

    g.normal = normal;
    g.glossiness = specular_power.z;
    // GetHighFrequencyNormalMask: off where the interpolated normal shortens (a crease the normal can't follow).
    g.specular_mask *= smoothstep(0.98, 0.99, length(input.normal));
    return g;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let g = wd_drivercarpaint_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[9].z) && g.alpha < wd.v[7].w) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
