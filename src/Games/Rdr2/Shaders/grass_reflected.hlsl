// Red Dead Redemption 2's grass (Rdr2/grass.hlsl) into the model viewer's reflection map, as Rdr2/surface.hlsl's vs_rdr2_paraboloid.
// Put after Rdr2/grass.hlsl.

struct Rdr2ReflectionView {
    float4 eye;
    float4 side;
};

ConstantBuffer<Rdr2ReflectionView> reflection_view : register(b0, space4);

MaterialVertexOutput vs_rdr2_grass_paraboloid(Rdr2Vertex vertex)
{
    MaterialVertexOutput output = grass_vertex(vertex);
    float3 offset = output.relative_position - reflection_view.eye.xyz;
    float distance = max(length(offset), 1e-5);
    float3 d = offset / distance;
    float side = reflection_view.side.x;
    float z = d.z * side;
    float2 p = d.xy / max(1.0 + z, 1e-3);
    output.position = float4(p.x * side, p.y, saturate(distance / reflection_view.eye.w), 1.0);
    output.hemisphere = z;
    return output;
}

float4 fs_rdr2_grass_reflected(MaterialVertexOutput input) : SV_Target0
{
    float4 colour = shade_grass(input, input.layers.x);
    if (input.hemisphere < 0.0) {
        discard;
    }
    return colour;
}
