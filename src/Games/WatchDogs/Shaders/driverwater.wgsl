// Watch Dogs' DriverWater: the colour pass of meta\mesh_driverwater.fx (LIGHTING: SUN, AMBIENT,
// SAMPLE_SHADOW), ported line for line: its four normal map samples at Time = 0 (set in code), the mask, the colour, the
// sun, the sky's ambient and the dynamic paraboloid reflection by fresnel (ProcessLighting, ProcessAmbient and
// ProcessReflection of lighting.inc.fx), and its alpha, (1 - fresnel) by the opacity. The game adds the colour and keeps
// what is behind by one less that alpha (SrcBlend One, DestBlend InvSrcAlpha); the viewer's blend scales the colour by
// its alpha, so the colour is divided by it first. Left out: the water fog and the reflection's fade near walls, which
// read the depth buffer (the water stands in as deep: the opacity and the paraboloid's intensity are one), the screen's
// refraction (there is none in this program: what is behind shows through the blend), the wave motion of the vertices
// (the surface variation it shades with is taken per pixel at Time = 0), the scene's fog (ApplyFog keeps only its
// ExposureScale), the raindrop ripples (a dry day), the custom cube reflection, the light probes (the sky's ambient
// stands in), the extra lights' additive passes and the G-buffer depth pass (clip(-1): it draws nothing). The material's
// WaterFogColor, FresnelPower, FresnelMinimum, ReflectionIntensity and ReflectionType are declared but unread by this
// pass. Put after common.wgsl.
//
// Constants (wd.v): 0 NormalUVTiling1, 1 SpecularUVTiling1, 2 SpecularPower (power, a second one, both over 8192),
// 3 WaterParameters1 (wave amplitude, wave speed, ripples, normal map speed), 4 WaterParameters2 (opacity, mask
// intensity, mask speed), 5 DiffuseColor1 and Reflectance, 6 DiffuseColor2 and NormalIntensity, 7 whether NormalTexture1
// is there (a missing one reads flat, not white).
// Textures: t0 NormalTexture1, t1 SpecularTexture1 (the mask).

// Sampled where the vertex shader's world position is: the position the viewer draws relative to its origin.
fn wd_driverwater_position_ws(input: WdVaryings) -> vec3f {
    return input.relative + scene.origin.xyz;
}

