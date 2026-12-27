// Red Dead Redemption 2's drawables in the viewer: its vertices into RedFury's material (Rdr2/material.hlsl), in the
// main view and into the reflection map, as Gta5/surface.hlsl draws GTA V's. Put after Scene/scene.hlsl, Scene/light.hlsl,
// Rdr2/light.hlsl, Rdr2/terrain_blending.hlsl, Rdr2/material.hlsl and Rdr2/vertex.hlsl.

// RedFury's vs_material: positions are relative to the scene's origin already.
MaterialVertexOutput vs_rdr2(Rdr2Vertex vertex)
{
    MaterialVertexOutput output = material_vertex(rdr2_input(vertex));
    output.relative_position = vertex.position;
    output.position = mul(float4(vertex.position, 1.0), scene.view_projection);
    return output;
}

// Into the reflection map, as Gta5/surface.hlsl's vs_surface_paraboloid: the hemisphere around the eye, the distance as depth.
struct Rdr2ReflectionView {
    float4 eye;
    float4 side;
};

ConstantBuffer<Rdr2ReflectionView> reflection_view : register(b0, space4);

MaterialVertexOutput vs_rdr2_paraboloid(Rdr2Vertex vertex)
{
    MaterialVertexOutput output = material_vertex(rdr2_input(vertex));
    output.relative_position = vertex.position;
    float3 offset = vertex.position - reflection_view.eye.xyz;
    float distance = max(length(offset), 1e-5);
    float3 d = offset / distance;
    float side = reflection_view.side.x;
    float z = d.z * side;
    float2 p = d.xy / max(1.0 + z, 1e-3);
    output.position = float4(p.x * side, p.y, saturate(distance / reflection_view.eye.w), 1.0);
    output.hemisphere = z;
    return output;
}

float4 fs_rdr2(MaterialVertexOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    use_local_lights(input.position.xy, input.relative_position);
    sub_sampled_view = true;
    return shade_material(input, front);
}

// The paraboloid mirrors the winding; what is behind the hemisphere is left out, after shading.
float4 fs_rdr2_reflected(MaterialVertexOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    float4 colour = shade_material(input, !front);
    if (input.hemisphere < 0.0) {
        discard;
    }
    return colour;
}
