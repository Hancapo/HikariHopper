// The geometries picked in the viewer, outlined over the frame as a 3D tool outlines its selection: first their shape
// is drawn into a mask, all of it, seen through whatever is in front; then, across the frame, a pixel just outside the
// mask takes the outline's colour, and the inside is left as it is drawn.
// Scene, the colour helpers and the dither come from Scene/scene.hlsl.

// The app's accent (Theme.Accent, #5E8BD0), in sRGB.
static const float3 OUTLINE = float3(0.369, 0.545, 0.816);
// How far out from the shape the outline reaches, in pixels.
static const int REACH = 2;

float4 vs_mask(float3 position : LOC0) : SV_Position
{
    return mul(float4(position, 1.0), scene.view_projection);
}

float4 fs_mask() : SV_Target0
{
    return float4(1.0, 0.0, 0.0, 1.0);
}

Texture2D<float4> mask : register(t0, space2);

// One triangle over the whole frame.
float4 vs_outline(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

float4 fs_outline(float4 position : SV_Position) : SV_Target0
{
    int2 size = (int2)(dimensions(mask));
    int2 pixel = (int2)position.xy;
    float3 colour = srgb_to_linear(OUTLINE);
    // Inside the shape: nothing over it, so the picked geometry shows as it is drawn.
    if (mask.Load(int3(pixel, 0)).r > 0.5) {
        discard;
    }
    for (int dy = -REACH; dy <= REACH; dy++) {
        for (int dx = -REACH; dx <= REACH; dx++) {
            if (dx * dx + dy * dy > REACH * REACH + 1) {
                continue;
            }
            int2 near = clamp(pixel + int2(dx, dy), (int2)0, size - 1);
            if (mask.Load(int3(near, 0)).r > 0.5) {
                return float4(dither(colour, position.xy), 1.0);
            }
        }
    }
    discard;
    return (float4)0.0;
}
