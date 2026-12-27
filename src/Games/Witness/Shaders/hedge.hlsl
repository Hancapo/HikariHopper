// A hedge, or moss: layers of itself stacked along its normals (WitnessScene). The vertices' red says where it grows; their
// alpha, how far under the top it grows there each layer is, a half for level with it; and their green which layer that is,
// darker the lower it is.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float4 texel = colour_map0.Sample(material_sampler, input.uv.xy);
    float under = 2.0 * input.colour.a - 1.0;
    // Whole well under its top, and leaf by leaf towards it.
    if (under < 0.985 && texel.a + under < 1.0) { discard; }
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, input.uv.xy));
    WitnessPixel pixel = witness_pixel(input, normal, 1.0);
    float3 sun = witness_sunlight(input.relative, pixel.ground) * saturate(dot(pixel.normal, witness_sun())) * 0.78;
    float3 baked = pixel.baked * witness_probe_ratio(pixel, witness_probe_fade(input.relative)) * 0.39 * (1.0 + saturate(dot(pixel.normal, pixel.ground)));
    return float4(texel.rgb * pixel.tint.rgb * (0.5 + 0.6 * input.colour.g) * (sun + baked + pixel.tint.w), 1.0);
}
