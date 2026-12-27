// Leaves, lit through from behind.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float4 texel = colour_map0.Sample(material_sampler, input.uv.xy);
    if (witness_is_blade(input)) {
        return witness_blade_shade(input, texel);
    }
    if (witness_card_alpha(input, texel.a) < 0.4) { discard; }
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, input.uv.xy));
    WitnessPixel pixel = witness_pixel(input, normal, (front ? 1.0 : -1.0));
    float facing = dot(pixel.normal, witness_sun());
    float through = (facing < 0.0 ? 0.5 * (0.4 - 0.6 * facing) : 0.2 + 0.8 * facing);
    // Leaves shadow each other however they face.
    float3 sun = witness_sunlight(input.relative, witness_sun()) * through * 0.451306;
    float3 baked = pixel.baked * witness_probe_ratio(pixel, witness_probe_fade(input.relative)) * 0.39 * (1.0 + saturate(dot(pixel.normal, pixel.ground)));
    return float4(texel.rgb * pixel.tint.rgb * (sun + baked), 1.0);
}
