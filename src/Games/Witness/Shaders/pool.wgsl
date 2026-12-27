// A pool: still water of its entity's own colour. Slot: its ripples. Its values follow its placement's record: how it
// tints what's seen through it and its own light, then how it mirrors.

fn witness_vertex(position: vec3f, colour: vec4f, middle: vec3f) -> vec3f {
    return position;
}

fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let position = input.relative + scene.origin.xyz;
    let to_camera = normalize(scene.eye.xyz - position);
    let placement = witness_placement(input.placement);
    let baked = witness_baked(placement, input.uv.zw);
    if (witness.sun.w < 0.5 || input.placement == 0u) {
        return vec4f(vec3f(0.2, 0.57, 0.83) * baked * 0.3, 0.5);
    }
    let own = witness_placement(input.placement + 1u);
    let at = 0.01 * position.xy;
    let ripples = textureSample(normal_map0, material_sampler, at + vec2f(0.0, 0.02 * witness.wind.w)).xy
        + textureSample(normal_map0, material_sampler, at + vec2f(0.02 * witness.wind.w, 0.0)).xy;
    let normal = normalize(vec3f((2.0 * ripples - 2.0) * vec2f(1.0, -1.0) * own.atlas.z, 16.0));
    let mirrors = mix(own.atlas.x, 1.0, min(1.0, exp2(-9.0 * dot(to_camera, normal))));
    let depth = input.position.w;
    let screen = witness_screen(input);
    let edge = saturate(8.0 * (witness_depth(screen) - depth));
    let behind = witness_behind(screen, normal, depth);
    let through = exp2(-abs(behind.gap) * placement.colour.w);
    var colour = behind.colour * mix(vec3f(1.0), own.rect.rgb, edge) * through + (baked + own.rect.w) * placement.colour.rgb * max(0.0, 1.0 - through);
    colour += witness_mirrored(input.relative, normal, reflect(-to_camera, normal)) * mirrors * edge * own.atlas.y;
    return vec4f(colour, 1.0);
}
