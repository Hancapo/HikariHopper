// Red Dead Redemption 2's sub-sampled alpha, put together over a copy of the HDR target once the solid surfaces are drawn
// (Rdr2/cutout.hlsl says how they mark it): the game's postfx PS_SubSampleAlphaSinglePass, its blend as the game's.
// A pixel a cut-out kept on the checkerboard's keeping half with partial coverage holds that coverage in its alpha, over
// 2. It's blended with what's behind it, by its coverage; a pixel of the dropping half next to it, which shows what's
// behind the cut-out, with it by the same. The game pairs each pixel with the one to its right, whose colour it takes
// whole once its TAA has averaged the checkerboard; without a TAA, a cut-out a pixel wide (a fence's gaps, a twig) would
// keep the checkerboard where the pixel to the right isn't the cut-out's, so a pixel takes the one to its right as the
// game does when that one is the other half of the cut-out, and else the others around it that are: a dropped pixel the
// kept ones nearer than it, a kept pixel the dropped ones farther than it, by the depth.
// As the game blends them: their colours over their luminance mixed straight, their luminance, from a 0.0001 floor, as
// its logarithm. Over the backdrop of the model viewer (a pixel the HDR target covers only in part), mixed straight
// instead, colour and coverage. Every other pixel is left as it is.

Texture2D<float4> scene_copy : register(t0, space1);
Texture2D<float> scene_depth : register(t1, space1);

float4 vs_sub_sample_alpha(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

// The coverage a pixel's alpha marks, nought for none: the game's at least 0.001 where marked.
float marked_coverage(float4 stored)
{
    return (stored.a > 1.5 ? max(stored.a - 2.0, 0.001) : 0.0);
}

float luminance(float3 colour)
{
    return max(dot(colour, float3(0.3, 0.59, 0.11)), 0.0001);
}

// Reversed Z: a depth farther than another. What's in front of a cut-out never is; a neighbour of the same surface may be,
// by its slope, and blends with it as much as it's the same.
bool farther(float depth, float than)
{
    return depth < than;
}

float4 fs_sub_sample_alpha(float4 position : SV_Position) : SV_Target0
{
    int2 pixel = (int2)position.xy;
    int2 last = (int2)(dimensions(scene_copy)) - 1;
    float4 here = scene_copy.Load(int3(pixel, 0));
    float depth = scene_depth.Load(int3(pixel, 0));
    // The dropping half (Rdr2/cutout.hlsl's rdr2_sub_sample_half) shows what's behind the cut-out; the keeping half is it.
    bool dropping = frac(dot(position.xy, (float2)0.5)) < 0.5;
    // Right first, as the game pairs them.
    int2 around[4] = { int2(1, 0), int2(-1, 0), int2(0, 1), int2(0, -1) };
    float4 behind = here;
    float4 front = here;
    float coverage = marked_coverage(here);
    if (dropping) {
        // The kept pixels around, nearer than this one, the pixel to the right alone where it is one.
        float4 sum = (float4)0.0;
        float count = 0.0;
        for (int i = 0; i < 4; i++) {
            int2 at = pixel + around[i];
            if (any(at < (int2)0) || any(at > last)) {
                continue;
            }
            float4 other = scene_copy.Load(int3(at, 0));
            float other_coverage = marked_coverage(other);
            if (other_coverage > 0.0 && farther(depth, scene_depth.Load(int3(at, 0)))) {
                sum += float4(other.rgb, other_coverage);
                count += 1.0;
                if (i == 0) {
                    break;
                }
            }
        }
        if (count == 0.0) {
            discard;
        }
        front = float4(sum.rgb / count, 1.0);
        coverage = sum.a / count;
    } else {
        if (coverage <= 0.0) {
            discard;
        }
        // The dropped pixels around, farther than this one, the pixel to the right alone where it is one.
        float4 sum = (float4)0.0;
        float count = 0.0;
        for (int i = 0; i < 4; i++) {
            int2 at = pixel + around[i];
            if (any(at < (int2)0) || any(at > last)) {
                continue;
            }
            if (farther(scene_depth.Load(int3(at, 0)), depth)) {
                sum += scene_copy.Load(int3(at, 0));
                count += 1.0;
                if (i == 0) {
                    break;
                }
            }
        }
        // Nothing behind it seen around: as it is, its coverage whole.
        if (count == 0.0) {
            return float4(here.rgb, 1.0);
        }
        behind = sum / count;
    }
    // The front's alpha is the mark, its coverage whole; what's behind it is never marked.
    if (behind.a < 1.0) {
        return float4(lerp(behind.rgb, front.rgb, coverage), lerp(behind.a, 1.0, coverage));
    }
    float behind_luminance = luminance(behind.rgb);
    float front_luminance = luminance(front.rgb);
    float3 chroma = lerp(behind.rgb / behind_luminance, front.rgb / front_luminance, coverage);
    float mixed = exp(lerp(log(0.4 * behind_luminance), log(0.4 * front_luminance), coverage)) * 2.5;
    return float4(chroma * mixed, 1.0);
}
