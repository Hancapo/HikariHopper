// A plant swaying in the wind, by its vertices' red, at the same distance offset its middle.
float3 witness_vertex(float3 position, float4 colour, float3 middle)
{
    float phase = dot(middle.xy + scene.origin.xy, witness.wind.xy) + 0.096 * witness.wind.w;
    float sway = witness_wave(phase) * 4.0 - 1.0;
    float3 offset = position - middle;
    float reach = length(offset);
    float3 moved = offset - float3(sway * colour.r * witness.wind.xy, 0.0);
    if (reach <= 0.0 || witness.sun.w < 0.5) {
        return position;
    }
    return middle + normalize(moved) * reach;
}
