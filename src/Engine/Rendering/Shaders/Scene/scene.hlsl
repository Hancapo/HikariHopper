// What every viewport shader shares: the scene's uniforms and the sRGB helpers.
//
// Meshes are drawn relative to `origin`, the middle of what is framed, so content placed far out in the world stays
// precise; the backdrop works in world space. Depth is infinite reversed Z: one at the near plane, zero at infinity.

struct Scene {
    // From origin-relative positions to clip space.
    float4x4 view_projection;
    // The camera, in world space; and the frame's number for what changes over the frames for the temporal anti-aliasing
    // to blend, from 1, 0 without it.
    float4 eye;
    float4 forward;
    float4 right;
    float4 up;
    // Aspect ratio, tan(fov / 2), ground height, minor grid spacing.
    float4 projection;
    // The backdrop's colours, linear; alpha is how strongly each line shows.
    float4 zenith;
    float4 horizon;
    float4 void_colour;
    float4 grid_minor;
    float4 grid_major;
    float4 axis_x;
    float4 axis_y;
    // The world position meshes are drawn relative to.
    float4 origin;
    // The viewport's width and height in pixels.
    float4 viewport;
    // The wind over the ground, in metres a second, and the way it blows; how far its gusts have rolled, each its turn, and
    // the seconds plants sway by (World/wind.hlsl).
    float4 wind;
    float4 wind_waves;
};

ConstantBuffer<Scene> scene : register(b0, space1);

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

// A linear colour for an 8-bit sRGB target, dithered in display space so gradients don't band. The viewport's frame is
// half-float and dithered once, as it goes to the window (Post/present.hlsl), so its own passes don't need it.
float3 dither(float3 colour, float2 pixel)
{
    float noise = (interleaved_gradient_noise(pixel) - 0.5) / 255.0;
    return srgb_to_linear(clamp(linear_to_srgb(colour) + noise, (float3)0.0, (float3)1.0));
}
