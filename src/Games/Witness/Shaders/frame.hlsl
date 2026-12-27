// What The Witness' surfaces, sky and water share: the frame's values, the lights baked onto its entities, and the fog.
// Put after Scene/light.hlsl, whose group it adds to.

struct WitnessFrame {
    // The fog's colour, and where it starts.
    float4 fog;
    // Its colour towards the sun, and its density.
    float4 fog_sun;
    // The sky's colour overhead, and how fast it turns into the fog's.
    float4 fog_sky;
    // The sun's colour, and one in a world.
    float4 sun;
    // What a surface without a lightmap is lit with, and what the viewer's own frame is scaled by.
    float4 default_light;
    // Where the island's colour map lies: its scale across and down, then its offset.
    float4 colour_map;
    // The wind, and the time in seconds.
    float4 wind;
    // How much of the light probe shows, and one over its own mean.
    float4 probe;
};

// The lightmap of one placement: where it is in its atlas, in texels; its layer, what it's scaled by, and which atlas
// (none at 0, the compressed one at 1, the plain one at 2); and the colour given to the entity, alpha its own light,
// used where the second w is one.
struct WitnessPlacement {
    float4 rect;
    float4 atlas;
    float4 colour;
};

WitnessPlacement MakeWitnessPlacement(float4 rect, float4 atlas, float4 colour)
{
    WitnessPlacement value = { rect, atlas, colour };
    return value;
}

ConstantBuffer<WitnessFrame> witness : register(b26, space3);
Texture2DArray<float4> witness_lightmaps : register(t27, space3);
Texture2DArray<float4> witness_small_lightmaps : register(t28, space3);
ByteAddressBuffer witness_placements : register(t29, space3);
Texture2D<float4> witness_colour_map : register(t30, space3);
TextureCube<float4> witness_probe : register(t31, space3);

float3 witness_decode(float4 texel)
{
    float3 light = texel.rgb * (0.15 + 0.85 * texel.a);
    return light * light;
}

// The light baked at a point of a placement's lightmap, filtered within its own rectangle.
float3 witness_baked(WitnessPlacement placement, float2 uv)
{
    if (placement.atlas.z < 0.5) {
        return witness.default_light.rgb;
    }
    float2 texel = placement.rect.xy + clamp(uv * placement.rect.zw, (float2)0.5, max(placement.rect.zw - 0.5, (float2)0.5));
    int layer = int(placement.atlas.x);
    if (placement.atlas.z < 1.5) {
        float2 at = texel / (float2)(dimensions(witness_lightmaps));
        return witness_decode(witness_lightmaps.SampleLevel(reflection_sampler, float3(at, layer), 0.0)) * placement.atlas.y;
    }
    float2 at = texel / (float2)(dimensions(witness_small_lightmaps));
    return witness_decode(witness_small_lightmaps.SampleLevel(reflection_sampler, float3(at, layer), 0.0)) * placement.atlas.y;
}

// The same without a sampler, for the vertex stage.
float3 witness_baked_vertex(WitnessPlacement placement, float2 uv)
{
    if (placement.atlas.z < 0.5) {
        return witness.default_light.rgb;
    }
    float2 centred = clamp(uv * placement.rect.zw - 0.5, (float2)0.0, max(placement.rect.zw - 1.0, (float2)0.0));
    float2 corner = floor(centred);
    float2 part = centred - corner;
    int layer = int(placement.atlas.x);
    float4 sum = (float4)0.0;
    for (int i = 0; i < 4; i++) {
        float2 step = float2(float(i & 1), float(i >> 1u));
        int2 at = (int2)(placement.rect.xy + min(corner + step, placement.rect.zw - 1.0));
        float2 weight = lerp(1.0 - part, part, step);
        if (placement.atlas.z < 1.5) {
            sum += witness_lightmaps.Load(int4(at, layer, 0)) * weight.x * weight.y;
        } else {
            sum += witness_small_lightmaps.Load(int4(at, layer, 0)) * weight.x * weight.y;
        }
    }
    return witness_decode(sum) * placement.atlas.y;
}

float3 witness_sun()
{
    return light.sun_direction.xyz;
}

// The fog between the camera and a point: its light, and how much of what's behind it shows. None in the viewer.
float4 witness_fog(float3 pointPos)
{
    if (witness.sun.w < 0.5) {
        return float4(0.0, 0.0, 0.0, 1.0);
    }
    float3 ray = pointPos - scene.eye.xyz;
    float distance = length(ray);
    float thickness = max(0.0, distance - witness.fog.w) * witness.fog_sun.w;
    float through = exp2(-thickness * thickness);
    float towards = pow(saturate(dot(ray / max(distance, 1e-4), witness_sun())), 8.0);
    return float4(lerp(witness.fog.rgb, witness.fog_sun.rgb, towards) * (1.0 - through), through);
}

// The sky in a direction, without the sun's disc.
float3 witness_sky(float3 ray)
{
    float towards = pow(saturate(dot(ray, witness_sun())), 8.0);
    float3 low = lerp(witness.fog_sky.rgb, witness.fog.rgb, pow(saturate(1.0 - ray.z), witness.fog_sky.w));
    return lerp(low, witness.fog_sun.rgb, towards);
}

// The wind's wave, back and forth between -1 and 1 or 0 and 1.
float witness_wave(float phase)
{
    float t = abs(frac(phase + 0.5) * 2.0 - 1.0);
    return t * t * (3.0 - 2.0 * t);
}
