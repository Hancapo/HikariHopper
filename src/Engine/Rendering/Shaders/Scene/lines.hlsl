// Lines over the meshes (a navmesh's outlines, its climbs and drops, portals and cover points), each segment drawn
// as a quad its width in pixels at any distance: WebGPU's own lines are one pixel wide. One instance per segment;
// its six corners are two triangles across the segment's two ends.
// Scene, the colour helpers and the dither come from Scene/scene.hlsl.

struct Segment {
    uint index : SV_VertexID;
    float3 a : LOC0;
    float3 b : LOC1;
    // sRGB.
    float4 colour : LOC2;
    // In pixels.
    float width : LOC3;
};

struct LineOutput {
    float4 position : SV_Position;
    float3 colour : LOC0;
};

// Nearer than this, in view distance, an end is behind the camera.
static const float NEAR = 1e-4;

LineOutput vs_line(Segment input)
{
    float4 a = mul(float4(input.a, 1.0), scene.view_projection);
    float4 b = mul(float4(input.b, 1.0), scene.view_projection);
    LineOutput output = (LineOutput)0;
    output.colour = srgb_to_linear(input.colour.rgb);
    if (a.w < NEAR && b.w < NEAR) {
        // Wholly behind the camera: nothing to draw.
        output.position = float4(2.0, 2.0, 0.0, 1.0);
        return output;
    }
    // A segment through the camera is cut where it passes it.
    if (a.w < NEAR) {
        a = lerp(a, b, (NEAR - a.w) / (b.w - a.w));
    } else if (b.w < NEAR) {
        b = lerp(b, a, (NEAR - b.w) / (a.w - b.w));
    }

    float2 half_size = scene.viewport.xy * 0.5;
    float2 along = b.xy / b.w * half_size - a.xy / a.w * half_size;
    float2 direction = (dot(along, along) < 1e-8 ? float2(1.0, 0.0) : normalize(along));
    float2 across = float2(-direction.y, direction.x);

    float ends[6] = { 0.0, 1.0, 0.0, 0.0, 1.0, 1.0 };
    float sides[6] = { -1.0, -1.0, 1.0, 1.0, -1.0, 1.0 };
    float4 clip = (ends[input.index] > 0.5 ? b : a);
    // Half the width either side, in pixels, back into clip space at this end's depth.
    float2 offset = across * sides[input.index] * input.width * 0.5 / half_size * clip.w;
    output.position = float4(clip.xy + offset, clip.z, clip.w);
    return output;
}

float4 fs_line(LineOutput input) : SV_Target0
{
    return float4(input.colour, 1.0);
}
