// Watch Dogs' DriverNexusmon: the forward pass of meta\mesh_drivernexusmon.fx (FORWARD_LIGHTING), ported
// line for line, with its variations as flags rather than defines (Rendering/WatchDogs/DriverNexusmon.cs says which).
// It lights itself rather than by the scene's light: one unshadowed light of its own (UserDefinedLightDirection, colour
// and intensity) through Lighting.inc.fx's ProcessLight with no specular fresnel, or the Gooch shading's tones, plus its
// own ambient colour and the rim light. Its colour isn't scaled by ExposureScale: the program applies no fog
// (ApplyFog is what scales a forward program's colour), so it writes its colour as it is. Left out: the AR collision
// effect (HAS_MODIFIER, added by a gameplay modifier: the vertex jitter and the screen-space clip), skinning (bind pose),
// instancing and the debug lighting (DEBUGLIGHTING, a white albedo). SpecularColor (times the map's colour) is computed
// by the program but never used, and DiffuseColor isn't read. The textures are sampled with the viewer's sampler, not
// the descriptor's ColorClamp. Put after common.hlsl.
//
// Constants (wd.v): 0 DiffuseUVTiling, 1 SpecularUVTiling, 2 SpecularPower (power, a second one, both over 8192),
// 3 Reflectance and RimWidthControl, 4 UserDefinedLightDirection and UserDefinedLightIntensity, 5 UserDefinedLightColor
// and MidToneColorIntensity, 6 UserDefinedAmbientColor and RimLightColorIntensity, 7 LiteColor, 8 DarkColor, 9 WarmColor,
// 10 CoolColor, 11 GoochColorIntensity (lite, dark, warm, cool), 12 MidToneColor, 13 RimLightColor, 14 SPECULARMAP,
// GOOCHSHADING, GOOCHSHADING_ADDMIDTONECOLOR, RIMLIGHTING.
// Textures: t0 DiffuseTexture, t1 SpecularTexture (red the gloss, blue the specular mask).

// Gooch Shading
float3 wd_drivernexusmon_lerp3(float3 a, float3 b, float3 c, float t)
{
    float n = 2.0 * t - 1.0;
    return (n <= 0.0 ? lerp(b, a, -n) : lerp(b, c, n));
}

float4 wd_shade(WdVaryings input, bool front)
{
    bool specular_map = on(wd.v[14].x);
    bool gooch_shading = on(wd.v[14].y);
    bool add_mid_tone_color = on(wd.v[14].z);
    bool rim_lighting = on(wd.v[14].w);

    float2 albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[1]);

    // Sample before branching so the texture gradients are defined.
    float3 albedo = wd_t0.Sample(wd_sampler, albedo_uv).rgb;
    float4 specular_texture = wd_t1.Sample(wd_sampler, specular_uv);

    float3 normal = input.normal;
    normal = normalize(normal);

    float specular_mask = 1.0;
    float glossiness = wd.v[2].x;
    if (specular_map) {
        specular_mask = specular_texture.b;
        glossiness = specular_texture.r;
        float gloss_max = wd.v[2].z;
        float gloss_min = wd.v[2].w;
        float gloss_range = gloss_max - gloss_min;
        glossiness = gloss_min + glossiness * gloss_range;
    }

    // materialContext.specularPower = exp2(13 * glossiness). Without a map the program takes SpecularPower.x (the power
    // itself) for the glossiness, which overflows to an infinitely narrow highlight: capped at the 8192 a glossiness of
    // one gives.
    float specular_power = exp2(min(13.0 * glossiness, 13.0));

    float3 vertex_to_camera_norm = wd_to_camera(input.relative);

    float3 light_direction = normalize(wd.v[4].xyz);
    float3 light_front_color = wd.v[5].rgb * wd.v[4].w;
    float3 vertex_to_light_norm = -light_direction;

    float3 diffuse_sum = (float3)0.0;
    float3 specular_sum = (float3)0.0;
    float3 output_color = (float3)0.0;

    // ComputeSpecular with Specular_Fresnel_None: Schlick's with a reflectance of one is one.
    float specular_attenuation = wd_specular(normal, vertex_to_camera_norm, vertex_to_light_norm, specular_power, 1.0, specular_mask);

    if (gooch_shading) {
        float3 lite_color = wd.v[7].rgb * wd.v[11].x;
        float3 dark_color = wd.v[8].rgb * wd.v[11].y;
        float3 warm_color = wd.v[9].rgb * wd.v[11].z;
        float3 cool_color = wd.v[10].rgb * wd.v[11].w;

        // gooch diffuse: half-Lambert for this type of shading
        float3 facing_attenuation = wd_clamp_facing(dot(normal, vertex_to_light_norm), true, false, false);
        float3 surf_color = lerp(dark_color, lite_color, facing_attenuation.x);
        float3 tone_color = lerp(cool_color, warm_color, facing_attenuation.x);
        if (add_mid_tone_color) {
            float3 mid_tone = wd.v[12].rgb * wd.v[5].w;
            surf_color = wd_drivernexusmon_lerp3(dark_color, mid_tone, lite_color, facing_attenuation.x);
            tone_color = wd_drivernexusmon_lerp3(cool_color, mid_tone, warm_color, facing_attenuation.x);
        }
        diffuse_sum += surf_color + tone_color;

        // specular
        specular_sum += specular_attenuation * light_front_color;
    } else {
        // ProcessLight with the light unshadowed (sunShadow one, no back colour): its front colour by facing.
        float intensity = dot(normal, vertex_to_light_norm);
        float3 facing_attenuation = wd_clamp_facing(intensity, false, false, false);
        diffuse_sum += lerp((float3)0.0, light_front_color, facing_attenuation);
        specular_sum += specular_attenuation * light_front_color;

        float3 ambient = wd.v[6].rgb;
        output_color += albedo * ambient;
    }

    // Rim Lighting
    if (rim_lighting) {
        float3 rim_color = wd.v[13].rgb * wd.v[6].w;
        float ndotv = saturate(dot(normal, vertex_to_camera_norm));
        float facing_attenuation = 1.0 - ndotv;
        float rim = smoothstep(1.0 - wd.v[3].w, 1.0, facing_attenuation);
        diffuse_sum += rim * rim_color;
    }

    output_color += albedo * diffuse_sum;
    output_color += specular_sum;

    return wd_output(output_color, 1.0);
}
