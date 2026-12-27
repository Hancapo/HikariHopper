// Pure material operations shared by the renderer and GPU regression checks.
float4 terrain_mask(float3 rgb)
{
    return float4(rgb, clamp(1.0 - dot(rgb, (float3)1.0), 0.0, 1.0));
}

float4 terrain_lod_weights(float4 painted)
{
    return float4(1.0 - painted.g, painted.g, 0.0, 0.0);
}

float4 terrain_painted_weights(float3 lookup, float4 painted, bool two_layers);
float4 terrain_height_weights(float4 mask, float4 heights, float4 range_scale, float4 range_bias, float4 softness);

float4 terrain_hbb_weights(float3 lookup, float4 painted, float4 heights, float4 range_scale, float4 range_bias, float4 softness)
{
    return terrain_height_weights(terrain_painted_weights(lookup, painted, false), heights, range_scale, range_bias, softness);
}

float4 terrain_painted_weights(float3 lookup, float4 painted, bool two_layers)
{
    float4 lookup_mask = terrain_mask(lookup);
    // The two-layer program explicitly zeros lookup.w; painted weights retain their authored lanes.
    if (two_layers) { lookup_mask.w = 0.0; }
    return lerp(lookup_mask, terrain_mask(painted.rgb), painted.a);
}

float4 terrain_height_weights(float4 mask, float4 heights, float4 range_scale, float4 range_bias, float4 softness)
{
    float4 height = max((heights - range_bias) * range_scale, (float4)0.01);
    float4 weighted = clamp(mask * height, (float4)0.0, (float4)1.0);
    float peak = max(max(weighted.x, weighted.y), max(weighted.z, weighted.w));
    if (peak <= 0.0) { return float4(1.0, 0.0, 0.0, 0.0); }
    float4 exponent = (float4)20.0 - 19.0 * clamp((softness - (float4)0.2) * 1.754386, (float4)0.0, (float4)1.0);
    float4 sharpened = pow(weighted / peak, exponent) - (float4)0.001;
    // The subtraction precedes the sum and saturation in the native program.
    return clamp(sharpened / dot(sharpened, (float4)1.0), (float4)0.0, (float4)1.0);
}

float3 terrain_layer_tint(float3 colour, float3 macro_colour, float mask, float intensity, float blend)
{
    float luminance = dot(colour, float3(0.30, 0.59, 0.11));
    return lerp(colour, luminance * intensity * max(macro_colour, (float3)0.0001), clamp(mask * blend, 0.0, 1.0));
}

float3 terrain_normal_rg(float2 encoded, float power)
{
    float2 xy = encoded * 2.0 - (float2)1.0;
    float z = sqrt(max(1.0 - dot(xy, xy), 0.0001));
    return normalize(float3(xy * power, z));
}

float3 terrain_reorient_normal(float3 detail, float2 encoded_macro)
{
    float2 xy = encoded_macro * 2.0 - (float2)1.0;
    float3 t = float3(xy, sqrt(max(1.0 - dot(xy, xy), 0.0001)) + 1.0);
    float3 u = detail * float3(-1.0, -1.0, 1.0);
    return t * (dot(t, u) / t.z) - u;
}

float decal_hbb_coverage(float height, float alpha, float softness, bool fake_cutout)
{
    if (fake_cutout) { return (height > 0.0 && height + alpha >= 1.0 ? 1.0 : 0.0); }
    float numerator = height * alpha;
    float denominator = max(numerator, (1.0 - height) * (1.0 - alpha));
    // Define the native 0/0 corner as uncovered rather than propagate NaN.
    if (denominator <= 0.0) { return 0.0; }
    return pow(numerator / denominator, 15.0 - 14.0 * softness);
}
