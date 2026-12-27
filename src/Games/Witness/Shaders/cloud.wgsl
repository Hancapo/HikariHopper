// A cloud: a mesh of cards lit as a round body, bright where the sun is behind it.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let texel = textureSample(colour_map0, material_sampler, input.uv.xy);
    if (witness_card_alpha(input, texel.a) < 0.4) { discard; }
    let to_camera = normalize(scene.eye.xyz - scene.origin.xyz - input.relative);
    let sun = witness_sun();
    let facing = dot(normalize(input.normal), sun);
    var through = saturate((dot(to_camera, sun) + 0.9) * -10.0) * saturate(1.75 - abs(facing));
    through *= through;
    let amount = 0.78 * (through * through + saturate((facing + material.foliage.x) / (1.0 + material.foliage.x)));
    let tint = witness_colour(witness_placement(input.placement));
    let light = witness.sun.rgb * amount + tint.w + vec3f(2.496, 4.68, 6.24);
    return vec4f(texel.rgb * tint.rgb * light, 1.0);
}
