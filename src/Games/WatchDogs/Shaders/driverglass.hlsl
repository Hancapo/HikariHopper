// Watch Dogs' DriverGlass: the forward lit pass of meta\mesh_driverglass.fx (LIGHTING: the sun and the
// ambient in one), ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/DriverGlass.cs says which). Its ProcessLighting and ProcessAmbient are common.hlsl's
// wd_forward_light (the sun's diffuse and specular, the sky's ambient), its ProcessReflection the viewer's reflection map
// by the game's paraboloid, fresnel, gloss and specular occlusion. The vehicle is shown undamaged, unburnt and clean:
// the damage morphing, the damage states' UV slide (DAMAGE_STATES' index, zero), the burn state
// (InstanceMaterialValues.z), the run-time dirt (.x) and instance opacity (.y) are left out (zero), as are skinning and
// instancing (bind pose), fog, the static lighting gradient (UseStaticLighting, its colour set in code from the time of
// day), the static cube reflections (REFLECTION_STATIC, its transition and the ReflectionTexture override: the viewer's
// map stands in), the ambient probes' influence on the reflection (REFLECTION_AFFECTED_BY_DAYLIGHT's
// ReflectionGIControl, set in code) and the debug options. Put after common.hlsl.
//
// The game blends it One, SrcAlpha (its colour premultiplied, its alpha what lets through); the viewer blends SrcAlpha,
// OneMinusSrcAlpha, so wd_shade returns the colour over the coverage (one minus that alpha) and the coverage.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 SpecularUVTiling1, 2 NormalUVTiling1, 3 SpecularPower (power, a second one,
// both over 8192), 4 TintColor and NormalIntensity, 5 Dust (colour, opacity), 6 Opacity (the slider, the instance
// opacity's support) and Reflectance (value, fresnel bias), 7 the UV slide of the damage state shown (xy),
// 8 DIFFUSETEXTURE, USE_DIFFUSE_AS_ALPHA, SPECULARMAP, NORMALMAP.
// Textures: t0 DiffuseTexture1, t1 SpecularTexture1 (the mask), t2 NormalTexture1.

