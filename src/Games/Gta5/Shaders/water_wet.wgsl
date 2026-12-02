// GTA V's water foam, as the game makes it on the GPU every frame (waterTex.fxc's wet map): a field over the waves'
// square (Gta5/water_waves.wgsl), its corner following the camera with theirs, of how wet the water is and its foam's
// tension (ViewportRenderer.WaterWaves.cs). Each frame each cell, from where it was before the field moved, spreads
// into its neighbours and its tension fades; then it rises quickly towards half the wave there, and a tension of the
// wave over a tenth of a metre times the weather's foam intensity, and falls back slowly. The foam the water reads is
// the tension four times over, faded out towards the square's edge.

struct Wet {
    // The step (the frame's time) and the weather's foam intensity (OceanFoamIntensity times the timecycle's
    // water_foam_intensity_mult); then how many cells the square moved since last frame.
    params: vec4f,
};

@group(0) @binding(0) var<uniform> wet: Wet;
@group(0) @binding(1) var wet_previous: texture_2d<f32>;
@group(0) @binding(2) var wet_heights: texture_2d<f32>;

const WET_CELLS: i32 = 256;

@vertex
fn vs_water_wet(@builtin(vertex_index) index: u32) -> @builtin(position) vec4f {
    let corner = vec2f(f32((index << 1u) & 2u), f32(index & 2u));
    return vec4f(corner * 2.0 - 1.0, 0.0, 1.0);
}

// A cell of the wet map, the map tiling, as the game reads it.
fn wet_load(cell: vec2i) -> vec2f {
    return textureLoad(wet_previous, (cell % WET_CELLS + WET_CELLS) % WET_CELLS, 0).rg;
}

@fragment
fn fs_water_wet(@builtin(position) position: vec4f) -> @location(0) vec4f {
    let cell = vec2i(position.xy);
    let dt = wet.params.x;
    let source = cell + vec2i(wet.params.zw);
    let old = wet_load(source);
    let around = (wet_load(source + vec2i(1, 0)) + wet_load(source + vec2i(0, 1)) + wet_load(source + vec2i(-1, 0))
        + wet_load(source + vec2i(0, -1))) * 0.25;
    var value = mix(old, around, saturate(10.0 * vec2f(0.25, 0.5) * dt));
    value.y = mix(value.y, 0.0, dt * 0.15);
    let height = textureLoad(wet_heights, cell, 0).r;
    let goal = vec2f(height * 0.5, clamp(height - 0.1, 0.0, 2.0) * wet.params.y);
    let blend = mix(vec2f(0.01, 0.001), saturate(10.0 * vec2f(0.1, 0.3) * dt), step(value, goal));
    return vec4f(mix(value, goal, blend), 0.0, 0.0);
}

struct FoamOut {
    // The foam the water reads (the game's FoamRT): the tension four times over, faded out from the square's middle.
    @location(0) foam: vec4f,
    // The wetness alone, which the shore's foam reads.
    @location(1) wetness: vec4f,
};

@fragment
fn fs_water_foam(@builtin(position) position: vec4f) -> FoamOut {
    let cell = vec2i(position.xy);
    let tex = (vec2f(cell) + 0.5) / f32(WET_CELLS);
    let fade = saturate(0.5 - length(tex - 0.5)) * 2.0;
    let value = textureLoad(wet_previous, cell, 0).rg;
    var out: FoamOut;
    out.foam = vec4f(saturate(value.y * 4.0) * pow(fade, 0.25), 0.0, 0.0, 0.0);
    out.wetness = vec4f(value.x, 0.0, 0.0, 0.0);
    return out;
}
