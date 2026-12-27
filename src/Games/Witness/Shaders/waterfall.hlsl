// Falling water: the scene behind it bent by its bumps and lost into the island's water, foam where its blend map and its
// vertices say, and the sun on it.
float3 witness_vertex(float3 position, float4 colour, float3 middle)
{
    return position;
}

float4 witness_shade(WitnessVaryings input, bool front)
{
    float2 uv = input.uv.xy + float2(0.0, material.specular.w * witness.wind.w);
    float4 texel = colour_map0.Sample(material_sampler, uv);
    float3 bumps = witness_unpack_normal(normal_map0.Sample(material_sampler, uv));
    WitnessPixel pixel = witness_pixel(input, bumps, 1.0);
    float v = input.colour.a;
    float foam = saturate(v + (blend_map0.Sample(material_sampler, uv).r + v - 1.0) / max(0.001, material.blend.x));
    if (witness.sun.w < 0.5) {
        return float4(texel.rgb * pixel.baked, 0.3 + 0.7 * foam);
    }
    float3 sun = witness_sun();
    float depth = input.position.w;
    float2 screen = witness_screen(input);
    float straight = witness_depth(screen) - depth;
    float edge = saturate(8.0 * straight);
    float2 push = bumps.xy * v * material.blend.w;
    float bent = witness_depth(screen + push * edge) - depth;
    float gap = (bent > 0.0 ? bent : straight);
    float3 behind = water_background_at((int2)(saturate(screen + push * saturate(8.0 * bent)) * water_viewport())) * lerp((float3)1.0, material.colour.rgb, edge);
    float4 map = witness.colour_map;
    float4 island = colour_map3.Sample(material_sampler, saturate((input.relative.xy + scene.origin.xy) * map.x + map.zw));
    float through = max(0.0, exp2(-(0.1 + 7.9 * island.a * island.a) * abs(gap)) - 0.01);
    float3 light = witness_sunlight(input.relative, pixel.ground);
    float facing = saturate(dot(pixel.normal, sun));
    float3 water = 0.25 * island.rgb * (1.0 - through) * (pixel.baked + 0.4 * facing * light) + behind * through * (1.0 - 0.5 * saturate(8.0 * gap));
    float3 colour = lerp(behind, water, saturate((1.0 - material.colour.w * 0.1) * pixel.ground.z)) * (1.0 - edge * foam);
    float glancing = 0.02 + 0.98 * min(1.0, exp2(-9.0 * saturate(dot(pixel.normal, pixel.to_camera))));
    colour += witness_sky(reflect(-pixel.to_camera, pixel.normal)) * dot(pixel.baked, float3(0.221729, 0.162338, 0.117096)) * v * glancing * edge * (1.0 - foam);
    float3 halfway = normalize(pixel.to_camera + sun);
    float shine = pow(saturate(dot(pixel.normal, halfway)), 4096.0) * 512.25;
    colour += edge * v * shine * light * (0.02 * texel.a + 0.98 * texel.a * witness_specular_edge(dot(sun, halfway)));
    colour += foam * edge * texel.rgb * (0.78 * facing * facing * light + 0.39 * pixel.baked * (1.0 + saturate(dot(pixel.normal, pixel.ground))));
    return float4(colour, 1.0);
}
