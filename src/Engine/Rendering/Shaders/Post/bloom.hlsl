// GTA V Enhanced's bloom (postfx's PS_CalcBloom0, then the bloom effect's downsample and upsample filters), from the
// drawables' HDR target to a chain of eight levels, half the window down to 1/256 of it:
//   bright pass to a target half the window (Bloom Buffer Unfiltered) -> filtered into the first level, the same
//   size, weighted against fireflies (Karis's average) -> downsampled down the chain -> tent upsampled back up it,
//   each blended halfway into the level above
// The tone map adds the first level, the bloom, to the drawables before its filmic curve. The source is the HDR
// target for the bright pass, then what the pass before drew: one level each, so its size is the level's.
// A game may bloom its whole frame instead (WorldPasses.BloomWeights, RDR2's): no bright pass, the HDR target filtered straight
// into the first level, and each level blended by its weight.
// Scene comes from Scene/scene.hlsl, the light from Scene/light.hlsl.

Texture2D<float4> bloom_source : register(t0, space2);
static const SamplerState bloom_sampler = samplers[samplerIndices1[1]];
ByteAddressBuffer frame_mean : register(t2, space2);

struct BloomVarying {
    float4 position : SV_Position;
    float2 uv : LOC0;
};

// One triangle over the target, with its texture coordinates.
BloomVarying vs_bloom(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    BloomVarying result = (BloomVarying)0;
    result.position = float4(corner * 2.0 - 1.0, 0.0, 1.0);
    result.uv = float2(corner.x, 1.0 - corner.y);
    return result;
}

float2 source_texel()
{
    return 1.0 / (float2)(dimensions(bloom_source));
}

float3 tap(float2 uv)
{
    return bloom_source.SampleLevel(bloom_sampler, uv, 0.0).rgb;
}

// PS_CalcBloom0: a 3x3 box of the HDR target, exposed and over the filmic curve's white point (Filmic0.w), kept
// where its mean is past the threshold, faded in across the width (BloomParams). What isn't a number is dropped.
float4 fs_bloom_bright(BloomVarying inputData) : SV_Target0
{
    float2 texel = source_texel();
    float3 sum = (float3)0.0;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            sum += tap(inputData.uv + float2(float(x), float(y)) * texel);
        }
    }
    // The exposure Post/exposure.hlsl eased towards the frame's.
    float stops = frame_mean.Load<float>(1 * 4);
    float t = filmic_blend(stops);
    float white = lerp(light.filmic_bright1.z, light.filmic_dark1.z, t);
    // The HDR target is premultiplied by coverage: what isn't covered adds nothing.
    float3 colour = min(sum / 9.0, (float3)30000.0) * exp2(stops) / white;
    float luminance = max((colour.r + colour.g + colour.b) / 3.0, 1.4e-4);
    float3 bright = colour * saturate((luminance - light.bloom.x) * light.bloom.z);
    bool3 finite = (bright == bright) & (abs(bright) < (float3)3.0e38);
    return float4(select(finite, bright, (float3)0.0), 0.0);
}

float luma(float3 colour)
{
    return dot(colour, float3(0.2126, 0.7152, 0.0722));
}

// The bloom filter's 13 taps around the target's pixel, in the source's texels: the middle, four one texel off
// diagonally, and eight two texels off. Grouped into the inner four (half the result) and four squares of four, one
// per corner (an eighth each), each square sharing the middle.
struct Taps {
    float3 centre;
    float3 inner[4];
    float3 outer[8];
};

