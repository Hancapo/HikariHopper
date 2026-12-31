// The wind over the ground, for what it bends (GroundWind.cs): the cloths' wind of the moment, in gusts that roll across the
// ground with it. Put after Scene/scene.hlsl.

// How strong the wind is at a place, a gust or a lull of it: about one.
float gust_at(float2 place)
{
    float2 heading = scene.wind.zw;
    float ahead = dot(place, heading);
    float aside = dot(place, float2(-heading.y, heading.x));
    // The fronts bow and break up sideways, so they aren't seen as ruled lines.
    float bow = 1.4 * sin(aside * 0.053 + 1.7) + 0.8 * sin(aside * 0.131);
    float3 waves = sin(float3(ahead * 0.18 + bow, ahead * 0.45 - aside * 0.21 + bow, ahead * 1.05 + aside * 0.55) - scene.wind_waves.xyz);
    return max(1.0 + dot(waves, float3(0.38, 0.2, 0.1)), 0.0);
}

// The wind at a place in the world, across the ground, in metres a second.
float2 wind_at(float2 place)
{
    return scene.wind.xy * gust_at(place);
}

// The seconds the plants' own swaying goes by.
float wind_seconds()
{
    return scene.wind_waves.w;
}