// ProcessReflection's paraboloid for a dynamic reflection: the reflected vector stretched so the paraboloid's rim
// doesn't reflect black, then GetParaboloidReflection: the upper half only, faded to black towards the rim the sharper
// the glossier (ComputeParaboloidProjectionTexCoords' fadeFactor), by paraboloidIntensity. The map is the viewer's.
fn wd_driverwater_paraboloid_reflection(reflected_ws: vec3f, normal: vec3f, glossiness: f32, paraboloid_intensity: f32) -> vec3f {
    // Stretch the outer part of the paraboloid to avoid black reflection
    let paraboloid_fade_start_z = 0.1;
    let paraboloid_fade_end_z = -0.3;
    let paraboloid_fade_z_range = paraboloid_fade_start_z - paraboloid_fade_end_z;
    let paraboloid_fade_max_z_offset = paraboloid_fade_z_range - paraboloid_fade_start_z;
    let paraboloid_stretch_amount = paraboloid_fade_max_z_offset * saturate((paraboloid_fade_start_z - reflected_ws.z) / paraboloid_fade_z_range);
    let paraboloid_reflected_ws = reflected_ws + vec3f(0.0, 0.0, paraboloid_stretch_amount * max(0.0, normal.z));

    let r = normalize(paraboloid_reflected_ws);
    // UV range is [-0.5,0.5] before the fade.
    let uv_length = length(r.xy) / max(2.0 + 2.0 * r.z, 0.0001);
    let fade_mul_add = mix(vec2f(-2.0 / 0.9, 1.0 / 0.9), vec2f(-2.0 / 0.1, 1.0 / 0.1), glossiness);
    let fade_factor = saturate(uv_length * fade_mul_add.x + fade_mul_add.y);
    let reflection_sample = wd_environment(r, glossiness);

    var dynamic_reflection = vec3f(0.0);
    if (paraboloid_reflected_ws.z > 0.0) {
        dynamic_reflection = reflection_sample * fade_factor * paraboloid_intensity;
    }
    return dynamic_reflection;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let normal_uv_tiling1 = wd.v[0];
    let specular_uv_tiling1 = wd.v[1];
    let specular_power_constant = wd.v[2];
    let water_parameters1 = wd.v[3];
    let water_parameters2 = wd.v[4];
    let diffuse_color1 = wd.v[5].rgb;
    let reflectance = wd.v[5].w;
    let diffuse_color2 = wd.v[6].rgb;
    let normal_intensity = wd.v[6].w;
    let has_normal_texture = on(wd.v[7].x);
    // Time is set in code: the still frame at zero.
    let time = 0.0;

    // The vertex shader's outputs: the world-space UVs, the world axes as the tangent frame.
    let position_ws = wd_driverwater_position_ws(input);
    let normal_uv = position_ws.yx * normal_uv_tiling1.yx * 0.1;
    let specular_uv = position_ws.xy * specular_uv_tiling1.xy;
    let binormal = vec3f(1.0, 0.0, 0.0);
    let tangent = vec3f(0.0, 1.0, 0.0);
    // ComputeImprovedPrecisionPositionsWithWaveEffect2's wave height, at Time = 0, which the surface variation shades by.
    let wave_parameters = water_parameters1.xyz;
    let delta_height = wave_parameters.x * (cos(time * wave_parameters.y + position_ws.x * wave_parameters.z)
        - sin(time * wave_parameters.y - position_ws.y * wave_parameters.z));
    let surface_variation = saturate((delta_height - 0.1) * (delta_height - 0.1) * 25.0);

    let vertex_normal_ws = normalize(input.normal);
    let vertex_normal = vertex_normal_ws;

    let eye_vector = wd_to_camera(input.relative);

    ////////////////////
    // Produce normals blend
    let speed = water_parameters1.w * time;

    let flat_normal = vec3f(0.0, 0.0, 1.0);
    let sample_a = wd_uncompress_normal_map(textureSample(wd_t0, wd_sampler, normal_uv + vec2f(speed * 0.001, speed * 0.03)));
    let sample_b = wd_uncompress_normal_map(textureSample(wd_t0, wd_sampler, normal_uv + vec2f(speed * 0.0015, -speed * 0.03)));
    let sample_c = wd_uncompress_normal_map(textureSample(wd_t0, wd_sampler, normal_uv + vec2f(speed * 0.03, speed * 0.0)));
    let sample_2 = wd_uncompress_normal_map(textureSample(wd_t0, wd_sampler, normal_uv.yx * 0.2 + vec2f(speed * 0.005, speed * 0.0)));
    var normal_ts = select(flat_normal, sample_a, has_normal_texture);
    let normal_tsb = select(flat_normal, sample_b, has_normal_texture);
    let normal_tsc = select(flat_normal, sample_c, has_normal_texture);
    let normal_ts2 = select(flat_normal, sample_2, has_normal_texture);

    normal_ts = vec3f(normal_ts.xy + normal_tsb.xy, normal_ts.z);
    normal_ts = vec3f(normal_ts.xy + normal_tsc.xy, normal_ts.z);

    normal_ts = vec3f(normal_ts.xy * normal_ts2.xy * 100.0 * normal_intensity, normal_ts.z);

    normal_ts = vec3f(normal_ts.xy * normal_intensity, normal_ts.z);

    var normal = normal_ts.x * tangent + normal_ts.y * binormal + normal_ts.z * vertex_normal;
    normal = vec3f(normal.xy * 2.0, normal.z);
    normal = normalize(normal);

    let mask_speed = time * water_parameters2.z;
    let mask1 = textureSample(wd_t1, wd_sampler, specular_uv + normal_ts.yx * 0.05 + vec2f(0.01, 0.005) * mask_speed);
    let mask2 = textureSample(wd_t1, wd_sampler, specular_uv + normal_ts.yx * 0.05 + vec2f(-0.01, 0.007) * mask_speed);

    var diffuse_color = diffuse_color1 * (1.0 - surface_variation * 0.25);
    diffuse_color *= 0.5 + 0.5 * mask2.r * mask2.r * 4.0;

    var mask = mask1 * mask2;
    // * mask intensity
    mask *= water_parameters2.y;

    diffuse_color *= 1.0 + (normal_ts.x + normal_ts.y) * 0.5;

    let diffuse_color2_shaded = diffuse_color2 * (1.0 - surface_variation * 0.5);
    var albedo = mix(diffuse_color, diffuse_color2_shaded, mask.a);

    ///////////////
    // Fresnel
    let fresnel = 0.04 + 0.96 * pow(1.0 - saturate(dot(eye_vector, normal)), 5.0);

    // Water fog: the depth behind the water comes from the depth buffer, which the viewer lacks: deep water.
    let dist = 1000.0;
    let water_fog_factor = saturate(dist * water_parameters2.x);

    let gloss_max = specular_power_constant.z;
    let gloss_min = specular_power_constant.w;
    let gloss_range = gloss_max - gloss_min;
    let glossiness = gloss_min + mask.r * gloss_range;
    let specular_power = exp2(13.0 * glossiness);

    let opacity = water_fog_factor;

    albedo *= opacity;

    // ProcessLighting: the sun, from the back colour (none) towards the front by the shadow, by facing; its specular
    // with specularIntensity one.
    let to_light = normalize(light.sun_direction.xyz);
    var diffuse_sum = vec3f(0.0);
    var specular_sum = vec3f(0.0);
    let shadow = wd_sun_shadow(input.relative, normal);
    let back_colour = vec3f(0.0);
    let light_colour = mix(back_colour, wd_light.sun_front.rgb, shadow);
    let intensity = dot(normal, to_light);
    diffuse_sum += mix(back_colour, light_colour, wd_clamp_facing(intensity, false, false, false));
    specular_sum += wd_specular(normal, eye_vector, to_light, specular_power, reflectance, 1.0) * light_colour;

    // Ambient: the sky's (the probes absent), by the occlusion (one: no OCCLUSION_IN_BINORMAL_ALPHA).
    let ambient_occlusion = 1.0;
    diffuse_sum += wd_ambient_sky_light(normal, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb) * ambient_occlusion;

    // Reflection: dynamic, faded close to walls and borders by the depth behind (saturate(dist)), by fresnel, gloss,
    // the specular occlusion (one) and reflectionIntensity (one).
    let paraboloid_intensity = saturate(dist);
    let reflected_ws = reflect(-eye_vector, normal);
    var reflection = wd_driverwater_paraboloid_reflection(reflected_ws, normal, glossiness, paraboloid_intensity);
    reflection *= wd_reflection_fresnel(normal, eye_vector, glossiness, reflectance);
    reflection *= glossiness;
    specular_sum += reflection;

    var output_color = vec3f(0.0);
    output_color += albedo * diffuse_sum;
    output_color += specular_sum;

    // ApplyFog: no fog here, but its ExposureScale.
    output_color *= wd_light.parameters.x;

    /////////////////
    // Compute alpha
    let alpha = (1.0 - fresnel) * opacity;

    // SrcBlend One, DestBlend InvSrcAlpha through the viewer's SrcAlpha blend.
    return wd_output(output_color / max(alpha, 1.0 / 256.0), alpha);
}
