// GTA V's water ripples, as the game simulates them on the GPU every frame (waterTex.fxc's UpdateBump): a 256 by 256
// field of heights and velocities around a half, tiling, each texel pulled towards its neighbours and back to level and
// pushed by the noise map at a new random offset each frame; and the bump the water reads, from each texel's lowest
// neighbours across it, the field's slope (ViewportRenderer.WaterRipples.cs). Its mips are made by
// Gta5/water_ripple_mip.wgsl.

struct Ripples {
    // WaterBumpParams[0]: how strongly a texel follows its neighbours, how strongly it settles back to level, the wind's
    // share (unused) and how much of its pull goes into its velocity.
    params0: vec4f,
    // WaterBumpParams[1]: the weather's RippleVelocityTransfer and RippleDisturb, the elapsed seconds, and the frame's
    // step times the weather's RippleSpeed.
    params1: vec4f,
    // This frame's random offset into the noise map.
    offset: vec4f,
};

@group(0) @binding(0) var<uniform> ripples: Ripples;
@group(0) @binding(1) var ripple_state: texture_2d<f32>;
@group(0) @binding(2) var ripple_noise: texture_2d<f32>;
@group(0) @binding(3) var ripple_wrap: sampler;

const RIPPLE_SIDE: i32 = 256;

@vertex
fn vs_water_ripples(@builtin(vertex_index) index: u32) -> @builtin(position) vec4f {
    let corner = vec2f(f32((index << 1u) & 2u), f32(index & 2u));
    return vec4f(corner * 2.0 - 1.0, 0.0, 1.0);
}

// A texel's height, the field tiling.
fn ripple_height(texel: vec2i) -> f32 {
    return textureLoad(ripple_state, (texel % RIPPLE_SIDE + RIPPLE_SIDE) % RIPPLE_SIDE, 0).r;
}

struct RippleOut {
    // The new height and velocity.
    @location(0) state: vec4f,
    // The bump: the field's slope across the texel, around a half.
    @location(1) bump: vec4f,
};

@fragment
fn fs_water_ripples(@builtin(position) position: vec4f) -> RippleOut {
    let texel = vec2i(position.xy);
    let current = textureLoad(ripple_state, texel, 0);
    let height = current.r;
    // The four beside it, then the four across its corners.
    let side = vec4f(ripple_height(texel + vec2i(1, 0)), ripple_height(texel + vec2i(0, 1)),
        ripple_height(texel + vec2i(-1, 0)), ripple_height(texel + vec2i(0, -1)));
    let corner = vec4f(ripple_height(texel + vec2i(1, 1)), ripple_height(texel + vec2i(1, -1)),
        ripple_height(texel + vec2i(-1, -1)), ripple_height(texel + vec2i(-1, 1)));
    // The lowest around each side, two texels out with the corners and itself.
    var low = side;
    low = min(low, vec4f(ripple_height(texel + vec2i(2, 0)), corner.x, height, corner.y));
    low = min(low, vec4f(corner.x, ripple_height(texel + vec2i(0, 2)), corner.w, height));
    low = min(low, vec4f(height, corner.w, ripple_height(texel + vec2i(-2, 0)), corner.z));
    low = min(low, vec4f(corner.y, height, corner.z, ripple_height(texel + vec2i(0, -2))));
    let bump = (low.zw - low.xy) * 3.0;
    let average = dot(side * 0.18 + corner * 0.07, vec4f(1.0));
    let uv = (vec2f(texel) + 0.5) / f32(RIPPLE_SIDE);
    let disturb = 2.0 * textureSampleLevel(ripple_noise, ripple_wrap, uv + ripples.offset.xy, 0.0).g - 1.0;
    let p0 = ripples.params0;
    let p1 = ripples.params1;
    let velocity = (0.5 - height) * p0.y + (average - height) * p0.x + disturb * p1.y;
    let next = height + (current.g - 0.5) * p1.x * p1.w + velocity * 0.5 * p0.w * p1.w * p1.w;
    let speed = current.g + velocity * p0.w * p1.w;
    var out: RippleOut;
    out.state = vec4f(next, speed, 1.0, 1.0);
    out.bump = vec4f(bump + 0.5, 1.0, 1.0);
    return out;
}
