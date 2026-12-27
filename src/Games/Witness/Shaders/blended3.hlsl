// Three layers, each as strong as its vertex colour times its blend map; each can take the island's colours.
float4 witness_shade(WitnessVaryings input, bool front)
{
    float2 uv = input.uv.xy;
    float sharp = 1.0 / max(0.001, material.blend.x);
    float3 weights = input.colour.rgb * float3(blend_map0.Sample(material_sampler, uv).r, blend_map1.Sample(material_sampler, uv).r,
        blend_map2.Sample(material_sampler, uv).r);
    float second = saturate((weights.y - weights.x) / max(weights.x + weights.y, 1e-5) * sharp + 0.5);
    float top = max(weights.x, weights.y);
    float third = saturate((weights.z - top) / max(top + weights.z, 1e-5) * sharp + 0.5);
    float3 share = float3((1.0 - third) * (1.0 - second), (1.0 - third) * second, third);
    float4 texel0 = colour_map0.Sample(material_sampler, uv);
    float4 texel1 = colour_map1.Sample(material_sampler, uv);
    float4 texel2 = colour_map2.Sample(material_sampler, uv);
    float3 colour = witness_tinted(texel0.rgb, input.relative, material.mean0.rgb, material.tint.x) * share.x
        + witness_tinted(texel1.rgb, input.relative, material.mean1.rgb, material.tint.y) * share.y
        + witness_tinted(texel2.rgb, input.relative, material.mean2.rgb, material.tint.z) * share.z;
    float3 normal = witness_unpack_normal(normal_map0.Sample(material_sampler, uv)) * share.x
        + witness_unpack_normal(normal_map1.Sample(material_sampler, uv)) * share.y
        + witness_unpack_normal(normal_map2.Sample(material_sampler, uv)) * share.z;
    float shine = dot(float3(texel0.a, texel1.a, texel2.a), share);
    return float4(witness_lit(input, witness_pixel(input, normal, 1.0), float4(colour, shine)), 1.0);
}
