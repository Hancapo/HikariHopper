// The key light's shadow map: drawables' depth seen from the sun, through an orthographic view fitted to them.
// Standalone (no Scene/scene.hlsl): its inputs are the view below and the vertices' positions. A game's cut-out (masked)
// casters are put after this, in the game's own module.

struct ShadowView {
    // From origin-relative positions to the shadow map's clip space.
    float4x4 transformMatrix;
};

ConstantBuffer<ShadowView> shadow_view : register(b0, space1);

float4 vs_shadow(float3 position : LOC0) : SV_Position
{
    return mul(float4(position, 1.0), shadow_view.transformMatrix);
}
