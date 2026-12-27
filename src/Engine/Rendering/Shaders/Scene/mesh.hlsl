// Collision and navmesh triangles: flat faces in their material's colour, lit so their shape reads, with their
// edges drawn faintly so the triangles themselves show (not where a polygon was split into triangles: its outline
// is drawn as lines instead). Every triangle has corners of its own, so a corner's place
// in its triangle (vertex_index % 3) gives the barycentric coordinates the edges are found with.
// Scene, the colour helpers and the dither come from Scene/scene.hlsl.

struct MeshInput {
    uint index : SV_VertexID;
    float3 position : LOC0;
    float3 normal : LOC1;
    // sRGB, as the material lists it; alpha is how strongly the triangle's own edges show.
    float4 colour : LOC2;
};

struct MeshOutput {
    float4 position : SV_Position;
    float3 normal : LOC0;
    float3 colour : LOC1;
    float3 barycentric : LOC2;
    float edges : LOC3;
};

MeshOutput vs_mesh(MeshInput input)
{
    float3 corners[3] = { float3(1.0, 0.0, 0.0), float3(0.0, 1.0, 0.0), float3(0.0, 0.0, 1.0) };
    MeshOutput output = (MeshOutput)0;
    output.position = mul(float4(input.position, 1.0), scene.view_projection);
    output.normal = input.normal;
    output.colour = srgb_to_linear(input.colour.rgb);
    output.barycentric = corners[input.index % 3u];
    output.edges = input.colour.a;
    return output;
}

// A sun high up and to one side, so slopes and walls read apart.
static const float3 SUN = float3(0.36, 0.24, 0.9);

float4 fs_mesh(MeshOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    // Collisions aren't wound consistently: either side of a face is lit as its front.
    float3 normal = (front ? input.normal : -input.normal);
    float sun = max(dot(normal, normalize(SUN)), 0.0);
    // A light from the camera keeps faces turned away from the sun from going flat.
    float head = max(dot(normal, -scene.forward.xyz), 0.0);
    float3 colour = input.colour * (0.22 + 0.5 * sun + 0.38 * head);

    // The triangle's edges, about a pixel wide whatever its size on screen.
    float3 width = fwidth(input.barycentric);
    float3 inside = smoothstep((float3)0.0, width * 1.2, input.barycentric);
    float edge = 1.0 - min(min(inside.x, inside.y), inside.z);
    colour = lerp(colour, colour * 0.45, edge * 0.7 * input.edges);

    return float4(colour, 1.0);
}

// A model's bones: flat faces lit so their facets read, none of them dark, with their edges a little lighter.
float4 fs_bone(MeshOutput input) : SV_Target0
{
    float sun = max(dot(input.normal, normalize(SUN)), 0.0);
    float head = max(dot(input.normal, -scene.forward.xyz), 0.0);
    float3 colour = input.colour * (0.3 + 0.45 * sun + 0.3 * head);
    float3 width = fwidth(input.barycentric);
    float3 inside = smoothstep((float3)0.0, width * 1.1, input.barycentric);
    float edge = 1.0 - min(min(inside.x, inside.y), inside.z);
    return float4(lerp(colour, input.colour, edge * 0.55), 1.0);
}

// The world's gizmo: its shapes in flat colours, unlit, as Blender draws its gizmos.
float4 fs_flat(MeshOutput input) : SV_Target0
{
    return float4(input.colour, 1.0);
}
