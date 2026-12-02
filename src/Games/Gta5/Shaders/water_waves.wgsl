// GTA V's water waves, as the game simulates them on the GPU every frame (waterTex.fxc's waterupdate): a field of
// heights and velocities, 256 by 256 cells of two metres, over the 512 metres around the camera, whose corner follows
// the camera two metres at a time (ViewportRenderer.WaterWaves.cs). In order:
//   - The velocity: last frame's, where the cell was before the field moved with the camera, pushed by the ocean wave
//     texture's noise and by its swell rolling past, pulled towards the neighbours' heights, back to level, and slowed.
//   - The shore's waves: water.xml's wave quads push the velocity with the shore wave texture, turned their way and
//     rolling along it.
//   - The calming quads damp the velocity, so harbours and pools stay still.
//   - The height: last frame's, where the cell was before, moved by the velocity.
// Every velocity is kept within ten either way, and one that runs away, nought, as the game keeps them.

struct Waves {
    // The step (the frame's time three quarters over), the time in milliseconds, the swell's time offset, and how hard
    // the noise pushes.
    params0: vec4f,
    // The swell's wavelength scale, how strongly the ocean swells, how strongly the shore's waves push, and this
    // frame's random offset into the noise.
    params1: vec4f,
    // The field's corner on the map, and how many cells it moved since last frame.
    base: vec4f,
};

// A calming or wave quad: its rectangle on the map, and its dampening, or its amplitude and direction.
struct WaveQuad {
    rectangle: vec4f,
    values: vec4f,
};

@group(0) @binding(0) var<uniform> waves: Waves;
@group(0) @binding(1) var wave_height: texture_2d<f32>;
@group(0) @binding(2) var wave_velocity: texture_2d<f32>;
@group(0) @binding(3) var wave_texture: texture_2d<f32>;
@group(0) @binding(4) var wave_wrap: sampler;
@group(0) @binding(5) var<storage, read> wave_quads: array<WaveQuad>;

const WAVE_CELLS: i32 = 256;
const WAVE_CELL_SIZE: f32 = 2.0;
// The cells over the wave textures' 128 texels.
const WAVE_TEXTURE_SCALE: f32 = 2.0;

// A cell's value, nought outside the field: the water just come into it starts level and still.
fn wave_load(field: texture_2d<f32>, cell: vec2i) -> f32 {
    if (any(cell < vec2i(0)) || any(cell >= vec2i(WAVE_CELLS))) {
        return 0.0;
    }
    return textureLoad(field, cell, 0).r;
}

// The game's emergency fix: within ten either way, and nought where it ran away.
fn wave_kept(velocity: f32) -> f32 {
    let kept = clamp(velocity, -10.0, 10.0);
    return select(0.0, kept, abs(kept) < 9.0);
}

@vertex
fn vs_water_waves(@builtin(vertex_index) index: u32) -> @builtin(position) vec4f {
    let corner = vec2f(f32((index << 1u) & 2u), f32(index & 2u));
    return vec4f(corner * 2.0 - 1.0, 0.0, 1.0);
}

