// Red Dead Redemption 2's grading of its world's frame in Post/tonemap.hlsl (rdr2/tonemap, while its world is shown):
// its gradient filter before the exposure, as its PS_Composite has it, the HDR colour times a colour blended down the
// screen from the timecycle's top, middle and bottom bands (rdr2_gradient). It is graded after its tone map as
// PS_Composite grades it (Rdr2Grading.cs): the colour to the display's sRGB (the game's own transform, not GTA V's
// gamma); the scotopic shift, the colour's scotopic luminance (from its XYZ: Y (1.33 (1 + (Y + Z) / X) - 1.68)) times
// the timecycle's scotopic colour and intensity, mixed in by saturate(0.04 / (L + 0.04) scale + bias) for the scene's
// luminance L before its exposure; then its levels table and its weather's, each a 16 by 16 by 16 table read as the game
// reads it. Put after Post/tonemap.hlsl.

// Its constants (Rdr2Lighting.Grading.cs): the scotopic colour and its intensity; the scotopic weight's scale and bias;
// the gradient filter's top colour and one less twice the top-middle midpoint, its middle colour and where it sits, its
// bottom colour and one less twice the middle-bottom midpoint, and one over one less where the middle sits and one
// over where it sits (Rdr2Gradient).
struct Rdr2Grade {
    float4 scotopic;
    float4 scotopic_weight;
    float4 gradient_top;
    float4 gradient_middle;
    float4 gradient_bottom;
    float4 gradient_extra;
};
ConstantBuffer<Rdr2Grade> rdr2_grade : register(b4, space2);
Texture2D<float4> rdr2_levels : register(t5, space2);
Texture2D<float4> rdr2_weather : register(t6, space2);

// A colour through one of RDR2's tables: blue picks the two slices either side, red across and green down each.
float3 rdr2_table(Texture2D<float4> table, float3 colour)
{
    float3 c = saturate(colour);
    float slice = floor(c.b * 14.9999);
    float along = c.b * 15.0 - slice;
    float2 at = float2(slice * 0.0625 + c.r * 0.058594 + 0.001953, c.g * 0.9375 + 0.03125);
    float3 below = table.SampleLevel(bloom_sampler, at, 0.0).rgb;
    float3 above = table.SampleLevel(bloom_sampler, at + float2(0.0625, 0.0), 0.0).rgb;
    return lerp(below, above, along);
}

// RDR2's gradient filter at a height down the screen (0 at its top, 1 at its bottom), as PS_Composite works it out: the
// top colour blended into the middle's from the top-middle midpoint, the middle's into the bottom's from the
// middle-bottom midpoint, then those two blended by the height.
float3 rdr2_gradient(float y)
{
    Rdr2Grade g = rdr2_grade;
    float upper = saturate(saturate(y * g.gradient_extra.y) + g.gradient_top.w);
    float lower = saturate(saturate(saturate(y - g.gradient_middle.w) * g.gradient_extra.x) - g.gradient_bottom.w);
    return lerp(lerp(g.gradient_top.rgb, g.gradient_middle.rgb, upper), lerp(g.gradient_middle.rgb, g.gradient_bottom.rgb, lower), y);
}

// RDR2's display colour for a tone-mapped one, at the scene's luminance before its exposure, as the window takes it.
float3 rdr2_display(float3 mapped, float luminance)
{
    float3 display = linear_to_srgb(saturate(mapped));
    float x = max(dot(display, float3(0.5149, 0.3244, 0.1607)), 0.01);
    float y = max(dot(display, float3(0.2654, 0.6704, 0.0642)), 0.0);
    float z = max(dot(display, float3(0.0248, 0.1248, 0.8504)), 0.0);
    float scotopic = y * (1.33 * (1.0 + (y + z) / x) - 1.68);
    float3 night = saturate(scotopic * rdr2_grade.scotopic.rgb * rdr2_grade.scotopic.w);
    float weight = saturate(0.04 / (luminance + 0.04) * rdr2_grade.scotopic_weight.x + rdr2_grade.scotopic_weight.y);
    display = lerp(display, night, weight);
    display = rdr2_table(rdr2_levels, display);
    display = rdr2_table(rdr2_weather, display);
    return srgb_to_linear(display);
}

// The gradient filter, at a height down the screen.
float3 grade_filter(float y)
{
    return rdr2_gradient(y);
}

// The display colour for a tone-mapped one, from the scene's HDR colour.
float3 grade(float3 mapped, float3 hdr)
{
    return rdr2_display(mapped, dot(hdr, float3(0.3, 0.59, 0.11)));
}
