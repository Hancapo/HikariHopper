// Plants, and the grass that's drawn a blade at a time.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let texel = textureSample(colour_map0, material_sampler, input.uv.xy);
    if (witness_is_blade(input)) {
        return witness_blade_shade(input, texel);
    }
    if (witness_card_alpha(input, texel.a) < 0.4) { discard; }
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, input.uv.xy));
    let pixel = witness_pixel(input, normal, 1.0);
    let wrap = material.foliage.x;
    let facing = saturate((dot(pixel.normal, witness_sun()) + wrap) / (1.0 + wrap));
    // Its shadow is read further along towards the sun, so its own leaves don't cast onto it.
    let sun = witness_plant_sun(input, pixel) * facing * facing * 0.78 / (1.0 + wrap);
    let baked = pixel.baked * witness_probe_ratio(pixel, witness_probe_fade(input.relative)) * 0.78;
    return vec4f(saturate(texel.rgb * pixel.tint.rgb) * (sun * (0.5 + 0.5 * pixel.baked) + baked + pixel.tint.w), 1.0);
}

fn witness_plant_sun(input: WitnessVaryings, pixel: WitnessPixel) -> vec3f {
    return witness_sunlight(input.relative + witness_sun() * material.foliage.y, witness_sun());
}
