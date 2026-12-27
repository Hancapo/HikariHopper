// GTA V's water waves, as the game simulates them on the GPU every frame (waterTex.fxc's waterupdate): a field of
// heights and velocities, 256 by 256 cells of two metres, over the 512 metres around the camera, whose corner follows
// the camera two metres at a time (GtaLighting.WaterWaves.cs). In order:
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
    float4 params0;
    // The swell's wavelength scale, how strongly the ocean swells, how strongly the shore's waves push, and this
    // frame's random offset into the noise.
    float4 params1;
    // The field's corner on the map, and how many cells it moved since last frame.
    float4 base;
};

// A calming or wave quad: its rectangle on the map, and its dampening, or its amplitude and direction.
struct WaveQuad {
    float4 rectangle;
    float4 values;
};

ConstantBuffer<Waves> waves : register(b0, space1);
Texture2D<float4> wave_height : register(t1, space1);
Texture2D<float4> wave_velocity : register(t2, space1);
Texture2D<float4> wave_texture : register(t3, space1);
static const SamplerState wave_wrap = samplers[samplerIndices0[4]];
ByteAddressBuffer wave_quads : register(t5, space1);

static const int WAVE_CELLS = 256;
static const float WAVE_CELL_SIZE = 2.0;
// The cells over the wave textures' 128 texels.
static const float WAVE_TEXTURE_SCALE = 2.0;

// A cell's value, nought outside the field: the water just come into it starts level and still.
float wave_load(Texture2D<float4> field, int2 cell)
{
    if (any(cell < (int2)0) || any(cell >= (int2)WAVE_CELLS)) {
        return 0.0;
    }
    return field.Load(int3(cell, 0)).r;
}

// The game's emergency fix: within ten either way, and nought where it ran away.
float wave_kept(float velocity)
{
    float kept = clamp(velocity, -10.0, 10.0);
    return (abs(kept) < 9.0 ? kept : 0.0);
}

float4 vs_water_waves(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

float4 fs_water_wave_velocity(float4 position : SV_Position) : SV_Target0
{
    int2 cell = (int2)position.xy;
    int2 moved = (int2)waves.base.zw;
    int2 source = cell + moved;
    float dt = waves.params0.x;
    float2 tex = ((float2)cell + 0.5) / float(WAVE_CELLS) + (float2)moved / float(WAVE_CELLS);
    float velocity = wave_load(wave_velocity, source);
    // The noise, and the swell rolling past; the texture's offset kept as the game's older one had it.
    float offset = -0.5 + 2.0 / 255.0;
    velocity += (wave_texture.SampleLevel(wave_wrap, 4.0 * tex * WAVE_TEXTURE_SCALE + waves.params1.w, 0.0).r + offset) * waves.params0.w * dt;
    float2 ht = tex * WAVE_TEXTURE_SCALE + waves.base.xy / WAVE_CELL_SIZE / float(WAVE_CELLS);
    float push = wave_texture.SampleLevel(wave_wrap, ht * waves.params1.x + float2(waves.params0.y / 400000.0, waves.params0.z), 0.0).r;
    velocity += (push + offset) * waves.params1.y * dt;
    // The spring towards the neighbours' heights, back to level, and friction.
    float height = wave_load(wave_height, source);
    float4 side = float4(wave_load(wave_height, source + int2(1, 0)), wave_load(wave_height, source + int2(0, 1)),
        wave_load(wave_height, source + int2(-1, 0)), wave_load(wave_height, source + int2(0, -1)));
    float4 corner = float4(wave_load(wave_height, source + int2(1, 1)), wave_load(wave_height, source + int2(-1, -1)),
        wave_load(wave_height, source + int2(-1, 1)), wave_load(wave_height, source + int2(1, -1)));
    float average = dot(side * 0.18 + corner * 0.07, (float4)1.0);
    velocity -= (height - average) * dt * 40.0;
    velocity -= height * dt * 0.5;
    velocity *= pow(0.7, dt);
    return float4(wave_kept(velocity), 0.0, 0.0, 0.0);
}

float4 fs_water_wave_height(float4 position : SV_Position) : SV_Target0
{
    int2 cell = (int2)position.xy;
    float height = wave_load(wave_height, cell + (int2)waves.base.zw) + waves.params0.x * wave_load(wave_velocity, cell);
    return float4(clamp(height, -2000.0, 2000.0), 0.0, 0.0, 0.0);
}

// A calming or wave quad over the field, its rectangle drawn a metre back as the game draws it, through the game's
// view of the field (source its corner across, and source a metre before its corner down), with where it falls on the field.
struct QuadVarying {
    float4 position : SV_Position;
    float2 screen : LOC0;
    nointerpolation uint quad : LOC1;
};

QuadVarying vs_water_wave_quad(uint index : SV_VertexID, uint quad : SV_InstanceID)
{
    index += firstVertex;
    quad += firstInstance;
    float2 corners[6] = { float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0), float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0) };
    float4 r = wave_quads.Load<WaveQuad>(quad * sizeof(WaveQuad)).rectangle;
    float2 world = lerp(r.xy, r.zw, corners[index]) - 1.0;
    float extent = float(WAVE_CELLS) * WAVE_CELL_SIZE;
    // The field's first row is its corner's (the map's south), at the top.
    float2 screen = (world - (waves.base.xy - float2(0.0, 1.0))) / extent;
    QuadVarying result = (QuadVarying)0;
    result.position = float4(screen.x * 2.0 - 1.0, 1.0 - screen.y * 2.0, 0.0, 1.0);
    result.screen = screen;
    result.quad = quad;
    return result;
}

float4 fs_water_wave_shore(QuadVarying inputData) : SV_Target0
{
    WaveQuad quad = wave_quads.Load<WaveQuad>(inputData.quad * sizeof(WaveQuad));
    float2 direction = normalize(quad.values.yz);
    float mult = waves.params1.z * quad.values.x * waves.params0.x;
    float2 along = -direction;
    float2 across = float2(-direction.y, direction.x);
    float2 wave_tex = inputData.screen + waves.base.xy / WAVE_CELL_SIZE / float(WAVE_CELLS);
    float2 turned = float2(dot(wave_tex, along), dot(wave_tex, across));
    float2 uv = turned * WAVE_TEXTURE_SCALE + float2(waves.params0.y / 50000.0, 0.0);
    float push = (1.723 * wave_texture.SampleLevel(wave_wrap, uv, 0.0).r - 0.723) * mult;
    return float4(wave_kept(wave_load(wave_velocity, (int2)inputData.position.xy) + push), 0.0, 0.0, 0.0);
}

float4 fs_water_wave_calming(QuadVarying inputData) : SV_Target0
{
    float damped = wave_load(wave_velocity, (int2)inputData.position.xy) * pow(wave_quads.Load<WaveQuad>(inputData.quad * sizeof(WaveQuad)).values.x, waves.params0.x);
    return float4(wave_kept(damped), 0.0, 0.0, 0.0);
}
