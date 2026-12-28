// Red Dead Redemption 2's cut-outs, as the game draws them on PC without MSAA: with sub-sampled alpha, its
// _SubSampleAlpha pixel programs (standard's PS_DeferredTextured_SubSampleAlphaClip, the trees'
// PS_PropFoliageDeferredSubSampleAlpha), in the form they take with the game's TAA off (the model viewer's, or without anti-aliasing):
//   - on half the pixels, a checkerboard, a pixel the surface only partly covers is dropped; on the other half it is kept,
//     and marks the frame with its coverage, which Rdr2/subsample_alpha.hlsl's pass (the game's PS_SubSampleAlphaSinglePass)
//     then blends with the pixel to its right, behind it, by that coverage;
//   - the standard programs' coverage is the alpha, and a pixel is dropped on both halves at or under a 255th; the trees'
//     ramps from nought at an alpha of 0.1 to whole at 0.75, their pixels dropped on both halves at or under 0.1.
// With it on (a world's, ViewportRenderer.TemporalAntialiasing.cs), the same programs drop a pixel where its coverage is under a
// threshold that changes each frame (rdr2_dither_drops), so over the frames the TAA blends it's drawn as often as it's
// covered: soft edges, and leaves seen through one another, at the frame's whole resolution.
// Grass keeps its own alpha test, as the game's grass_batch programs do (they have no sub-sampled alpha), and so do
// what's drawn into the reflection map, as the game's ReflectionGBufferAlphaClip programs. The cascades cut a surface
// out where twice its alpha (the trees') or its alpha (the others') is under 90/255, as the game's
// PS_CascadeShadows_texture. Rdr2Material sets the flags. Put before what reads it.

// Rdr2/material.hlsl's flags.w: drawn with sub-sampled alpha, and with the trees' programs.
static const uint RDR2_SUB_SAMPLED = 256u;
static const uint RDR2_TREE_CUTOUT = 512u;

// And the ground's litter (standard_cutout_hbb), cut out by its texture's alpha and its vertices' together.
static const uint RDR2_VERTEX_CUTOUT = 4096u;

// A surface's alpha, from its texture's and its vertices' where its program reads them. The litter shows where the two add
// up to one, as its programs have it, so it thins out to its best covered bits; its edge is as wide here as a texture's.
float rdr2_vertex_alpha(float alpha, float vertex_alpha, uint flags)
{
    if ((flags & RDR2_VERTEX_CUTOUT) != 0u) {
        return (alpha > 0.0 ? saturate((alpha + vertex_alpha - 1.0) * 4.0 + 0.5) : 0.0);
    }
    return (((flags >> 3u) & 3u) == 2u ? alpha * vertex_alpha : alpha);
}

bool rdr2_sub_sampled(uint flags)
{
    return (flags & RDR2_SUB_SAMPLED) != 0u;
}

// How much of a pixel the surface covers, from its alpha.
float rdr2_cutout_coverage(float alpha, uint flags)
{
    if ((flags & RDR2_TREE_CUTOUT) != 0u) {
        return saturate((alpha - 0.1) * 1.538462 + 1.0 / 255.0);
    }
    return alpha;
}

// The checkerboard's dropping half: where x + y is odd, as the game's frac((x + y) / 2) < 0.5 of a pixel's centre.
bool rdr2_sub_sample_half(float2 pixel)
{
    return frac(dot(pixel, (float2)0.5)) < 0.5;
}

// Whether the sub-sampled surface leaves a pixel out.
bool rdr2_sub_sample_drops(float2 pixel, float alpha, uint flags)
{
    if ((flags & RDR2_TREE_CUTOUT) != 0u) {
        return (rdr2_sub_sample_half(pixel) && alpha < 0.75) || alpha <= 0.1;
    }
    return (rdr2_sub_sample_half(pixel) && alpha < 1.0) || alpha <= 1.0 / 255.0;
}

// What a pixel the surface keeps writes as its alpha: its coverage, over 2 where it's partial, for the blend after (the
// frame's alpha is otherwise its coverage of the backdrop, nought to one); whole, one.
float rdr2_sub_sample_mark(float coverage)
{
    return (coverage < 1.0 ? 2.0 + coverage : 1.0);
}

// Whether a surface covering this much of a pixel is left out of it this frame, anti-aliased over time: the game's nine
// thresholds, 0.1 to 0.9, over every 3x3 pixels, each pixel's the next one's each frame. Moved by the texture's u, a tenth
// of it at a time, so cards behind one another don't leave out the same pixels.
bool rdr2_dither_drops(float2 pixel, float u, float coverage, uint frame)
{
    int2 cell = (int2)floor(pixel + trunc(u * 10.0));
    cell = ((cell % 3) + 3) % 3;
    uint step = ((uint)(cell.x + cell.y * 3) + frame) % 9u;
    float threshold = (step == 0u ? 0.9 : float((0x18476352u >> (step * 4u - 4u)) & 15u) * 0.1);
    return coverage < threshold;
}

// Whether a cut-out casts into the cascades where its alpha is this.
bool rdr2_cutout_casts(float alpha, uint flags, float cutoff)
{
    if ((flags & RDR2_TREE_CUTOUT) != 0u) {
        return 2.0 * alpha - 90.0 / 255.0 >= 0.0;
    }
    if (rdr2_sub_sampled(flags)) {
        return alpha - 90.0 / 255.0 >= 0.0;
    }
    return alpha >= cutoff;
}

// Whether a cut-out is picked where its alpha is this: where it covers at least half the pixel, as drawn.
bool rdr2_cutout_picks(float alpha, uint flags, float cutoff)
{
    if (rdr2_sub_sampled(flags)) {
        return rdr2_cutout_coverage(alpha, flags) >= 0.5;
    }
    return alpha >= cutoff;
}
