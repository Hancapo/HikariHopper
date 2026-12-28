// Red Dead Redemption 2's water: RedFury.Rendering's water_material.hlsl, copied, its camera, light and scene copy the
// viewer's (World/water_common.hlsl, Rdr2/light.hlsl). As RedFury says: the game's simulated normal and reflection buffers
// aren't assets, so the ripples are analytic, the reflection screen-space over the reflection map, and the refraction
// the opaque scene behind, without displacement. Its material's fog colour, ripple scale and bumpiness, flow and fog
// textures, foam and opacity are the game's. Put after Rdr2/material.hlsl, Rdr2/world.hlsl and World/water_common.hlsl.

// Integer-hashed unit gradient per lattice cell; stable at large world coordinates, unlike sin-based hashes.
float2 water_gradient(float2 cell)
{
    uint2 h = (uint2)((int2)cell + (int2)32768) * uint2(1597334673u, 3812015801u);
    uint n = (h.x ^ h.y) * 1597334673u;
    n = (n ^ (n >> 16u)) * 2246822519u;
    float angle = float(n >> 8u) * (6.28318530718 / 16777216.0);
    return float2(cos(angle), sin(angle));
}

// Quintic gradient noise; xy is the analytic derivative.
float2 water_noise_derivative(float2 p)
{
    float2 i = floor(p);
    float2 f = p - i;
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float2 du = 30.0 * f * f * (f * (f - 2.0) + 1.0);
    float2 ga = water_gradient(i);
    float2 gb = water_gradient(i + float2(1.0, 0.0));
    float2 gc = water_gradient(i + float2(0.0, 1.0));
    float2 gd = water_gradient(i + float2(1.0, 1.0));
    float va = dot(ga, f);
    float vb = dot(gb, f - float2(1.0, 0.0));
    float vc = dot(gc, f - float2(0.0, 1.0));
    float vd = dot(gd, f - float2(1.0, 1.0));
    return ga + u.x * (gb - ga) + u.y * (gc - ga) + u.x * u.y * (ga - gb - gc + gd)
        + du * (u.yx * (va - vb - vc + vd) + float2(vb, vc) - va);
}

// Surface slope from rotated octaves of gradient noise: no repeating plane waves, so no stripes.
// Each octave fades once a pixel covers about half its wavelength, leaving a calm, stable far field.
float2 water_ripple_slope(float2 uv, float footprint)
{
    float2 result = (float2)0.0;
    float2 p = uv * 0.5;
    float frequency = 0.5;
    float amplitude = 0.045;
    float2x2 rotation = float2x2(0.8, 0.6, -0.6, 0.8);
    for (uint i = 0u; i < 6u; i++) {
        float attenuation = exp(-pow(footprint * frequency * 2.0, 2.0));
        result += water_noise_derivative(p + float2(float(i) * 17.31, float(i) * 9.17)) * amplitude * attenuation;
        p = mul(p, rotation) * 2.03;
        frequency *= 2.03;
        amplitude *= 0.72;
    }
    return result;
}

