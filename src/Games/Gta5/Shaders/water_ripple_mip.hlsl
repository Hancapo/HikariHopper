// A mip of GTA V's water ripples' bump (Gta5/water_ripples.hlsl) from the one above: each texel the average of the four
// it covers.

Texture2D<float4> ripple_above : register(t0, space1);

float4 vs_water_ripple_mip(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

float4 fs_water_ripple_mip(float4 position : SV_Position) : SV_Target0
{
    int2 texel = (int2)position.xy * 2;
    return (ripple_above.Load(int3(texel, 0)) + ripple_above.Load(int3(texel + int2(1, 0), 0))
        + ripple_above.Load(int3(texel + int2(0, 1), 0)) + ripple_above.Load(int3(texel + int2(1, 1), 0))) * 0.25;
}
