// The foam laid over the sea by the shore's own decals, as white as the shore's: the blend map says where.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float mask = blend_map0.Sample(material_sampler, input.uv.xy + float2(0.0, material.specular.w * witness.wind.w)).r * input.colour.r;
    float3 baked = (material.flags.x > 0.5 ? witness_baked(witness_placement(input.placement), input.uv.zw) : witness.default_light.rgb);
    float3 sun = witness_sunlight(input.relative, float3(0.0, 0.0, 1.0)) * saturate(witness_sun().z);
    return float4(0.2 * (baked + 0.7 * sun), smoothstep(0.085, 0.1, mask * 0.5));
}
