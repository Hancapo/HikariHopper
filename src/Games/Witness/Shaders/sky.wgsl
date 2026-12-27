// The Witness' sky: its fog's colour rising into the sky's, warmer towards the sun, and the sun's disc. Put after
// Witness/frame.wgsl.

struct SkyVaryings {
    @builtin(position) position: vec4f,
    @location(0) at: vec2f,
};

@vertex
fn vs_sky(@builtin(vertex_index) index: u32) -> SkyVaryings {
    let corner = vec2f(f32((index << 1u) & 2u), f32(index & 2u)) * 2.0 - 1.0;
    return SkyVaryings(vec4f(corner, 0.0, 1.0), corner);
}

@fragment
fn fs_sky(input: SkyVaryings) -> @location(0) vec4f {
    let tangent = scene.projection.y;
    let ray = normalize(scene.forward.xyz + scene.right.xyz * input.at.x * tangent * scene.projection.x + scene.up.xyz * input.at.y * tangent);
    let disc = smoothstep(0.0, 1.0, saturate((dot(ray, witness_sun()) - 0.9985) * 2500.0));
    return vec4f(witness_sky(ray) + disc * vec3f(256.0, 204.8, 102.4), 1.0);
}

// The whole of the reflection map: the sky above, and what the ground gives back below.
@fragment
fn fs_sky_map(input: SkyVaryings) -> @location(0) vec4f {
    let uv = input.at * 0.5 + 0.5;
    let upper = uv.x > 0.5;
    let p = vec2f(select(uv.x - 0.25, uv.x - 0.75, upper) * 4.0 * select(-1.0, 1.0, upper), (uv.y - 0.5) * 2.0);
    let ray = normalize(vec3f(2.0 * p, (1.0 - dot(p, p)) * select(-1.0, 1.0, upper)));
    return vec4f(select(witness.fog.rgb * 0.3, witness_sky(ray), ray.z > 0.0), 1.0);
}
