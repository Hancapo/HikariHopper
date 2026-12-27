// GTA V's water foam, as the game makes it on the GPU every frame (waterTex.fxc's wet map): a field over the waves'
// square (Gta5/water_waves.hlsl), its corner following the camera with theirs, of how wet the water is and its foam's
// tension (GtaLighting.WaterWaves.cs). Each frame each cell, from where it was before the field moved, spreads
// into its neighbours and its tension fades; then it rises quickly towards half the wave there, and a tension of the
// wave over a tenth of a metre times the weather's foam intensity, and falls back slowly. The foam the water reads is
// the tension four times over, faded out towards the square's edge.

struct Wet {
    // The step (the frame's time) and the weather's foam intensity (OceanFoamIntensity times the timecycle's
    // water_foam_intensity_mult); then how many cells the square moved since last frame.
    float4 params;
};

ConstantBuffer<Wet> wet : register(b0, space1);
Texture2D<float4> wet_previous : register(t1, space1);
Texture2D<float4> wet_heights : register(t2, space1);

static const int WET_CELLS = 256;

float4 vs_water_wet(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

// A cell of the wet map, the map tiling, as the game reads it.
float2 wet_load(int2 cell)
{
    return wet_previous.Load(int3((cell % WET_CELLS + WET_CELLS) % WET_CELLS, 0)).rg;
}

float4 fs_water_wet(float4 position : SV_Position) : SV_Target0
{
    int2 cell = (int2)position.xy;
    float dt = wet.params.x;
    int2 source = cell + (int2)wet.params.zw;
    float2 old = wet_load(source);
    float2 around = (wet_load(source + int2(1, 0)) + wet_load(source + int2(0, 1)) + wet_load(source + int2(-1, 0))
        + wet_load(source + int2(0, -1))) * 0.25;
    float2 value = lerp(old, around, saturate(10.0 * float2(0.25, 0.5) * dt));
    value.y = lerp(value.y, 0.0, dt * 0.15);
    float height = wet_heights.Load(int3(cell, 0)).r;
    float2 goal = float2(height * 0.5, clamp(height - 0.1, 0.0, 2.0) * wet.params.y);
    float2 blend = lerp(float2(0.01, 0.001), saturate(10.0 * float2(0.1, 0.3) * dt), step(value, goal));
    return float4(lerp(value, goal, blend), 0.0, 0.0);
}

// The foam the water and the shore's foam read (the game's FoamRT): the tension four times over, faded out from the
// square's middle.
float4 fs_water_foam(float4 position : SV_Position) : SV_Target0
{
    int2 cell = (int2)position.xy;
    float2 tex = ((float2)cell + 0.5) / float(WET_CELLS);
    float fade = saturate(0.5 - length(tex - 0.5)) * 2.0;
    float2 value = wet_previous.Load(int3(cell, 0)).rg;
    return float4(saturate(value.y * 4.0) * pow(fade, 0.25), 0.0, 0.0, 0.0);
}
