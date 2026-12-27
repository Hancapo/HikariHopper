// A cluster seen from afar: its light is in its vertices' colours.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float3 light = input.colour.rgb * (0.2 + 0.8 * input.colour.a);
    return float4(light * light * 16.0, 1.0);
}
