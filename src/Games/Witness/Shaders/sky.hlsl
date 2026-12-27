// The Witness' sky: its fog's colour rising into the sky's, warmer towards the sun, and the sun's disc. Put after
// Witness/frame.hlsl.

struct SkyVaryings {
    float4 position : SV_Position;
    float2 at : LOC0;
};

SkyVaryings MakeSkyVaryings(float4 position, float2 at)
{
    SkyVaryings value = { position, at };
    return value;
}

SkyVaryings vs_sky(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u)) * 2.0 - 1.0;
    return MakeSkyVaryings(float4(corner, 0.0, 1.0), corner);
}

float4 fs_sky(SkyVaryings input) : SV_Target0
{
    float tangent = scene.projection.y;
    float3 ray = normalize(scene.forward.xyz + scene.right.xyz * input.at.x * tangent * scene.projection.x + scene.up.xyz * input.at.y * tangent);
    float disc = smoothstep(0.0, 1.0, saturate((dot(ray, witness_sun()) - 0.9985) * 2500.0));
    return float4(witness_sky(ray) + disc * float3(256.0, 204.8, 102.4), 1.0);
}

// The whole of the reflection map: the sky above, and what the ground gives back below.
float4 fs_sky_map(SkyVaryings input) : SV_Target0
{
    float2 uv = input.at * 0.5 + 0.5;
    bool upper = uv.x > 0.5;
    float2 p = float2((upper ? uv.x - 0.75 : uv.x - 0.25) * 4.0 * (upper ? 1.0 : -1.0), (uv.y - 0.5) * 2.0);
    float3 ray = normalize(float3(2.0 * p, (1.0 - dot(p, p)) * (upper ? 1.0 : -1.0)));
    return float4((ray.z > 0.0 ? witness_sky(ray) : witness.fog.rgb * 0.3), 1.0);
}
