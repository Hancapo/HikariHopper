// A cloud: a mesh of cards lit as a round body, bright where the sun is behind it.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float4 texel = colour_map0.Sample(material_sampler, input.uv.xy);
    if (witness_card_alpha(input, texel.a) < 0.4) { discard; }
    float3 to_camera = normalize(scene.eye.xyz - scene.origin.xyz - input.relative);
    float3 sun = witness_sun();
    float facing = dot(normalize(input.normal), sun);
    float through = saturate((dot(to_camera, sun) + 0.9) * -10.0) * saturate(1.75 - abs(facing));
    through *= through;
    float amount = 0.78 * (through * through + saturate((facing + material.foliage.x) / (1.0 + material.foliage.x)));
    float4 tint = witness_colour(witness_placement(input.placement));
    float3 light = witness.sun.rgb * amount + tint.w + float3(2.496, 4.68, 6.24);
    return float4(texel.rgb * tint.rgb * light, 1.0);
}
