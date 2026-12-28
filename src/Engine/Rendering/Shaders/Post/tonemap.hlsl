float3 grade_filter(float y);
float4 grade_glow(float3 level, float exposure);
float grade_stops(float2 uv, float stops);
float3 grade(float3 mapped, float3 hdr);

// Drawables' HDR colour to the display, as GTA V's post-process does it: the exposure Post/exposure.hlsl works out
// (PS_CalculateExposure's, eased over the frames towards what the frame's mean luminance asks for), the bloom (Post/bloom.hlsl)
// added as PS_Composite adds it, then PS_Composite's filmic curve (Hable's, visualsettings.dat's bright and dark settings, blended by the exposure) scaled so its white
// point is one. The game's colour correction, shift and desaturation are neutral in clear weather. Then its gamma:
// the game raises the colour to its Gamma itself (one over 2.2 at the brightness slider's middle) for a plain 8-bit
// target. Its dither is the window's, once the frame is done (Post/present.hlsl). The HDR target holds premultiplied colour and coverage, so
// this is blended over what is already drawn (the backdrop) where there is a drawable; past its edges, its glow is
// added over the backdrop.
// A game may grade the frame its own way (GameLighting.ToneMapModule): the module ends with the file that says how, its
// grade_filter before the exposure and its grade after the tone map; the engine's, Post/grade_none.hlsl, grades nothing. It
// also says how the bloom goes over the frame (grade_glow: the light to add, and how much of the frame is kept under it)
// and how a pixel is exposed (grade_stops, from the frame's stops).
// Scene and the colour helpers come from Scene/scene.hlsl, the light from Scene/light.hlsl.

Texture2D<float4> hdr_texture : register(t0, space2);
ByteAddressBuffer frame_mean : register(t1, space2);
Texture2D<float4> bloom_texture : register(t2, space2);
static const SamplerState bloom_sampler = samplers[samplerIndices1[3]];

// For a grade that adds the bloom itself: the frame's at the pixel, exposed; and where the pixel is, 0 to 1.
static float3 grade_bloom;
static float2 grade_uv;

