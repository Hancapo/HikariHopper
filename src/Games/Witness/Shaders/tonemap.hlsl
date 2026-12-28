// The Witness' grade for Post/tonemap.hlsl (witness/tonemap): its filmic curve on the brightest channel, which keeps the
// hue; its bloom over that; its colour table; and its vignette. Put after Post/tonemap.hlsl.

Texture3D<float4> witness_table : register(t4, space2);

float3 grade_filter(float y)
{
    return (float3)1.0;
}

float witness_curve(float t)
{
    return filmic((float3)t, light.filmic_bright0, light.filmic_bright1).x;
}

// The curve over an exposed colour, by its brightest channel.
float3 witness_curved(float3 exposed)
{
    float top = max(0.01, max(exposed.r, max(exposed.g, exposed.b)));
    return exposed * witness_curve(2.0 * top) / (witness_curve(light.filmic_bright1.z) * top);
}

// The engine's: the bloom, which the bright pass exposed, back to the scene's light, a quarter of it times the timecycle's
// intensity, added to the frame.
float4 grade_glow(float3 level, float exposure)
{
    return float4(level / exposure * 0.25 * light.bloom.y, 1.0);
}

// Every pixel at the frame's exposure.
float grade_stops(float2 uv, float stops)
{
    return stops;
}

float3 grade(float3 mapped, float3 hdr)
{
    float3 colour = witness_curved(min(hdr * exp2(frame_mean.Load<float>(1 * 4)), (float3)1024.0));
    // The game blooms the frame at a tenth of its exposure, and adds this much of it.
    colour += 0.743802 * witness_curved(min(grade_bloom * 0.1, (float3)1024.0));
    float3 size = (float3)(dimensions(witness_table));
    float3 at = pow(saturate(colour), (float3)(1.0 / 2.2)) * (size - 1.0) / size + 0.5 / size;
    colour = pow(witness_table.SampleLevel(bloom_sampler, at, 0.0).rgb, (float3)2.2);
    float2 corner = grade_uv * 2.0 - 1.0;
    colour *= 1.0 - 0.801653 * smoothstep(0.6, 2.0, dot(corner, corner));
    return to_target(pow(saturate(colour), (float3)(1.0 / 2.2)));
}