Taps taps(float2 uv)
{
    float2 texel = source_texel();
    Taps t = (Taps)0;
    t.centre = tap(uv);
    t.inner[0] = tap(uv + float2(-1.0, -1.0) * texel);
    t.inner[1] = tap(uv + float2(1.0, -1.0) * texel);
    t.inner[2] = tap(uv + float2(-1.0, 1.0) * texel);
    t.inner[3] = tap(uv + float2(1.0, 1.0) * texel);
    // Row by row: top left, top, top right, left, right, bottom left, bottom, bottom right.
    t.outer[0] = tap(uv + float2(-2.0, -2.0) * texel);
    t.outer[1] = tap(uv + float2(0.0, -2.0) * texel);
    t.outer[2] = tap(uv + float2(2.0, -2.0) * texel);
    t.outer[3] = tap(uv + float2(-2.0, 0.0) * texel);
    t.outer[4] = tap(uv + float2(2.0, 0.0) * texel);
    t.outer[5] = tap(uv + float2(-2.0, 2.0) * texel);
    t.outer[6] = tap(uv + float2(0.0, 2.0) * texel);
    t.outer[7] = tap(uv + float2(2.0, 2.0) * texel);
    return t;
}

// Four taps' mean, each weighted by 1 / (1 + its luma) when karis is set, so one very bright texel can't flicker.
float3 group(float3 a, float3 b, float3 c, float3 d, bool karis)
{
    if (!karis) {
        return (a + b + c + d) * 0.25;
    }
    float wa = 1.0 / (1.0 + luma(a));
    float wb = 1.0 / (1.0 + luma(b));
    float wc = 1.0 / (1.0 + luma(c));
    float wd = 1.0 / (1.0 + luma(d));
    return (a * wa + b * wb + c * wc + d * wd) / (wa + wb + wc + wd);
}

float3 downsample(float2 uv, bool karis)
{
    Taps t = taps(uv);
    float3 o[8] = t.outer;
    float3 inner = group(t.inner[0], t.inner[1], t.inner[2], t.inner[3], karis);
    float3 corners = group(o[0], o[1], o[3], t.centre, karis) + group(o[1], o[2], t.centre, o[4], karis)
        + group(o[3], t.centre, o[5], o[6], karis) + group(t.centre, o[4], o[6], o[7], karis);
    // DownsampleColor is white.
    return inner * 0.5 + corners * 0.125;
}

// PS_DownSampleBloomFilterKaris: the bright pass into the first level.
float4 fs_bloom_downsample_karis(BloomVarying inputData) : SV_Target0
{
    return float4(downsample(inputData.uv, true), 0.0);
}

// The whole frame into the first level: the same filter, on the scene's own light. What isn't a number is dropped, so one
// pixel can't spread over the frame.
float4 fs_bloom_whole(BloomVarying inputData) : SV_Target0
{
    float3 colour = downsample(inputData.uv, true);
    bool3 finite = (colour == colour) & (abs(colour) < (float3)3.0e38);
    return float4(select(finite, min(colour, (float3)65000.0), (float3)0.0), 0.0);
}

// PS_DownSampleBloomFilter: the steps after it.
float4 fs_bloom_downsample(BloomVarying inputData) : SV_Target0
{
    return float4(downsample(inputData.uv, false), 0.0);
}

// PS_UpSampleBloomFilterBlend: a 3x3 tent of the level below, a source texel apart, blended over this level by
// UpsampleWeight (a half).
float4 fs_bloom_upsample(BloomVarying inputData) : SV_Target0
{
    float2 texel = source_texel();
    float3 sum = tap(inputData.uv) * 0.25;
    sum += (tap(inputData.uv + float2(0.0, -1.0) * texel) + tap(inputData.uv + float2(-1.0, 0.0) * texel)
        + tap(inputData.uv + float2(1.0, 0.0) * texel) + tap(inputData.uv + float2(0.0, 1.0) * texel)) * 0.125;
    sum += (tap(inputData.uv + float2(-1.0, -1.0) * texel) + tap(inputData.uv + float2(1.0, -1.0) * texel)
        + tap(inputData.uv + float2(-1.0, 1.0) * texel) + tap(inputData.uv + float2(1.0, 1.0) * texel)) * 0.0625;
    return float4(sum, 0.5);
}
