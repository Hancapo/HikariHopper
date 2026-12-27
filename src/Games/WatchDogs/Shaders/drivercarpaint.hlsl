// Watch Dogs' DriverCarPaint: the G-buffer pass of meta\mesh_drivercarpaint.fx, ported line for line, with
// its variations as flags rather than defines (Rendering/WatchDogs/DriverCarPaint.cs says which), then the deferred
// lighting (common.hlsl). The vehicle is shown undamaged, unburnt and clean: the damage morphing and damage
// texture (DAMAGE_LAST_SPHERE_INDEX, DAMAGE_LAST_PLANE_INDEX, set at run time from collisions), the burn state
// (InstanceMaterialValues.z, zero) and the debug options are left out. The weather is dry: the raindrop ripples and the
// rain occluder are left out, as are skinning (bind pose) and the GlobalReflectionTexture the game picks between (the
// viewer's reflection map stands in). TopBrightening and RimLight are declared but the program never reads them.
// Put after common.hlsl.
//
// Constants (wd.v): 0 SpecularUVTiling1, 1 DamageUVTiling1, 2 DecalUVTiling, 3 DiffuseColor1 and BottomDarkening,
// 4 DiffuseColor2 and Reflectance, 5 SpecularPower (power, a second one, both over 8192), 6 Maskcoef (defects, dust
// opacity, the ripples' intensity, the dual paint's power), 7 DustColor and the alpha test's reference, 8 Intensities
// (the decal's saturation, the damage's normal offset) and DualCarpaint, 9 SPECULARMAP, DECALMAP, ALPHA_TEST.
// Textures: t0 SpecularTexture1 (the wear mask), t1 DamageTexture1 (its blue the alpha test's cut-out), t2 DecalTexture.

// ArtisticConstants.inc.fx's LuminanceCoefficients.
static const float3 wd_drivercarpaint_luminance_coefficients = float3(0.2125, 0.7154, 0.0721);

WdGBuffer wd_drivercarpaint_gbuffer(WdVaryings input, bool front)
{
    bool specular_map = on(wd.v[9].x);
    bool decal_map = on(wd.v[9].y);
    bool alpha_test = on(wd.v[9].z);
    bool dual_carpaint = on(wd.v[8].z);
    // GetMaskCoef, GetSpecularPower, GetDiffuseColor1/2 and GetDustColor at burn state zero: the values as they are.
    float4 mask_coef = wd.v[6];
    float4 specular_power = wd.v[5];

    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 damage_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 delca_uv = switch_group_and_tiling(input.uvs, wd.v[2]);

    // Sample before branching so the texture gradients are defined.
    float4 mask = wd_t0.Sample(wd_sampler, specular_uv);
    float4 damage = wd_t1.Sample(wd_sampler, damage_uv);
    float4 decal = wd_t2.Sample(wd_sampler, delca_uv);

    // The bump map's derivatives (USE_BUMP_MAP, on PC with SPECULARMAP), taken here for the same reason. Undamaged, the
    // bump map's UVs are the mask's.
    float3 position_ws = input.relative;
    float3 dp1 = ddx(position_ws);
    float3 dp2 = ddy(position_ws);
    float2 duv1 = ddx(specular_uv);
    float2 duv2 = ddy(specular_uv);

    float3 vertex_normal = normalize(input.normal);
    if (!front) {
        vertex_normal = -vertex_normal;
    }
    float3 normal = vertex_normal;

    float3 vertex_to_camera_ws = wd_to_camera(input.relative);
    float v_dot_n = dot(vertex_to_camera_ws, normal);

    float3 albedo = wd.v[3].rgb;
    if (dual_carpaint) {
        albedo = lerp(albedo, wd.v[4].rgb, pow(saturate(v_dot_n), mask_coef.w));
    }

    albedo *= 0.5;

    // fake darkening (the vertex stage's): darker facing down, and towards the bottom of the object by BottomDarkening.
    float darkening_factor = input.normal.z * 0.5 + 0.5;
    float darkening_from_height = lerp(1.0, saturate(input.relative.z), wd.v[3].w);
    darkening_factor *= darkening_from_height;

    albedo *= darkening_factor;

    float3 normal_offset = float3(0.0, 0.0, 0.5);

    WdGBuffer g = wd_gbuffer();

    g.specular_mask = 1.0;
    g.reflectance = wd.v[4].w;

    if (decal_map) {
        float luminance = dot(wd_drivercarpaint_luminance_coefficients, decal.rgb);
        decal = float4(lerp((float3)luminance, decal.rgb, wd.v[8].x), decal.a);
        // GetDecalAlbedo unburnt: the decal over the paint by its alpha.
        albedo = lerp(albedo, decal.rgb, decal.a);
    }

    if (specular_map) {
        // Dust
        float dust_intensity = mask.z * mask_coef.y;
        albedo = lerp(albedo, wd.v[7].rgb, dust_intensity);
        g.specular_mask *= 1.0 - dust_intensity;

        // Defect
        float defect_intensity = mask.x * mask_coef.x;
        g.specular_mask *= 1.0 - defect_intensity;

        normal_offset = float3(defect_intensity * (mask.yw * 2.0 - 1.0), normal_offset.z);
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
        float3 normal_ws = normal;

        float3 dp1perp = cross(normal_ws, dp1);
        float3 dp2perp = cross(dp2, normal_ws);

        float3 tangent_ws = dp2perp * duv1.x + dp1perp * duv2.x;
        float3 bitangent_ws = dp2perp * duv1.y + dp1perp * duv2.y;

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

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_drivercarpaint_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[9].z) && g.alpha < wd.v[7].w) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
