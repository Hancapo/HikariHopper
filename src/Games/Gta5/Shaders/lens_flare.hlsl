// GTA V's lens flare in its world, as the game draws it (the same in Enhanced), into the HDR frame after
// the world, before the post-process:
//   - How much of the sun shows: the game draws a disc 0.4 times the sun's (sky_system's sun_visibility technique) at the
//     far plane where only the sky is, stippled away where the fog hides it, and counts the pixels that pass with an
//     occlusion query it reads frames later. WebGPU's occlusion queries only say whether any passed, so here the disc's
//     pixels test the world's depth themselves and count themselves; the count is read back a frame or two later, as the
//     game's buffered queries are (GtaWorldPasses.LensFlare.cs).
//   - The flare: its elements, laid out on the CPU as the game lays them out (GtaLensFlare.cs), drawn with the im
//     shader's colorcorrectedunlit and colorcorrectedunlitgradient techniques (the artefacts), added to the frame. The
//     rings (the chromatic texture's) are made here from their centre, radii and fade, as the game's strips are.
// Put after Scene/scene.hlsl, Scene/sky_system.hlsl and Gta5/sky.hlsl.

struct FlareVisibility {
    // The disc's radius; how much the fog hides of it (the sun's fog factor, which the game sends as noiseSoftness); and the
    // threshold the stipple also discards under (noiseThreshold, which the flare never sets on its shader: nought).
    float4 disc;
};

ConstantBuffer<FlareVisibility> flare_visibility : register(b8, space2);
Texture2D<float> flare_depth : register(t9, space2);
RWByteAddressBuffer flare_pixels : register(u10, space2);

// The disc's fan: its vertices less its centre and its closing corner.
static const uint SUN_FAN_SIDES = 22u;

struct SunVisibilityVarying {
    float4 position : SV_Position;
    // How much of the sun the fog leaves.
    float fog_blend : LOC0;
};

// vs_sun_visibility: the sun's disc of the visibility's radius, facing the camera, at the far plane; the fog along it.
SunVisibilityVarying vs_gta_sun_visibility(uint index : SV_VertexID)
{
    index += firstVertex;
    uint tri = index / 3u;
    uint corner = index % 3u;
    float2 place = (float2)0.0;
    if (corner != 0u) {
        float angle = float(tri + corner - 1u) * 6.2831853 / float(SUN_FAN_SIDES);
        place = float2(cos(angle), sin(angle));
    }
    float3 world = disc_world(sky.sun_position.xyz, flare_visibility.disc.x, place);
    SunVisibilityVarying result = (SunVisibilityVarying)0;
    result.position = sky_clip(world);
    result.fog_blend = 1.0 - gta_fog_no_haze(sky.fog, normalize(world - sky.camera.xyz) * DISC_FOG_DISTANCE).a * flare_visibility.disc.y;
    return result;
}

// ps_sun_visibility: the fog's stipple (StippleAlpha's 2 by 2 thresholds), then only where the sky is (nothing of the
// world drawn there: depth nought), each pixel that passes counted.
float4 fs_gta_sun_visibility(SunVisibilityVarying inputData) : SV_Target0
{
    float2 s = frac((inputData.position.xy - 0.5) * 0.5);
    float alpha_ref = 0.5 * dot(s, float2(1.0, 2.0)) + 0.2;
    if (inputData.fog_blend <= alpha_ref || inputData.fog_blend < flare_visibility.disc.z) {
        discard;
    }
    if (flare_depth.Load(int3((int2)inputData.position.xy, 0)) > 0.0) {
        discard;
    }
    flare_pixels.InterlockedAdd(0 * 4, 1u);
    return (float4)0.0;
}

// A sprite, as GtaLensFlareState.Build writes it.
//   A quad: its four corners in clip space, in the game's strip order (two a vector); its texture's cell; its colour
//   (the vertex colour, nought to one) and its emissive scale; the im shader's GeneralParams0 and 1; its texture and
//   kind (nought, or one for the artefacts' gradient).
//   A ring: its centre in clip space and its inner radii; its outer radii and the inner ring's offset; the line from
//   the sun to the centre, and its texture's first U and the step round; its colour and emissive scale; GeneralParams0
//   and 1; its texture, its kind (two), the rings' fade factor and the flare's fade.
struct FlareSprite {
    float4 v[7];
};

