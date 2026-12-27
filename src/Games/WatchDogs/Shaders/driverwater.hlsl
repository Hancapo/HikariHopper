// DriverWater scrolls four normal samples and the specular mask on the scene clock.
// It approximates the waves per pixel and treats the water as deep. The open water plane
// has its own depth, reflection and refraction pass.
//
// Constants (wd.v): 0 NormalUVTiling1, 1 SpecularUVTiling1, 2 SpecularPower (power, a second one, both over 8192),
// 3 WaterParameters1 (wave amplitude, wave speed, ripples, normal map speed), 4 WaterParameters2 (opacity, mask
// intensity, mask speed), 5 DiffuseColor1 and Reflectance, 6 DiffuseColor2 and NormalIntensity, 7 whether NormalTexture1
// is there (a missing one reads flat, not white).
// Textures: t0 NormalTexture1, t1 SpecularTexture1 (the mask).

// Sampled where the vertex shader's world position is: the position the viewer draws relative to its origin.
float3 wd_driverwater_position_ws(WdVaryings input)
{
    return input.relative + scene.origin.xyz;
}

// ProcessReflection's paraboloid for a dynamic reflection: the reflected vector stretched so the paraboloid's rim
// doesn't reflect black, then GetParaboloidReflection: the upper half only, faded to black towards the rim the sharper
// the glossier (ComputeParaboloidProjectionTexCoords' fadeFactor), by paraboloidIntensity. The map is the viewer's.
float3 wd_driverwater_paraboloid_reflection(float3 reflected_ws, float3 normal, float glossiness, float paraboloid_intensity)
{
    // Stretch the outer part of the paraboloid to avoid black reflection
    float paraboloid_fade_start_z = 0.1;
    float paraboloid_fade_end_z = -0.3;
    float paraboloid_fade_z_range = paraboloid_fade_start_z - paraboloid_fade_end_z;
    float paraboloid_fade_max_z_offset = paraboloid_fade_z_range - paraboloid_fade_start_z;
    float paraboloid_stretch_amount = paraboloid_fade_max_z_offset * saturate((paraboloid_fade_start_z - reflected_ws.z) / paraboloid_fade_z_range);
    float3 paraboloid_reflected_ws = reflected_ws + float3(0.0, 0.0, paraboloid_stretch_amount * max(0.0, normal.z));

    float3 r = normalize(paraboloid_reflected_ws);
    // UV range is [-0.5,0.5] before the fade.
    float uv_length = length(r.xy) / max(2.0 + 2.0 * r.z, 0.0001);
    float2 fade_mul_add = lerp(float2(-2.0 / 0.9, 1.0 / 0.9), float2(-2.0 / 0.1, 1.0 / 0.1), glossiness);
    float fade_factor = saturate(uv_length * fade_mul_add.x + fade_mul_add.y);
    float3 reflection_sample = wd_environment(r, glossiness);

    float3 dynamic_reflection = (float3)0.0;
    if (paraboloid_reflected_ws.z > 0.0) {
        dynamic_reflection = reflection_sample * fade_factor * paraboloid_intensity;
    }
    return dynamic_reflection;
}