float4 shade_water(MaterialVertexOutput input, bool front_facing)
{
    uint flags = uint(material.water_settings.w);
    uint kind = uint(material.water_settings.z);
    float4 fog = material.water_colour;
    if ((flags & 2u) != 0u) {
        fog = terrain_tint_texture.Sample(clamp_sampler, input.uv);
        fog = float4(fog.rgb * fog.rgb, fog.a);
    }
    float4 flow_sample = float4(0.575, 0.54, 0.0, 0.0);
    if ((flags & 1u) != 0u) {
        flow_sample = control_texture.Sample(clamp_sampler, input.uv);
    }
    float2 flow = flow_sample.rg;
    if (material.water_detail.y > 0.5) { flow = lerp(input.uv1, flow, clamp(input.uv2.x, 0.0, 1.0)); }
    flow = flow * 2.0 - 1.0;
    float time = light.clock.x;
    // The world's own coordinates, so the ripples stay put as the camera moves.
    float3 world = input.world_position + scene.origin.xyz;
    float2 uv = world.xy * material.water_settings.y;
    if (kind == 3u) { uv = input.uv * material.water_settings.y; flow = float2(0.0, -1.0); }
    if (material.water_detail.y > 0.5) { uv = lerp(world.xy * input.uv2.y, uv, clamp(input.uv2.x, 0.0, 1.0)); }
    // Two alternating advection phases prevent a varying flow map from stretching indefinitely.
    float phase0 = frac(time * 0.08);
    float phase1 = frac(time * 0.08 + 0.5);
    float phase_blend = abs(phase0 * 2.0 - 1.0);
    float2 drift = flow + float2(0.08, 0.025);
    float footprint = max(length(ddx(uv)), length(ddy(uv)));
    float2 slope = lerp(water_ripple_slope(uv - drift * phase0 * 3.0, footprint),
        water_ripple_slope(uv - drift * phase1 * 3.0 + (float2)0.5, footprint), phase_blend) * material.water_settings.x;
    float3 geometric = normalize(input.normal) * (front_facing ? 1.0 : -1.0);
    float3 tangent = normalize(input.tangent);
    float3 bitangent = normalize(input.bitangent);
    if (abs(geometric.z) > 0.5) {
        tangent = normalize(float3(1.0, 0.0, 0.0) - geometric * geometric.x);
        bitangent = normalize(cross(geometric, tangent));
    }
    float3 n = normalize(geometric + tangent * slope.x + bitangent * slope.y);
    float3 v = normalize(rdr2_eye() - input.world_position);
    float ndotv = clamp(dot(n, v), 0.001, 1.0);
    int2 pixel = (int2)input.position.xy;
    float surface_distance = water_view_distance(input.position.z);
    float original_depth = water_depth_at(pixel);
    float thickness = max(water_view_distance(original_depth) - surface_distance, 0.0);
    // Isolated water meshes have no bottom in the scene; use a finite optical column.
    if (original_depth == 0.0) { thickness = 4.0; }
    float2 offset = float2(dot(n - geometric, scene.right.xyz), -dot(n - geometric, scene.up.xyz));
    int2 refracted_pixel = pixel + (int2)(offset * min(thickness * 30.0, 14.0));
    if (water_depth_at(refracted_pixel) > input.position.z) { refracted_pixel = pixel; }
    float3 background = water_background_at(refracted_pixel);
    // Nothing behind (the copy holds no sky, which the tone map adds later): the sky the refracted view meets.
    if (original_depth == 0.0) { background = rdr2_sky(refract(-v, n, 0.75), 0.0); }
    float density = max(fog.a * (kind == 2u ? clamp(input.colour.r, 0.0, 1.0) : 1.0), 0.0);
    float opacity = 0.0;
    if (kind == 2u) { opacity = lerp(input.colour.g, material.water_opacity_override.a, flow_sample.a); }
    // Native G/override opacity enters the exponential transmission term, not output coverage.
    float3 absorption = ((float3)1.0 - clamp(fog.rgb, (float3)0.0, (float3)0.95)) * (density * 3.0 + opacity * opacity);
    float3 transmission = exp(-absorption * min(thickness, 80.0));
    float3 l = normalize(light.sun_direction.xyz);
    float ndotl = max(dot(n, l), 0.0);
    float3 h = normalize(l + v);
    float3 f0 = (float3)0.02037; // Air/water interface; viewer physical approximation.
    float3 fresnel = f0 + ((float3)1.0 - f0) * pow(1.0 - ndotv, 5.0);
    float3 reflected_direction = reflect(-v, n);
    float3 sky = rdr2_sky(reflected_direction, 0.0);
    float3 reflection = water_scene_reflection(input.world_position, geometric, reflected_direction, sky);
    float shadow = sun_shadow(input.world_position, geometric) * rdr2_cloud_light(input.world_position);
    // Unresolved ripples widen the sun glint with distance instead of aliasing into sparkles.
    float roughness = clamp(0.1 + length(fwidth(world)) * 0.015, 0.1, 0.35);
    float3 specular = distribution_ggx(n, h, roughness) * visibility_smith_schlick(ndotv, ndotl, roughness)
        * fresnel_schlick(max(dot(h, v), 0.0), f0) * ndotl * shadow * rdr2_sun();
    // Light scattered back out of the water column: sky and direct sun (or moon) entering the surface.
    float3 sun_in = max(l.z, 0.0) * shadow * rdr2_sun() / PI;
    float3 scatter = fog.rgb * (sky_irradiance(float3(0.0, 0.0, 1.0)) + sun_in);
    float foam = 0.0;
    if ((flags & 4u) != 0u) {
        float2 foam_uv = world.xy * material.water_detail.x;
        float a = occlusion_texture.SampleGrad(material_sampler, foam_uv - flow * phase0 * 2.0, ddx(foam_uv), ddy(foam_uv)).r;
        float b = occlusion_texture.SampleGrad(material_sampler, foam_uv - flow * phase1 * 2.0 + (float2)0.5, ddx(foam_uv), ddy(foam_uv)).r;
        // FlowTexture alpha is authored foam coverage, not the blue channel or vertex alpha.
        foam = flow_sample.a * smoothstep(0.25, 0.75, lerp(a, b, phase_blend));
    }
    float3 foam_light = (float3)0.65 * (sky_irradiance(geometric) + rdr2_sun() * ndotl * shadow / PI);
    float3 water_light = lerp(reflection * fresnel + scatter * ((float3)1.0 - transmission) * ((float3)1.0 - fresnel) + specular, foam_light, foam);
    float3 retained = transmission * ((float3)1.0 - fresnel) * (1.0 - foam);
    float coverage = smoothstep(0.0, 0.06, thickness);
    return float4(max(background * retained + water_light, (float3)0.0), coverage);
}

// The water, and that it moves (Post/temporal_aa.hlsl).
struct Rdr2WaterTargets {
    float4 colour : SV_Target0;
    float moving : SV_Target1;
};

Rdr2WaterTargets fs_rdr2_world_water(MaterialVertexOutput input, bool front : SV_IsFrontFace)
{
    Rdr2WaterTargets targets = { shade_water(input, front), 1.0 };
    return targets;
}
