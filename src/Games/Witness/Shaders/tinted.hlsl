float4 witness_shade(WitnessVaryings input, bool front)
{
    float4 texel = colour_map0.Sample(material_sampler, input.uv.xy);
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, input.uv.xy));
    float4 albedo = float4(witness_tinted(texel.rgb, input.relative, material.mean0.rgb, material.tint.x), texel.a);
    return float4(witness_lit(input, witness_pixel(input, normal, 1.0), albedo), 1.0);
}
