// Red Dead Redemption 2's vertices as the viewer stores them, into RedFury's material input: what Rdr2/surface.hlsl (a model)
// and Rdr2/world.hlsl (the world's placements) share. Put after Rdr2/material.hlsl.

// The viewer's surface vertex (SurfaceVertex): colour0 holds the colour RedFury's program reads (COLOR1 for the terrain
// programs that take it), colour1's red the tint palette's coordinate and the rest two layers' COLOR1 (or how far parallax goes), and river water's COLOR1 rides in uv1 and uv2.
struct Rdr2Vertex {
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float2 uv1 : LOC4;
    float4 colour0 : LOC5;
    float4 colour1 : LOC6;
    float2 uv2 : LOC7;
};

MaterialVertexInput rdr2_input(Rdr2Vertex vertex)
{
    MaterialVertexInput input = (MaterialVertexInput)0;
    input.position = vertex.position;
    input.normal = vertex.normal;
    input.tangent = vertex.tangent;
    input.uv = vertex.uv0;
    input.uv1 = vertex.uv1;
    input.uv2 = vertex.uv2;
    input.colour = vertex.colour0;
    input.tint_palette_coordinate = vertex.colour1.r;
    input.layers = vertex.colour1.gba;
    return input;
}
