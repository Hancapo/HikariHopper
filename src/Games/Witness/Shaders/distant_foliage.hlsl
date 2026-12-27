float4 witness_shade(WitnessVaryings input, bool front)
{
    if (colour_map0.Sample(material_sampler, input.uv.xy).r < 0.4) { discard; }
    float3 light = input.colour.rgb * (0.2 + 0.8 * input.colour.a);
    return float4(light * light * 16.0, 1.0);
}