float4 wd_shade(WdVaryings input, bool front)
{
    bool diffuse_texture_on = on(wd.v[8].x);
    bool use_diffuse_as_alpha = on(wd.v[8].y);
    bool specular_map = on(wd.v[8].z);
    bool normal_map = on(wd.v[8].w);
    // GetSpecularPower, GetTintColor, GetDust and GetDiffuseColor at burn state zero: the values as they are.
    float4 specular_power = wd.v[3];
    float4 dust = wd.v[5];
    float2 opacity = wd.v[6].xy;
    float2 reflectance = wd.v[6].zw;

    // ApplyDamageStateToUVs: undamaged, the slide of the state shown.
    float2 diffuse_uv = switch_group_and_tiling(input.uvs, wd.v[0]) + wd.v[7].xy;
    float2 mask_uv = switch_group_and_tiling(input.uvs, wd.v[1]) + wd.v[7].xy;
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]) + wd.v[7].xy;

    // Sample before branching so the texture gradients are defined.
    float4 diffuse_sample = wd_t0.Sample(wd_sampler, diffuse_uv);
    float4 mask_sample = wd_t1.Sample(wd_sampler, mask_uv);
    float3 normal_sample = wd_uncompress_normal_map(wd_t2.Sample(wd_sampler, normal_uv));

    float3 normal_ws = (float3)0;
    if (normal_map) {
        float3 normal_ts = float3(normal_sample.xy * wd.v[4].w, normal_sample.z);
        normal_ws = normalize(wd_tangent_to_world(input, normal_ts));
    } else {
        normal_ws = normalize(input.normal);
    }

    if (!front) {
        normal_ws = -normal_ws;
    }

    float4 diffuse_texture = float4(1.0, 1.0, 1.0, 0.5);
    if (diffuse_texture_on) {
        diffuse_texture = diffuse_sample;
    }

    float4 mask = float4(1.0, 0.0, 1.0, 1.0);
    float glossiness = specular_power.z;
    if (specular_map) {
        mask = mask_sample;
        float gloss_max = specular_power.z;
        float gloss_min = specular_power.w;
        float gloss_range = gloss_max - gloss_min;
        glossiness = gloss_min + mask.r * gloss_range;
    }

    // Per-vertex opacity stored in alpha
    float tint_opacity = opacity.x;
    tint_opacity *= input.colour.a;

    if (use_diffuse_as_alpha) {
        tint_opacity *= diffuse_texture.g;
    } else {
        tint_opacity += diffuse_texture.a * 2.0 - 1.0;
        tint_opacity = saturate(tint_opacity);
    }

    // The instance's opacity (InstanceMaterialValues.y) is set at run time: none.
    tint_opacity = max(tint_opacity, 0.0 * opacity.y);

    float3 tint_albedo = wd.v[4].rgb * diffuse_texture.rgb;

    // The run-time dirt (InstanceMaterialValues.x) is zero: the dust by its opacity alone.
    float dust_opacity = mask.y * saturate(0.0 + dust.w);

    float3 final_albedo = (1.0 - dust_opacity) * (tint_albedo * tint_opacity) + dust.rgb * dust_opacity;
    float final_inv_opacity = (1.0 - dust_opacity) * (1.0 - tint_opacity);

    float spec_factor = 1.0;
    if (!normal_map) {
        // GetHighFrequencyNormalMask: off where the interpolated normal shortens.
        spec_factor = smoothstep(0.98, 0.99, length(input.normal));
    }

    float specular_intensity = mask.w * spec_factor;
    float material_specular_power = exp2(13.0 * glossiness);
    float material_reflectance = reflectance.x * mask.z;

    // ProcessReflection, dynamic (the paraboloid): with the fresnel bias, then its paraboloid stretch, fresnel, gloss
    // and specular occlusion; reflectionIntensity is one.
    float3 to_camera = wd_to_camera(input.relative);
    // Apply fresnel bias for reflection computation
    float reflection_reflectance = saturate(material_reflectance + reflectance.y);
    float reflection_glossiness = saturate(glossiness + reflectance.y);
    float3 reflected_ws = reflect(-to_camera, normal_ws);
    // Stretch the outer part of the paraboloid to avoid black reflection
    float paraboloid_fade_start_z = 0.1;
    float paraboloid_fade_end_z = -0.3;
    float paraboloid_fade_z_range = paraboloid_fade_start_z - paraboloid_fade_end_z;
    float paraboloid_fade_max_z_offset = paraboloid_fade_z_range - paraboloid_fade_start_z;
    float paraboloid_stretch_amount = paraboloid_fade_max_z_offset * saturate((paraboloid_fade_start_z - reflected_ws.z) / paraboloid_fade_z_range);
    float3 paraboloid_reflected_ws = reflected_ws + float3(0.0, 0.0, paraboloid_stretch_amount * max(0.0, normal_ws.z));
    // GetParaboloidReflection: the upper paraboloid only.
    float3 reflection = (float3)0.0;
    if (paraboloid_reflected_ws.z > 0.0) {
        reflection = wd_environment(normalize(paraboloid_reflected_ws), reflection_glossiness);
    }
    float reflection_fresnel = wd_reflection_fresnel(normal_ws, to_camera, reflection_glossiness, reflection_reflectance);
    reflection *= reflection_fresnel;
    // Mask reflection by gloss (not PBR per say, per easier to control)
    reflection *= reflection_glossiness;
    // Mask reflection by specOcclusion
    reflection *= specular_intensity;
    float reflection_intensity = saturate(reflection_fresnel);

    // The sun and the ambient, the albedo through what the reflection leaves, the specular less where dust is.
    float specular_scale = saturate(1.0 - dust_opacity * 2.0);
    WdForwardInput lighting = (WdForwardInput)0;
    lighting.albedo = final_albedo * (1.0 - reflection_intensity);
    lighting.normal = normal_ws;
    lighting.reflection = (float3)0.0;
    lighting.specular = (float3)(specular_intensity * specular_scale);
    lighting.specular_power = material_specular_power;
    lighting.reflectance = material_reflectance;
    lighting.ambient_occlusion = 1.0;
    lighting.half_lambert = false;

    // AddFog with no fog: by ExposureScale.
    float3 output_colour = wd_forward_light(lighting, input.relative) + reflection * specular_scale * wd_light.parameters.x;
    float output_alpha = final_inv_opacity * (1.0 - reflection_intensity);

    // One, SrcAlpha as SrcAlpha, OneMinusSrcAlpha: what covers, and the colour over it (never quite zero, so the
    // specular on clear glass survives the division).
    float coverage = max(1.0 - output_alpha, 1.0 / 256.0);
    return wd_output(output_colour / coverage, coverage);
}
