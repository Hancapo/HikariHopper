// The sea and the lakes: two wave maps mixed by a noise move the surface and bend what's seen through it; a map of the
// island says how rough it is (blue), how much it mirrors (red) and where it foams (alpha), and another its colour and how
// thick that is. Slots: the island's water map, the first waves, its colour, the second waves, then the noise.

fn witness_water_uv(point: vec2f) -> vec2f {
    let map = witness.colour_map;
    return point * map.x + map.zw;
}

const water_half_texel = vec2f(1.0, -1.0) / 1024.0;

fn witness_vertex(position: vec3f, colour: vec4f, middle: vec3f) -> vec3f {
    if (witness.sun.w < 0.5) {
        return position;
    }
    let point = position.xy + scene.origin.xy;
    let drift = witness.wind.w * witness.wind.xy;
    let mip = max(0.0, 0.5 * log2(max(distance(position + scene.origin.xyz, scene.eye.xyz), 1.0)) - 2.0);
    let first = textureSampleLevel(normal_map0, material_sampler, 0.01 * point + 0.2 * drift, mip);
    let second = textureSampleLevel(normal_map1, material_sampler, 0.01 * point + 0.1 * drift, mip);
    let mixed = mix(first, second, 2.0 * textureSampleLevel(colour_map2, material_sampler, 0.005 * point - 0.4 * drift, 0.0).g);
    let rough = textureSampleLevel(colour_map0, material_sampler, witness_water_uv(point) + water_half_texel, 0.0).b;
    let share = saturate(1.25 * rough - 0.25) * saturate((384.0 - max(abs(point.x), abs(point.y))) / 32.0);
    return position + share * vec3f(1.0 - 2.0 * mixed.xy, 3.0 * (mixed.a - 0.5));
}

// How much of the shore's foam shows at a place on the screen.
fn witness_shore(screen: vec2f, depth: f32, height: f32, amount: f32) -> f32 {
    let reach = 0.05 + 0.6 * (1.0 - height) * (1.0 - height);
    let gap = witness_depth(screen) - depth;
    if (gap <= -0.2) {
        return 0.0;
    }
    return amount * saturate((reach - gap) / reach);
}

fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let position = input.relative + scene.origin.xyz;
    let point = position.xy;
    let to_camera = normalize(scene.eye.xyz - position);
    let drift = witness.wind.w * witness.wind.xy;
    let map = textureSample(colour_map0, material_sampler, witness_water_uv(point) + water_half_texel);
    let tint = textureSample(colour_map1, material_sampler, witness_water_uv(point));
    let first = textureSample(normal_map0, material_sampler, 0.01 * point + 0.2 * drift).xy;
    let second = textureSample(normal_map1, material_sampler, 0.01 * point + 0.1 * drift).xy;
    let detail = textureSample(normal_map0, material_sampler, 0.12 * point + 0.48 * drift).xy;
    let fine = textureSample(normal_map0, material_sampler, 0.06 * point + 0.1 * drift).xy;
    let mixed = mix(first, second, 2.0 * textureSampleLevel(colour_map2, material_sampler, 0.005 * point - 0.4 * drift, 0.0).g);
    let rough = select(0.25, map.b, front);
    let broad = normalize(vec3f((2.0 * mixed - 1.0) * rough, 2.0));
    let small = normalize(vec3f((2.0 * detail - 1.0) * (0.06 + 0.94 * rough), 32.0));
    let normal = normalize(vec3f(broad.xy + small.xy, broad.z * small.z));
    let baked = select(witness.default_light.rgb, witness_baked(witness_placement(input.placement), input.uv.zw), material.flags.x > 0.5);
    let across = sqrt(length(dpdy(point)));
    if (witness.sun.w < 0.5) {
        return vec4f(tint.rgb * baked, 0.8);
    }
    let shadow = sun_shadow(input.relative, vec3f(0.0, 0.0, 1.0));
    let sun = witness_sun();
    let depth = input.position.w;
    let screen = witness_screen(input);
    let behind = witness_behind(screen, normal, depth);
    if (!front) {
        return vec4f(0.5 * tint.rgb * (1.0 + dot(behind.colour, vec3f(0.299, 0.587, 0.114))) * (baked + shadow), 1.0);
    }
    let ray = reflect(-to_camera, normal);
    let over = witness_depth(screen) - depth;
    let lit = dot(baked, vec3f(0.221729, 0.162338, 0.117096));
    let ripple = 0.5 + 0.5 * rough;
    let push = normalize(vec3f((2.0 * fine - 1.0) * ripple, 14.0)).xy * 20.0 / (0.5 + 0.5 * ripple);
    // The foam where the ground is close behind, its edge moved by the ripples.
    let foams = saturate(to_camera.z * 2.0) * saturate(2.0 * map.a);
    let foam_at = screen + push * abs(push) / depth;
    var foam = 0.0;
    let texel = 2.0 / water_viewport();
    foam += witness_shore(foam_at, depth, to_camera.z, foams) * 0.4;
    foam += witness_shore(foam_at + vec2f(texel.x, 0.0), depth, to_camera.z, foams) * 0.15;
    foam += witness_shore(foam_at - vec2f(texel.x, 0.0), depth, to_camera.z, foams) * 0.15;
    foam += witness_shore(foam_at + vec2f(0.0, texel.y), depth, to_camera.z, foams) * 0.15;
    foam += witness_shore(foam_at - vec2f(0.0, texel.y), depth, to_camera.z, foams) * 0.15;
    let shore = smoothstep(0.085, 0.1, foam);
    let strength = (1.0 - shore) * 2.0 * map.r;
    let shown = mix(shadow, 1.0, saturate(distance(position, scene.eye.xyz) / 128.0 - 1.0));
    let facing = dot(normal, sun);
    let through = max(0.0, exp2(-(0.1 + 7.9 * tint.a * tint.a) * abs(behind.gap)) - 0.01);
    var colour = 0.25 * tint.rgb * (1.0 - through) * (baked + 0.4 * saturate(facing) * shown * witness.sun.rgb)
        + behind.colour * through * (1.0 - 0.5 * saturate(8.0 * behind.gap));
    let edge = saturate(4.0 * over);
    // The sun through the crests of the waves.
    let crest = saturate(2.0 * rough - 1.0) * shown * edge * lit * (1.0 - tint.a);
    if (crest > 0.0 && abs(position.z) < 4.0) {
        let along = max(0.0, dot(normalize(sun.xy), -to_camera.xy));
        colour += vec3f(0.3, 0.7, 0.6) * witness.sun.rgb * crest * saturate(0.25 * position.z + 0.25) * along * along * pow(saturate(1.0 - facing), 3.0);
    }
    let width = 1.0 + across * (0.2 + 0.8 * rough);
    let gloss = 6.0 + 6.0 * min(1.0, pow(1.0 / width, 1.0 + 4.0 * rough));
    let flatter = normalize(normal + 0.2 * rough * saturate(1.0 - to_camera.z) * to_camera);
    let mirrors = 0.02 + 0.98 * min(1.0, exp2(-9.0 * dot(to_camera, flatter)));
    let mirrored = witness_mirrored(input.relative, normal, reflect(-to_camera, flatter));
    colour = mix(colour, mirrored * min(lit, 1.0), saturate(mirrors * saturate(0.75 + ray.z) * strength * edge));
    if (over > 0.0) {
        let shine = min(4096.0, 4.0 * exp2(gloss));
        let halfway = normalize(to_camera + sun);
        let glint = (0.02 + 0.98 * pow(saturate(1.0 - dot(sun, halfway)), 4.0)) * saturate(facing) * pow(saturate(dot(normal, halfway)), shine) * (shine + 2.0) / 8.0;
        colour += vec3f(1.0, 0.9, 0.7) * witness.sun.rgb * glint * strength * edge * saturate(over) * shown;
    }
    colour += 0.2 * shore * (baked + 0.7 * shown * saturate(facing) * witness.sun.rgb);
    return vec4f(colour, 1.0);
}
