float3 witness_plant_sun(WitnessVaryings input, WitnessPixel pixel);

// Plants, and the grass that's drawn a blade at a time.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float4 texel = colour_map0.Sample(material_sampler, input.uv.xy);
    if (witness_is_blade(input)) {
        return witness_blade_shade(input, texel);
    }
    if (witness_card_alpha(input, texel.a) < 0.4) { discard; }
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, input.uv.xy));
    WitnessPixel pixel = witness_pixel(input, normal, 1.0);
    float wrap = material.foliage.x;
    float facing = saturate((dot(pixel.normal, witness_sun()) + wrap) / (1.0 + wrap));
    // Its shadow is read further along towards the sun, so its own leaves don't cast onto it.
    float3 sun = witness_plant_sun(input, pixel) * facing * facing * 0.78 / (1.0 + wrap);
    float3 baked = pixel.baked * witness_probe_ratio(pixel, witness_probe_fade(input.relative)) * 0.78;
    return float4(saturate(texel.rgb * pixel.tint.rgb) * (sun * (0.5 + 0.5 * pixel.baked) + baked + pixel.tint.w), 1.0);
}

float3 witness_plant_sun(WitnessVaryings input, WitnessPixel pixel)
{
    return witness_sunlight(input.relative + witness_sun() * material.foliage.y, witness_sun());
}
