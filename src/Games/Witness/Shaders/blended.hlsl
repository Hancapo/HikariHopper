// Two layers, the second where the vertices' alpha passes the blend map.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float2 uv = input.uv.xy;
    float blend = saturate((input.colour.a - blend_map0.Sample(material_sampler, uv).r) / max(0.001, material.blend.x) + 0.5);
    float4 albedo = lerp(colour_map0.Sample(material_sampler, uv), colour_map1.Sample(material_sampler, uv), blend);
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, uv));
    return float4(witness_lit(input, witness_pixel(input, normal, 1.0), albedo), 1.0);
}
