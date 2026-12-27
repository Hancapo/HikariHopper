// A pool: still water of its entity's own colour. Slot: its ripples. Its values follow its placement's record: how it
// tints what's seen through it and its own light, then how it mirrors.

float3 witness_vertex(float3 position, float4 colour, float3 middle)
{
    return position;
}

float4 witness_shade(WitnessVaryings input, bool front)
{
    float3 position = input.relative + scene.origin.xyz;
    float3 to_camera = normalize(scene.eye.xyz - position);
    WitnessPlacement placement = witness_placement(input.placement);
    float3 baked = witness_baked(placement, input.uv.zw);
    if (witness.sun.w < 0.5 || input.placement == 0u) {
        return float4(float3(0.2, 0.57, 0.83) * baked * 0.3, 0.5);
    }
    WitnessPlacement own = witness_placement(input.placement + 1u);
    float2 at = 0.01 * position.xy;
    float2 ripples = normal_map0.Sample(material_sampler, at + float2(0.0, 0.02 * witness.wind.w)).xy
        + normal_map0.Sample(material_sampler, at + float2(0.02 * witness.wind.w, 0.0)).xy;
    float3 normal = normalize(float3((2.0 * ripples - 2.0) * float2(1.0, -1.0) * own.atlas.z, 16.0));
    float mirrors = lerp(own.atlas.x, 1.0, min(1.0, exp2(-9.0 * dot(to_camera, normal))));
    float depth = input.position.w;
    float2 screen = witness_screen(input);
    float edge = saturate(8.0 * (witness_depth(screen) - depth));
    WitnessBehind behind = witness_behind(screen, normal, depth);
    float through = exp2(-abs(behind.gap) * placement.colour.w);
    float3 colour = behind.colour * lerp((float3)1.0, own.rect.rgb, edge) * through + (baked + own.rect.w) * placement.colour.rgb * max(0.0, 1.0 - through);
    colour += witness_mirrored(input.relative, normal, reflect(-to_camera, normal)) * mirrors * edge * own.atlas.y;
    return float4(colour, 1.0);
}
