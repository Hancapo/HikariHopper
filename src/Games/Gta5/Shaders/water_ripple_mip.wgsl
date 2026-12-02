// A mip of GTA V's water ripples' bump (Gta5/water_ripples.wgsl) from the one above: each texel the average of the four
// it covers.

@group(0) @binding(0) var ripple_above: texture_2d<f32>;

@vertex
fn vs_water_ripple_mip(@builtin(vertex_index) index: u32) -> @builtin(position) vec4f {
    let corner = vec2f(f32((index << 1u) & 2u), f32(index & 2u));
    return vec4f(corner * 2.0 - 1.0, 0.0, 1.0);
}

@fragment
fn fs_water_ripple_mip(@builtin(position) position: vec4f) -> @location(0) vec4f {
    let texel = vec2i(position.xy) * 2;
    return (textureLoad(ripple_above, texel, 0) + textureLoad(ripple_above, texel + vec2i(1, 0), 0)
        + textureLoad(ripple_above, texel + vec2i(0, 1), 0) + textureLoad(ripple_above, texel + vec2i(1, 1), 0)) * 0.25;
}
