// What The Witness' sea and its pools share: the scene behind them, bent by their waves. Put after Witness/common.hlsl
// and World/water_common.hlsl.

struct WitnessBehind {
    float3 colour;
    // How far behind the surface it is, along the view.
    float gap;
};

WitnessBehind MakeWitnessBehind(float3 colour, float gap)
{
    WitnessBehind value = { colour, gap };
    return value;
}

float2 witness_screen(WitnessVaryings input)
{
    return input.position.xy / water_viewport();
}

// The view's depth at a place on the screen.
float witness_depth(float2 screen)
{
    return min(water_view_distance(water_depth_at((int2)(saturate(screen) * water_viewport()))), 1e5);
}

WitnessBehind witness_behind(float2 screen, float3 normal, float depth)
{
    float2 slope = float2(-dot(normal.xy, scene.up.xy), dot(normal.xy, scene.right.xy));
    float behind = witness_depth(screen);
    float2 bend = (float2)0.0;
    for (int i = 0; i < 2; i++) {
        float2 trial = 0.2 * saturate((behind - depth) / max(0.25 * depth, 4.0)) * slope;
        float there = witness_depth(screen + trial);
        if (there < depth) {
            bend = (float2)0.0;
        } else {
            bend = trial;
            behind = there;
        }
    }
    return MakeWitnessBehind(water_background_at((int2)(saturate(screen + bend) * water_viewport())), behind - depth);
}

// What the surface mirrors: the scene on the screen, and the sky past it.
float3 witness_mirrored(float3 relative, float3 normal, float3 ray)
{
    float3 up = normalize(float3(ray.xy, max(abs(ray.z), 0.01)));
    return water_scene_reflection(relative, float3(0.0, 0.0, 1.0), up, witness_sky(up));
}