@fragment
fn fs_water_wave_velocity(@builtin(position) position: vec4f) -> @location(0) vec4f {
    let cell = vec2i(position.xy);
    let moved = vec2i(waves.base.zw);
    let source = cell + moved;
    let dt = waves.params0.x;
    let tex = (vec2f(cell) + 0.5) / f32(WAVE_CELLS) + vec2f(moved) / f32(WAVE_CELLS);
    var velocity = wave_load(wave_velocity, source);
    // The noise, and the swell rolling past; the texture's offset kept as the game's older one had it.
    let offset = -0.5 + 2.0 / 255.0;
    velocity += (textureSampleLevel(wave_texture, wave_wrap, 4.0 * tex * WAVE_TEXTURE_SCALE + waves.params1.w, 0.0).r + offset) * waves.params0.w * dt;
    let ht = tex * WAVE_TEXTURE_SCALE + waves.base.xy / WAVE_CELL_SIZE / f32(WAVE_CELLS);
    let push = textureSampleLevel(wave_texture, wave_wrap, ht * waves.params1.x + vec2f(waves.params0.y / 400000.0, waves.params0.z), 0.0).r;
    velocity += (push + offset) * waves.params1.y * dt;
    // The spring towards the neighbours' heights, back to level, and friction.
    let height = wave_load(wave_height, source);
    let side = vec4f(wave_load(wave_height, source + vec2i(1, 0)), wave_load(wave_height, source + vec2i(0, 1)),
        wave_load(wave_height, source + vec2i(-1, 0)), wave_load(wave_height, source + vec2i(0, -1)));
    let corner = vec4f(wave_load(wave_height, source + vec2i(1, 1)), wave_load(wave_height, source + vec2i(-1, -1)),
        wave_load(wave_height, source + vec2i(-1, 1)), wave_load(wave_height, source + vec2i(1, -1)));
    let average = dot(side * 0.18 + corner * 0.07, vec4f(1.0));
    velocity -= (height - average) * dt * 40.0;
    velocity -= height * dt * 0.5;
    velocity *= pow(0.7, dt);
    return vec4f(wave_kept(velocity), 0.0, 0.0, 0.0);
}

@fragment
fn fs_water_wave_height(@builtin(position) position: vec4f) -> @location(0) vec4f {
    let cell = vec2i(position.xy);
    let height = wave_load(wave_height, cell + vec2i(waves.base.zw)) + waves.params0.x * wave_load(wave_velocity, cell);
    return vec4f(clamp(height, -2000.0, 2000.0), 0.0, 0.0, 0.0);
}

// A calming or wave quad over the field, its rectangle drawn a metre back as the game draws it, through the game's
// view of the field (source its corner across, and source a metre before its corner down), with where it falls on the field.
struct QuadVarying {
    @builtin(position) position: vec4f,
    @location(0) screen: vec2f,
    @location(1) @interpolate(flat) quad: u32,
};

@vertex
fn vs_water_wave_quad(@builtin(vertex_index) index: u32, @builtin(instance_index) quad: u32) -> QuadVarying {
    let corners = array<vec2f, 6>(vec2f(0.0, 0.0), vec2f(1.0, 0.0), vec2f(1.0, 1.0), vec2f(0.0, 0.0), vec2f(1.0, 1.0), vec2f(0.0, 1.0));
    let r = wave_quads[quad].rectangle;
    let world = mix(r.xy, r.zw, corners[index]) - 1.0;
    let extent = f32(WAVE_CELLS) * WAVE_CELL_SIZE;
    // The field's first row is its corner's (the map's south), at the top.
    let screen = (world - (waves.base.xy - vec2f(0.0, 1.0))) / extent;
    var out: QuadVarying;
    out.position = vec4f(screen.x * 2.0 - 1.0, 1.0 - screen.y * 2.0, 0.0, 1.0);
    out.screen = screen;
    out.quad = quad;
    return out;
}

@fragment
fn fs_water_wave_shore(in: QuadVarying) -> @location(0) vec4f {
    let quad = wave_quads[in.quad];
    let direction = normalize(quad.values.yz);
    let mult = waves.params1.z * quad.values.x * waves.params0.x;
    let along = -direction;
    let across = vec2f(-direction.y, direction.x);
    let wave_tex = in.screen + waves.base.xy / WAVE_CELL_SIZE / f32(WAVE_CELLS);
    let turned = vec2f(dot(wave_tex, along), dot(wave_tex, across));
    let uv = turned * WAVE_TEXTURE_SCALE + vec2f(waves.params0.y / 50000.0, 0.0);
    let push = (1.723 * textureSampleLevel(wave_texture, wave_wrap, uv, 0.0).r - 0.723) * mult;
    return vec4f(wave_kept(wave_load(wave_velocity, vec2i(in.position.xy)) + push), 0.0, 0.0, 0.0);
}

@fragment
fn fs_water_wave_calming(in: QuadVarying) -> @location(0) vec4f {
    let damped = wave_load(wave_velocity, vec2i(in.position.xy)) * pow(wave_quads[in.quad].values.x, waves.params0.x);
    return vec4f(wave_kept(damped), 0.0, 0.0, 0.0);
}
