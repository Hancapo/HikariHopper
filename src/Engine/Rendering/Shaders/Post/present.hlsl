// The frame to the window (ViewportRenderer.Antialiasing.cs), with CMAA2's anti-aliased pixels over it (Post/cmaa2.hlsl):
// both linear and at half-float precision, for the window's 8-bit sRGB view. This is where the frame is rounded to 8
// bits, once, so it is dithered here: everything blended into it (a model's glow over the sky, say) stays smooth.

float4 vs_present(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

Texture2D<float4> present_frame : register(t0, space1);
Texture2D<float4> present_blended : register(t1, space1);

// The panel the view is in has rounded corners, and the view, a window of its own, isn't cut by them: it draws what is
// behind the panel there itself.
struct PresentCorners {
    float3 behind;  // linear
    float radius;    // in pixels; 0 for square ones
    float2 size;    // the view's, in pixels
    float left;      // 1 where that side's corners are rounded
    float right;
};
ConstantBuffer<PresentCorners> present_corners : register(b2, space1);

// How much of a pixel is outside the rounded corners.
float outside_corners(float2 at)
{
    float r = present_corners.radius;
    float rounded = (at.x < present_corners.size.x * 0.5 ? present_corners.left : present_corners.right);
    float2 in_from_edge = min(at, present_corners.size - at);
    if (r <= 0.0 || rounded < 0.5 || in_from_edge.x >= r || in_from_edge.y >= r) {
        return 0.0;
    }
    return clamp(length((float2)r - in_from_edge) - r + 0.5, 0.0, 1.0);
}

float3 linear_to_srgb(float3 c)
{
    return select(c <= (float3)0.0031308, c * 12.92, 1.055 * pow(c, (float3)(1.0 / 2.4)) - 0.055);
}

float3 srgb_to_linear(float3 c)
{
    return select(c <= (float3)0.04045, c / 12.92, pow((c + 0.055) / 1.055, (float3)2.4));
}

// Jimenez's interleaved gradient noise: even, and invisible at one 8-bit step.
float interleaved_gradient_noise(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

// A linear colour for the 8-bit sRGB window, dithered by under one step in display space so gradients don't band.
float3 dither(float3 colour, float2 pixel)
{
    float noise = (interleaved_gradient_noise(pixel) - 0.5) / 255.0;
    return srgb_to_linear(clamp(linear_to_srgb(max(colour, (float3)0.0)) + noise, (float3)0.0, (float3)1.0));
}

float4 fs_present(float4 frag : SV_Position) : SV_Target0
{
    int2 pixel = (int2)frag.xy;
    float4 blended = present_blended.Load(int3(pixel, 0));
    float3 colour = (blended.a > 0.5 ? blended.rgb : present_frame.Load(int3(pixel, 0)).rgb);
    return float4(lerp(dither(colour, frag.xy), present_corners.behind, outside_corners(frag.xy)), 1.0);
}
