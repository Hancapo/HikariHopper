// Puts back what stays still in a cascade where what moves was cast: a square round each caster that moved, of the depths
// of the cascade's map without them.

Texture2D<float> still_depth : register(t0, space1);

// A square from its corners in clip space.
float4 vs_shadow_still(uint corner : SV_VertexID, float4 square : LOC0) : SV_Position
{
    // Two triangles: the corners 0 1 2, 2 1 3.
    uint at = corner < 3u ? corner : corner == 3u ? 2u : corner == 4u ? 1u : 3u;
    return float4((at & 1u) != 0u ? square.z : square.x, (at & 2u) != 0u ? square.w : square.y, 0.0, 1.0);
}

float fs_shadow_still(float4 position : SV_Position) : SV_Depth
{
    return still_depth.Load(int3(int2(position.xy), 0));
}
