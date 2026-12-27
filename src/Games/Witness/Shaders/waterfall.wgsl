// Falling water: the scene behind it bent by its bumps and lost into the island's water, foam where its blend map and its
// vertices say, and the sun on it.
fn witness_vertex(position: vec3f, colour: vec4f, middle: vec3f) -> vec3f {
    return position;
}

fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let uv = input.uv.xy + vec2f(0.0, material.specular.w * witness.wind.w);
    let texel = textureSample(colour_map0, material_sampler, uv);
    let bumps = witness_unpack_normal(textureSample(normal_map0, material_sampler, uv));
    var pixel = witness_pixel(input, bumps, 1.0);
    let v = input.colour.a;
    let foam = saturate(v + (textureSample(blend_map0, material_sampler, uv).r + v - 1.0) / max(0.001, material.blend.x));
    if (witness.sun.w < 0.5) {
        return vec4f(texel.rgb * pixel.baked, 0.3 + 0.7 * foam);
    }
    let sun = witness_sun();
    let depth = input.position.w;
    let screen = witness_screen(input);
    let straight = witness_depth(screen) - depth;
    let edge = saturate(8.0 * straight);
    let push = bumps.xy * v * material.blend.w;
    let bent = witness_depth(screen + push * edge) - depth;
    let gap = select(straight, bent, bent > 0.0);
    let behind = water_background_at(vec2i(saturate(screen + push * saturate(8.0 * bent)) * water_viewport())) * mix(vec3f(1.0), material.colour.rgb, edge);
    let map = witness.colour_map;
    let island = textureSample(colour_map3, material_sampler, saturate((input.relative.xy + scene.origin.xy) * map.x + map.zw));
    let through = max(0.0, exp2(-(0.1 + 7.9 * island.a * island.a) * abs(gap)) - 0.01);
    let light = witness_sunlight(input.relative, pixel.ground);
    let facing = saturate(dot(pixel.normal, sun));
    let water = 0.25 * island.rgb * (1.0 - through) * (pixel.baked + 0.4 * facing * light) + behind * through * (1.0 - 0.5 * saturate(8.0 * gap));
    var colour = mix(behind, water, saturate((1.0 - material.colour.w * 0.1) * pixel.ground.z)) * (1.0 - edge * foam);
    let glancing = 0.02 + 0.98 * min(1.0, exp2(-9.0 * saturate(dot(pixel.normal, pixel.to_camera))));
    colour += witness_sky(reflect(-pixel.to_camera, pixel.normal)) * dot(pixel.baked, vec3f(0.221729, 0.162338, 0.117096)) * v * glancing * edge * (1.0 - foam);
    let halfway = normalize(pixel.to_camera + sun);
    let shine = pow(saturate(dot(pixel.normal, halfway)), 4096.0) * 512.25;
    colour += edge * v * shine * light * (0.02 * texel.a + 0.98 * texel.a * witness_specular_edge(dot(sun, halfway)));
    colour += foam * edge * texel.rgb * (0.78 * facing * facing * light + 0.39 * pixel.baked * (1.0 + saturate(dot(pixel.normal, pixel.ground))));
    return vec4f(colour, 1.0);
}