ByteAddressBuffer flare_sprites : register(t11, space2);
static const SamplerState flare_sampler = samplers[samplerIndices1[12]];
Texture2D<float4> flare_texture : register(t13, space2);

// The ring's entries round its circle.
static const uint RING_ENTRIES = 88u;

struct FlareVarying {
    float4 position : SV_Position;
    float2 uv : LOC0;
    // VS_ColorCorrectedUnlit's colour: the vertex colour squared, times the emissive scale.
    float3 colour : LOC1;
    nointerpolation float4 params0 : LOC2;
    nointerpolation float4 params1 : LOC3;
    nointerpolation float kind : LOC4;
};

FlareVarying flare_varying(FlareSprite s, float2 place, float2 uv, float3 colour)
{
    FlareVarying result = (FlareVarying)0;
    result.position = float4(place, 0.0, 1.0);
    result.uv = uv;
    result.colour = colour * colour * s.v[3].w;
    result.params0 = s.v[4];
    result.params1 = s.v[5];
    result.kind = s.v[6].y;
    return result;
}

// A quad's six corners from its strip of four.
FlareVarying vs_gta_flare_quad(uint index : SV_VertexID, uint instance : SV_InstanceID)
{
    index += firstVertex;
    instance += firstInstance;
    FlareSprite s = flare_sprites.Load<FlareSprite>(instance * sizeof(FlareSprite));
    uint strip[6] = { 0u, 1u, 2u, 2u, 1u, 3u };
    uint corner = strip[index];
    float4 pair = s.v[corner / 2u];
    float2 place = (corner % 2u == 1u ? pair.zw : pair.xy);
    float4 cell = s.v[2];
    float2 uv = float2((corner % 2u == 1u ? cell.x : cell.z), (corner >= 2u ? cell.w : cell.y));
    return flare_varying(s, place, uv, s.v[3].rgb);
}

// A ring's strip, as a list: each entry round it an outer corner (V one) and an inner one (V nought, offset towards the
// sun), the texture's U stepping round; its colour faded on the side away from the screen's centre, and by the flare's
// fade.
FlareVarying vs_gta_flare_ring(uint index : SV_VertexID, uint instance : SV_InstanceID)
{
    index += firstVertex;
    instance += firstInstance;
    FlareSprite s = flare_sprites.Load<FlareSprite>(instance * sizeof(FlareSprite));
    uint strip = index / 3u + index % 3u;
    uint entry = strip / 2u;
    bool inner = strip % 2u == 1u;
    float angle = float(entry % RING_ENTRIES) * 6.2831853 / float(RING_ENTRIES);
    float2 sin_cos = float2(sin(angle), cos(angle));
    float2 place = s.v[0].xy + s.v[1].xy * sin_cos;
    if (inner) {
        place = s.v[0].xy + s.v[0].zw * sin_cos + s.v[1].zw;
    }
    float u = s.v[2].z + float(entry) * s.v[2].w;
    float fade = s.v[6].w;
    float towards = clamp((0.5 * dot(s.v[2].xy * float2(1.0, -1.0), sin_cos) + 0.5) * s.v[6].z, 0.0, 1.0);
    float3 colour = s.v[3].rgb * (1.0 - towards * fade) * (1.0 - fade);
    return flare_varying(s, place, float2(u, (inner ? 0.0 : 1.0)), colour);
}

// PS_ColorCorrectedUnlit (desaturated by GeneralParams1's z, towards a grey boosted by its w) and, for the artefacts,
// PS_ColorCorrectedUnlitGradient (darkened towards the side facing the sun): the texture squared, times the colour.
float4 fs_gta_flare(FlareVarying inputData) : SV_Target0
{
    float4 colour = flare_texture.Sample(flare_sampler, inputData.uv);
    if (abs(inputData.kind - 1.0) < 0.5) {
        float2 pixel = inputData.position.xy / scene.viewport.zw;
        float along = saturate(dot((pixel - inputData.params0.zw) / inputData.params1.xy, inputData.params0.xy));
        return float4(colour.rgb * colour.rgb * inputData.colour * along * along, colour.a);
    }
    float grey = (colour.r + colour.g + colour.b) / 3.0 * inputData.params1.w;
    float3 shade = lerp(colour.rgb, (float3)grey, inputData.params1.z);
    return float4(shade * shade * inputData.colour, colour.a);
}
