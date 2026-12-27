// A grate, a net, a fence: a solid surface cut out by its blend map and its vertices' alpha.
float4 witness_shade(WitnessVaryings input, bool front)
{
    if (saturate(blend_map0.Sample(material_sampler, input.uv.xy).r + 2.0 * input.colour.a - 1.0) < 0.5) { discard; }
    float4 albedo = colour_map0.Sample(material_sampler, input.uv.xy);
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, input.uv.xy));
    return float4(witness_lit(input, witness_pixel(input, normal, 1.0), albedo), 1.0);
}