float4 vs_tonemap(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

// PS_Composite's gamma: the tone-mapped colour raised to its Gamma, as the game writes it.
float3 game_gamma(float3 mapped)
{
    return pow(mapped, (float3)light.filmic_bright1.w);
}

// The game's display colour for the frame, which goes to the window in sRGB: the window encodes what it's given with
// the sRGB curve, so it's given the colour that curve turns into the game's.
float3 to_target(float3 display)
{
    return srgb_to_linear(display);
}

// f(x) = (x(Ax + CB) + DE) / (x(Ax + B) + DF) - E/F, with p0 = (A, B, C, D) and p1 = (E, F, W).
float3 filmic(float3 x, float4 p0, float4 p1)
{
    return (x * (p0.x * x + p0.z * p0.y) + p0.w * p1.x) / (x * (p0.x * x + p0.y) + p0.w * p1.y) - p1.x / p1.y;
}

float4 composite_between(float2 place, float4 bloom, float3 glow, float exposure, float4 p0, float4 p1, float white, float3 gradient);
float4 composite(float4 stored, float4 bloom, float3 glow, float exposure, float4 p0, float4 p1, float white, float3 gradient);

float4 fs_tonemap(float4 frag : SV_Position) : SV_Target0
{
    // The exposure Post/exposure.hlsl eased towards the frame's.
    float stops = frame_mean.Load<float>(1 * 4);
    float t = filmic_blend(stops);
    float4 p0 = lerp(light.filmic_bright0, light.filmic_dark0, t);
    float4 p1 = lerp(light.filmic_bright1, light.filmic_dark1, t);
    float white = filmic((float3)p1.z, p0, p1).x;
    float exposure = exp2(stops);
    float2 window_size = scene.viewport.xy;
    float2 uv = frag.xy / window_size;
    float4 bloom = grade_glow(bloom_texture.SampleLevel(bloom_sampler, uv, 0.0).rgb, exposure);
    grade_bloom = bloom.rgb * exposure;
    // The filmic curve is the frame's; how bright the pixel is, its game's say.
    exposure = exp2(grade_stops(uv, stops));
    grade_uv = uv;
    // Past the drawable, its glow alone, added over the backdrop; where there is no glow either, the backdrop as is.
    float3 glow = saturate(filmic(bloom.rgb * exposure, p0, p1) / white);
    // The HDR target at the window's size is read pixel for pixel. At another render scale it is read across the
    // pixel and each read tone-mapped before they are averaged, so highlights don't blow up as they shrink: two by two
    // reads when it is larger (supersampled; at twice the size, each of its pixels once), one bilinear read when smaller.
    // A read between its pixels tone-maps the four around it and blends those, rather than blend the HDR colour first.
    float2 size = (float2)(dimensions(hdr_texture));
    // The grade's filter before the exposure, at this pixel's height.
    float3 gradient = grade_filter(uv.y);
    float4 result = (float4)0.0;
    if (all(abs(size - window_size) < (float2)0.5)) {
        result = composite(hdr_texture.Load(int3((int2)frag.xy, 0)), bloom, glow, exposure, p0, p1, white, gradient);
    } else {
        int n = (size.x > window_size.x + 0.5 ? 2 : 1);
        for (int y = 0; y < n; y++) {
            for (int x = 0; x < n; x++) {
                float2 at = (floor(frag.xy) + (float2(float(x), float(y)) + 0.5) / float(n)) / window_size;
                result += composite_between(at * size, bloom, glow, exposure, p0, p1, white, gradient);
            }
        }
        result /= float(n * n);
    }
    if (all(result == (float4)0.0)) {
        discard;
    }
    return result;
}

// The HDR target at a point between its pixels (in its pixels, from its corner): the four pixels around it, each
// tone-mapped, blended by how near the point is to each, as a bilinear read would blend them.
float4 composite_between(float2 place, float4 bloom, float3 glow, float exposure, float4 p0, float4 p1, float white, float3 gradient)
{
    int2 last = (int2)(dimensions(hdr_texture)) - 1;
    float2 centred = place - 0.5;
    int2 corner = (int2)(floor(centred));
    float2 weight = centred - floor(centred);
    float4 sum = (float4)0.0;
    for (int y = 0; y < 2; y++) {
        for (int x = 0; x < 2; x++) {
            int2 texel = clamp(corner + int2(x, y), (int2)0, last);
            float w = (x == 1 ? weight.x : 1.0 - weight.x) * (y == 1 ? weight.y : 1.0 - weight.y);
            if (w > 0.0) {
                sum += w * composite(hdr_texture.Load(int3(texel, 0)), bloom, glow, exposure, p0, p1, white, gradient);
            }
        }
    }
    return sum;
}

// One read of the HDR target, tone-mapped and premultiplied by its coverage over the backdrop, with the glow over the
// part of it the drawable doesn't cover. The grade's filter multiplies the colour before its exposure.
float4 composite(float4 stored, float4 bloom, float3 glow, float exposure, float4 p0, float4 p1, float white, float3 gradient)
{
    float coverage = stored.a;
    if (coverage <= 0.0) {
        return float4(to_target(game_gamma(glow)), 0.0);
    }
    float3 hdr = max(stored.rgb / coverage, (float3)0.0);
    // PS_Composite keeps the scene and its bloom to half-float range, then exposes it.
    float3 exposed = min(hdr * bloom.a + bloom.rgb, (float3)65504.0) * gradient * exposure;
    float3 mapped = saturate(filmic(exposed, p0, p1) / white);
    return float4(grade(mapped, hdr) * coverage + to_target(game_gamma(glow)) * (1.0 - coverage), coverage);
}
