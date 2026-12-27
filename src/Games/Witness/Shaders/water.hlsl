// The sea and the lakes: two wave maps mixed by a noise move the surface and bend what's seen through it; a map of the
// island says how rough it is (blue), how much it mirrors (red) and where it foams (alpha), and another its colour and how
// thick that is. Slots: the island's water map, the first waves, its colour, the second waves, then the noise.

float2 witness_water_uv(float2 pointPos)
{
    float4 map = witness.colour_map;
    return pointPos * map.x + map.zw;
}

static const float2 water_half_texel = float2(1.0, -1.0) / 1024.0;

float3 witness_vertex(float3 position, float4 colour, float3 middle)
{
    if (witness.sun.w < 0.5) {
        return position;
    }
    float2 pointPos = position.xy + scene.origin.xy;
    float2 drift = witness.wind.w * witness.wind.xy;
    float mip = max(0.0, 0.5 * log2(max(distance(position + scene.origin.xyz, scene.eye.xyz), 1.0)) - 2.0);
    float4 first = normal_map0.SampleLevel(material_sampler, 0.01 * pointPos + 0.2 * drift, mip);
    float4 second = normal_map1.SampleLevel(material_sampler, 0.01 * pointPos + 0.1 * drift, mip);
    float4 mixed = lerp(first, second, 2.0 * colour_map2.SampleLevel(material_sampler, 0.005 * pointPos - 0.4 * drift, 0.0).g);
    float rough = colour_map0.SampleLevel(material_sampler, witness_water_uv(pointPos) + water_half_texel, 0.0).b;
    float share = saturate(1.25 * rough - 0.25) * saturate((384.0 - max(abs(pointPos.x), abs(pointPos.y))) / 32.0);
    return position + share * float3(1.0 - 2.0 * mixed.xy, 3.0 * (mixed.a - 0.5));
}

// How much of the shore's foam shows at a place on the screen.
float witness_shore(float2 screen, float depth, float height, float amount)
{
    float reach = 0.05 + 0.6 * (1.0 - height) * (1.0 - height);
    float gap = witness_depth(screen) - depth;
    if (gap <= -0.2) {
        return 0.0;
    }
    return amount * saturate((reach - gap) / reach);
}

