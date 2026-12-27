// The coloured water the swamp's machines stand in: what's behind it bent by its bumps and lost into its colour.
float3 witness_vertex(float3 position, float4 colour, float3 middle)
{
    return position;
}

float4 witness_shade(WitnessVaryings input, bool front)
{
    float4 tint = witness_colour(witness_placement(input.placement));
    if (witness.sun.w < 0.5) {
        return float4(8.0 * tint.rgb, 0.5);
    }
    float shift = material.foliage.w * witness.wind.w;
    float2 bend = 0.0625 * normalize(witness_unpack_normal(normal_map0.Sample(material_sampler, 0.5 * input.uv.xy - shift))
        + witness_unpack_normal(normal_map0.Sample(material_sampler, 0.5 * input.uv.xy + float2(shift, 0.0)))).xy;
    float2 screen = witness_screen(input);
    float straight = witness_depth(screen) - input.position.w;
    float bent = witness_depth(screen + bend * saturate(8.0 * straight)) - input.position.w;
    float gap = clamp((bent > 0.0 ? bent : straight), 0.0, 12.0) * 0.1 * tint.w;
    float3 behind = water_background_at((int2)(saturate(screen + bend * saturate(8.0 * bent)) * water_viewport()));
    return float4(lerp(behind, 8.0 * tint.rgb, 1.0 - exp2(-0.765535 * gap * gap)), 1.0);
}
