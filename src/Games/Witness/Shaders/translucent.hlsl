float4 witness_shade(WitnessVaryings input, bool front)
{
    float4 texel = colour_map0.Sample(material_sampler, input.uv.xy);
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, input.uv.xy));
    WitnessPixel pixel = witness_pixel(input, normal, 1.0);
    return float4(witness_lit(input, pixel, texel), saturate(1.0 - material.foliage.x) * texel.a);
}