float4 wd_shade(WdVaryings input, bool front)
{
    float4 normal_uv_tiling1 = wd.v[0];
    float4 specular_uv_tiling1 = wd.v[1];
    float4 specular_power_constant = wd.v[2];
    float4 water_parameters1 = wd.v[3];
    float4 water_parameters2 = wd.v[4];
    float3 diffuse_color1 = wd.v[5].rgb;
    float reflectance = wd.v[5].w;
    float3 diffuse_color2 = wd.v[6].rgb;
    float normal_intensity = wd.v[6].w;
    bool has_normal_texture = on(wd.v[7].x);
    float time = wd_light.parameters.w;

    // The vertex shader's outputs: the world-space UVs, the world axes as the tangent frame.
    float3 position_ws = wd_driverwater_position_ws(input);
    float2 normal_uv = position_ws.yx * normal_uv_tiling1.yx * 0.1;
    float2 specular_uv = position_ws.xy * specular_uv_tiling1.xy;
    float3 binormal = float3(1.0, 0.0, 0.0);
    float3 tangent = float3(0.0, 1.0, 0.0);
    float3 wave_parameters = water_parameters1.xyz;
    float delta_height = wave_parameters.x * (cos(time * wave_parameters.y + position_ws.x * wave_parameters.z)
        - sin(time * wave_parameters.y - position_ws.y * wave_parameters.z));
    float surface_variation = saturate((delta_height - 0.1) * (delta_height - 0.1) * 25.0);

    float3 vertex_normal_ws = normalize(input.normal);
    float3 vertex_normal = vertex_normal_ws;

    float3 eye_vector = wd_to_camera(input.relative);

    ////////////////////
    // Produce normals blend
    float speed = water_parameters1.w * time;

    float3 flat_normal = float3(0.0, 0.0, 1.0);
    float3 sample_a = wd_uncompress_normal_map(wd_t0.Sample(wd_sampler, normal_uv + float2(speed * 0.001, speed * 0.03)));
    float3 sample_b = wd_uncompress_normal_map(wd_t0.Sample(wd_sampler, normal_uv + float2(speed * 0.0015, -speed * 0.03)));
    float3 sample_c = wd_uncompress_normal_map(wd_t0.Sample(wd_sampler, normal_uv + float2(speed * 0.03, speed * 0.0)));
    float3 sample_2 = wd_uncompress_normal_map(wd_t0.Sample(wd_sampler, normal_uv.yx * 0.2 + float2(speed * 0.005, speed * 0.0)));
    float3 normal_ts = (has_normal_texture ? sample_a : flat_normal);
    float3 normal_tsb = (has_normal_texture ? sample_b : flat_normal);
    float3 normal_tsc = (has_normal_texture ? sample_c : flat_normal);
    float3 normal_ts2 = (has_normal_texture ? sample_2 : flat_normal);

    normal_ts = float3(normal_ts.xy + normal_tsb.xy, normal_ts.z);
    normal_ts = float3(normal_ts.xy + normal_tsc.xy, normal_ts.z);

    normal_ts = float3(normal_ts.xy * normal_ts2.xy * 100.0 * normal_intensity, normal_ts.z);

    normal_ts = float3(normal_ts.xy * normal_intensity, normal_ts.z);

    float3 normal = normal_ts.x * tangent + normal_ts.y * binormal + normal_ts.z * vertex_normal;
    normal = float3(normal.xy * 2.0, normal.z);
    normal = normalize(normal);

    float mask_speed = time * water_parameters2.z;
    float4 mask1 = wd_t1.Sample(wd_sampler, specular_uv + normal_ts.yx * 0.05 + float2(0.01, 0.005) * mask_speed);
    float4 mask2 = wd_t1.Sample(wd_sampler, specular_uv + normal_ts.yx * 0.05 + float2(-0.01, 0.007) * mask_speed);

    float3 diffuse_color = diffuse_color1 * (1.0 - surface_variation * 0.25);
    diffuse_color *= 0.5 + 0.5 * mask2.r * mask2.r * 4.0;

    float4 mask = mask1 * mask2;
    // * mask intensity
    mask *= water_parameters2.y;

    diffuse_color *= 1.0 + (normal_ts.x + normal_ts.y) * 0.5;

    float3 diffuse_color2_shaded = diffuse_color2 * (1.0 - surface_variation * 0.5);
    float3 albedo = lerp(diffuse_color, diffuse_color2_shaded, mask.a);

    ///////////////
    // Fresnel
    float fresnel = 0.04 + 0.96 * pow(1.0 - saturate(dot(eye_vector, normal)), 5.0);

    // Water fog: the depth behind the water comes from the depth buffer, which the viewer lacks: deep water.
    float dist = 1000.0;
    float water_fog_factor = saturate(dist * water_parameters2.x);

    float gloss_max = specular_power_constant.z;
    float gloss_min = specular_power_constant.w;
    float gloss_range = gloss_max - gloss_min;
    float glossiness = gloss_min + mask.r * gloss_range;
    float specular_power = exp2(13.0 * glossiness);

    float opacity = water_fog_factor;

    albedo *= opacity;

    // ProcessLighting: the sun, from the back colour (none) towards the front by the shadow, by facing; its specular
    // with specularIntensity one.
    float3 to_light = normalize(light.sun_direction.xyz);
    float3 diffuse_sum = (float3)0.0;
    float3 specular_sum = (float3)0.0;
    float shadow = wd_sun_shadow(input.relative, normal);
    float3 back_colour = (float3)0.0;
    float3 light_colour = lerp(back_colour, wd_light.sun_front.rgb, shadow);
    float intensity = dot(normal, to_light);
    diffuse_sum += lerp(back_colour, light_colour, wd_clamp_facing(intensity, false, false, false));
    specular_sum += wd_specular(normal, eye_vector, to_light, specular_power, reflectance, 1.0) * light_colour;

    // Ambient: the sky's (the probes absent), by the occlusion (one: no OCCLUSION_IN_BINORMAL_ALPHA).
    float ambient_occlusion = 1.0;
    diffuse_sum += wd_ambient(normal, wd_to_camera(input.relative), input.relative) * ambient_occlusion;

    // Reflection: dynamic, faded close to walls and borders by the depth behind (saturate(dist)), by fresnel, gloss,
    // the specular occlusion (one) and reflectionIntensity (one).
    float paraboloid_intensity = saturate(dist);
    float3 reflected_ws = reflect(-eye_vector, normal);
    float3 reflection = wd_driverwater_paraboloid_reflection(reflected_ws, normal, glossiness, paraboloid_intensity);
    reflection *= wd_reflection_fresnel(normal, eye_vector, glossiness, reflectance);
    reflection *= glossiness;
    specular_sum += reflection;

    float3 output_color = (float3)0.0;
    output_color += albedo * diffuse_sum;
    output_color += specular_sum;

    // ApplyFog: no fog here, but its ExposureScale.
    output_color *= wd_light.parameters.x;

    /////////////////
    // Compute alpha
    float alpha = (1.0 - fresnel) * opacity;

    // SrcBlend One, DestBlend InvSrcAlpha through the viewer's SrcAlpha blend.
    return wd_output(output_color / max(alpha, 1.0 / 256.0), alpha);
}
