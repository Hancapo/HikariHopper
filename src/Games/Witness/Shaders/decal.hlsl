float4 witness_shade(WitnessVaryings input, bool front)
{
    float2 uv = input.uv.xy + float2(0.0, material.specular.w * witness.wind.w);
    float mask = blend_map0.Sample(material_sampler, uv).r;
    float alpha = saturate((mask + input.colour.r - 1.0) / max(0.001, material.blend.x) + input.colour.r);
    float4 texel = colour_map0.Sample(material_sampler, uv);
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, uv));
    float4 albedo = float4(witness_tinted(texel.rgb, input.relative, material.mean0.rgb, material.tint.x), texel.a);
    return float4(witness_lit(input, witness_pixel(input, normal, 1.0), albedo), alpha);
}
