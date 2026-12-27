// The sun's shadow of a drawable on the backdrop's ground: one full-screen triangle after the backdrop, finding the
// ground under each pixel as Scene/backdrop.hlsl does and darkening it by the shadow map there (Scene/light.hlsl). Blended as a
// multiply, so the grid and the void stay the theme's colours where nothing shades them.
// Scene comes from Scene/scene.hlsl, the light from Scene/light.hlsl.

struct GroundShadow {
    float4 position : SV_Position;
    float2 ndc : LOC0;
};

// How dark the shadow falls on the ground: enough to read, not enough to hide the grid in it.
static const float GROUND_SHADOW_STRENGTH = 0.55;

GroundShadow vs_ground_shadow(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corners[3] = { float2(-1.0, -1.0), float2(3.0, -1.0), float2(-1.0, 3.0) };
    GroundShadow output = (GroundShadow)0;
    output.position = float4(corners[index], 0.0, 1.0);
    output.ndc = corners[index];
    return output;
}

float4 fs_ground_shadow(GroundShadow input) : SV_Target0
{
    float aspect = scene.projection.x;
    float tan_half = scene.projection.y;
    float3 ray = normalize(scene.forward.xyz + scene.right.xyz * input.ndc.x * aspect * tan_half + scene.up.xyz * input.ndc.y * tan_half);
    float toward = (abs(ray.z) < 1e-6 ? -1e-6 : ray.z);
    float distance = (scene.projection.z - scene.eye.z) / toward;
    if (distance <= 0.0) {
        return (float4)1.0;
    }
    float3 pointPos = scene.eye.xyz + ray * distance - scene.origin.xyz;
    float lit = sun_shadow(pointPos, float3(0.0, 0.0, 1.0));
    // The sun below the horizon casts nothing; at grazing angles the ground's shadow fades out, as the grid does.
    float fade = smoothstep(0.0, 0.08, abs(ray.z)) * smoothstep(0.0, 0.1, light.sun_direction.z);
    return float4((float3)(1.0 - (1.0 - lit) * GROUND_SHADOW_STRENGTH * fade), 1.0);
}
