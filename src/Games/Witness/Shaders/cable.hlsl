// A power cable, lit along itself while it carries power.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float4 albedo = colour_map0.Sample(material_sampler, input.uv.xy);
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, input.uv.xy));
    WitnessPixel pixel = witness_pixel(input, normal, 1.0);
    pixel.tint.w = 0.0;
    return float4(witness_lit(input, pixel, albedo), 1.0);
}