float4 witness_shade(WitnessVaryings input, bool front)
{
    float3 position = input.relative + scene.origin.xyz;
    float2 pointPos = position.xy;
    float3 to_camera = normalize(scene.eye.xyz - position);
    float2 drift = witness.wind.w * witness.wind.xy;
    float4 map = colour_map0.Sample(material_sampler, witness_water_uv(pointPos) + water_half_texel);
    float4 tint = colour_map1.Sample(material_sampler, witness_water_uv(pointPos));
    float2 first = normal_map0.Sample(material_sampler, 0.01 * pointPos + 0.2 * drift).xy;
    float2 second = normal_map1.Sample(material_sampler, 0.01 * pointPos + 0.1 * drift).xy;
    float2 detail = normal_map0.Sample(material_sampler, 0.12 * pointPos + 0.48 * drift).xy;
    float2 fine = normal_map0.Sample(material_sampler, 0.06 * pointPos + 0.1 * drift).xy;
    float2 mixed = lerp(first, second, 2.0 * colour_map2.SampleLevel(material_sampler, 0.005 * pointPos - 0.4 * drift, 0.0).g);
    float rough = (front ? map.b : 0.25);
    float3 broad = normalize(float3((2.0 * mixed - 1.0) * rough, 2.0));
    float3 small = normalize(float3((2.0 * detail - 1.0) * (0.06 + 0.94 * rough), 32.0));
    float3 normal = normalize(float3(broad.xy + small.xy, broad.z * small.z));
    float3 baked = (material.flags.x > 0.5 ? witness_baked(witness_placement(input.placement), input.uv.zw) : witness.default_light.rgb);
    float across = sqrt(length(ddy(pointPos)));
    if (witness.sun.w < 0.5) {
        return float4(tint.rgb * baked, 0.8);
    }
    float shadow = sun_shadow(input.relative, float3(0.0, 0.0, 1.0));
    float3 sun = witness_sun();
    float depth = input.position.w;
    float2 screen = witness_screen(input);
    WitnessBehind behind = witness_behind(screen, normal, depth);
    if (!front) {
        return float4(0.5 * tint.rgb * (1.0 + dot(behind.colour, float3(0.299, 0.587, 0.114))) * (baked + shadow), 1.0);
    }
    float3 ray = reflect(-to_camera, normal);
    float over = witness_depth(screen) - depth;
    float lit = dot(baked, float3(0.221729, 0.162338, 0.117096));
    float ripple = 0.5 + 0.5 * rough;
    float2 push = normalize(float3((2.0 * fine - 1.0) * ripple, 14.0)).xy * 20.0 / (0.5 + 0.5 * ripple);
    // The foam where the ground is close behind, its edge moved by the ripples.
    float foams = saturate(to_camera.z * 2.0) * saturate(2.0 * map.a);
    float2 foam_at = screen + push * abs(push) / depth;
    float foam = 0.0;
    float2 texel = 2.0 / water_viewport();
    foam += witness_shore(foam_at, depth, to_camera.z, foams) * 0.4;
    foam += witness_shore(foam_at + float2(texel.x, 0.0), depth, to_camera.z, foams) * 0.15;
    foam += witness_shore(foam_at - float2(texel.x, 0.0), depth, to_camera.z, foams) * 0.15;
    foam += witness_shore(foam_at + float2(0.0, texel.y), depth, to_camera.z, foams) * 0.15;
    foam += witness_shore(foam_at - float2(0.0, texel.y), depth, to_camera.z, foams) * 0.15;
    float shore = smoothstep(0.085, 0.1, foam);
    float strength = (1.0 - shore) * 2.0 * map.r;
    float shown = lerp(shadow, 1.0, saturate(distance(position, scene.eye.xyz) / 128.0 - 1.0));
    float facing = dot(normal, sun);
    float through = max(0.0, exp2(-(0.1 + 7.9 * tint.a * tint.a) * abs(behind.gap)) - 0.01);
    float3 colour = 0.25 * tint.rgb * (1.0 - through) * (baked + 0.4 * saturate(facing) * shown * witness.sun.rgb)
        + behind.colour * through * (1.0 - 0.5 * saturate(8.0 * behind.gap));
    float edge = saturate(4.0 * over);
    // The sun through the crests of the waves.
    float crest = saturate(2.0 * rough - 1.0) * shown * edge * lit * (1.0 - tint.a);
    if (crest > 0.0 && abs(position.z) < 4.0) {
        float along = max(0.0, dot(normalize(sun.xy), -to_camera.xy));
        colour += float3(0.3, 0.7, 0.6) * witness.sun.rgb * crest * saturate(0.25 * position.z + 0.25) * along * along * pow(saturate(1.0 - facing), 3.0);
    }
    float width = 1.0 + across * (0.2 + 0.8 * rough);
    float gloss = 6.0 + 6.0 * min(1.0, pow(1.0 / width, 1.0 + 4.0 * rough));
    float3 flatter = normalize(normal + 0.2 * rough * saturate(1.0 - to_camera.z) * to_camera);
    float mirrors = 0.02 + 0.98 * min(1.0, exp2(-9.0 * dot(to_camera, flatter)));
    float3 mirrored = witness_mirrored(input.relative, normal, reflect(-to_camera, flatter));
    colour = lerp(colour, mirrored * min(lit, 1.0), saturate(mirrors * saturate(0.75 + ray.z) * strength * edge));
    if (over > 0.0) {
        float shine = min(4096.0, 4.0 * exp2(gloss));
        float3 halfway = normalize(to_camera + sun);
        float glint = (0.02 + 0.98 * pow(saturate(1.0 - dot(sun, halfway)), 4.0)) * saturate(facing) * pow(saturate(dot(normal, halfway)), shine) * (shine + 2.0) / 8.0;
        colour += float3(1.0, 0.9, 0.7) * witness.sun.rgb * glint * strength * edge * saturate(over) * shown;
    }
    colour += 0.2 * shore * (baked + 0.7 * shown * saturate(facing) * witness.sun.rgb);
    return float4(colour, 1.0);
}
