static const SamplerState sky_wrap = samplers[samplerIndices1[0]];
// The clouds' lower and upper layers, overhead and round the horizon.
Texture2D<float4> cloud_dome_lower : register(t1, space2);
Texture2D<float4> cloud_dome_upper : register(t2, space2);
Texture2D<float4> cloud_ring_lower : register(t3, space2);
Texture2D<float4> cloud_ring_upper : register(t4, space2);
Texture2D<float4> moon_map : register(t5, space2);
Texture2D<float4> water_map : register(t6, space2);
Texture2D<float4> halo_map : register(t7, space2);

struct HaloVertex {
    float4 position : SV_Position;
    float2 uv : LOC0;
    float3 colour : LOC1;
};

HaloVertex MakeHaloVertex(float4 position, float2 uv, float3 colour)
{
    HaloVertex value = { position, uv, colour };
    return value;
}

HaloVertex vs_halo(uint index : SV_VertexID, float4 pointPos : LOC0, float4 direction : LOC1, float4 colour : LOC2, float4 size : LOC3)
{
    index += firstVertex;
    float3 ray = scene.eye.xyz - pointPos.xyz;
    float distance = length(ray);
    float facing = dot(direction.xyz, ray) / max(distance, 0.001);
    if (distance >= pointPos.w || distance < 0.2 || facing < direction.w ||
        (size.w > 0.5 && wd_switched_on(pointPos.xyz, float4(1.0, 0.0, 0.0, 0.0)) == 0.0)) {
        return MakeHaloVertex(float4(2.0, 2.0, 2.0, 1.0), (float2)0.0, (float3)0.0);
    }
    float2 uv = float2(float(index & 1u), float(index >> 1u));
    // Bring the sprite just clear of its lamp housing. Depth still hides it behind intervening surfaces.
    float3 centre = pointPos.xyz - scene.origin.xyz + ray * (0.12 / distance);
    float2 offset = (uv * 2.0 - 1.0) * size.xy * (1.0 + distance * 0.025);
    float3 vertex = centre + scene.right.xyz * offset.x + scene.up.xyz * offset.y;
    float fade = saturate((pointPos.w - distance) / max(size.z, 0.001)) * smoothstep(direction.w, direction.w + 0.1, facing);
    float energy = colour.w * wd_light.parameters.x * fade * (1.0 - wd_fog_factor(-ray));
    return MakeHaloVertex(mul(float4(vertex, 1.0), scene.view_projection), uv, colour.rgb * energy);
}

float4 fs_halo(HaloVertex input) : SV_Target0
{
    return float4(halo_map.Sample(sky_wrap, input.uv).rgb * input.colour, 0.0);
}

struct SkyVertex {
    float4 position : SV_Position;
    float3 ray : LOC0;
};

SkyVertex MakeSkyVertex(float4 position, float3 ray)
{
    SkyVertex value = { position, ray };
    return value;
}

SkyVertex vs_sky(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 p = float2(float((index << 1u) & 2u), float(index & 2u)) * 2.0 - 1.0;
    float3 ray = scene.forward.xyz + (scene.right.xyz * p.x * scene.projection.x + scene.up.xyz * p.y) * scene.projection.y;
    return MakeSkyVertex(float4(p, 0.0, 1.0), ray);
}

// The height of the dome the clouds overhead lie on, by how far out they are: the engine's spline, before its scale.
static const float WD_DOME[6] = { 0.2, 0.18, 0.11, 0.04, 0.01, 0.0 };
static const float WD_DOME_AT[6] = { -0.5, 0.0, 0.5, 0.8, 1.0, 1.5 };

float wd_dome_height(float r)
{
    uint i = (r >= 0.8 ? 3u : (r >= 0.5 ? 2u : 1u));
    float t = (r - WD_DOME_AT[i]) / (WD_DOME_AT[i + 1u] - WD_DOME_AT[i]);
    float a = WD_DOME[i - 1u];
    float b = WD_DOME[i];
    float c = WD_DOME[i + 1u];
    float d = WD_DOME[i + 2u];
    float bend = 2.0 * a - 5.0 * b + 4.0 * c - d + (3.0 * b - a - 3.0 * c + d) * t;
    return (b + 0.5 * t * (c - a + t * bend)) * wd_light.cloud_shape.x + wd_light.cloud_shape.y - 0.01;
}

// CloudLayer.fx's lighting of a shape's two layers, premultiplied, with what shows through in alpha.
float4 wd_cloud_layers(float4 lower_sample, float4 upper_sample, float3 local, float intensity, float power)
{
    float3 sun = wd_light.sun_hour.xyz;
    float border_scatter = pow(saturate(dot(normalize(sun - local), sun)), power);
    float scatter = border_scatter * border_scatter * border_scatter * border_scatter * 2.0;
    float gap = 1.0 - lower_sample.a;
    float3 border = saturate(gap * gap * 3.0) * border_scatter * 2.0 * wd_light.cloud_border.rgb;
    float3 lower = srgb_to_linear(lower_sample.rgb) * (wd_light.cloud_ambient.rgb + scatter * wd_light.cloud_lower.rgb + border);
    float3 upper = srgb_to_linear(upper_sample.rgb) * (wd_light.cloud_ambient.rgb + scatter * wd_light.cloud_upper.rgb + border);
    float horizon = saturate((local.z - wd_light.cloud_fade.x) * wd_light.cloud_fade.y);
    float alpha = saturate(lower_sample.a + upper_sample.a) * horizon;
    return float4(lerp(upper, lower, lower_sample.a) * intensity * alpha, 1.0 - alpha);
}

// The clouds over the dome: a shallow dome of them overhead, then a ring round the horizon. How fast the wind takes them
// is approximate.
float3 wd_clouds(float3 ray, float3 dome, float lod)
{
    float2 wind = float2(wd_light.parameters.w * 0.002, 0.0);
    float across = max(length(ray.xy), 0.0001);
    float slope = ray.z / across;
    float3 colour = dome;
    if (slope > 0.0) {
        // Where the ray meets the dome, inside its rim.
        float near = 0.0;
        float far = 1.0;
        for (int i = 0; i < 10; i++) {
            float middle = 0.5 * (near + far);
            if (wd_dome_height(middle) > middle * slope) { near = middle; } else { far = middle; }
        }
        float above = wd_dome_height(near) - near * slope;
        float below = far * slope - wd_dome_height(far);
        float r = clamp(lerp(near, far, above / max(above + below, 0.000001)), 0.0, 1.0);
        float2 xy = ray.xy / across * r;
        float2 uv = float2(xy.x, -xy.y) * 0.5 + 0.5;
        // Finer mips overhead than towards the rim, where the dome is seen edge on.
        float mip = lod + clamp(log2(0.35 / max(ray.z, 0.01)), 0.0, 5.0);
        float4 tiling = wd_light.cloud_dome;
        float rim = saturate((slope - 0.02) * 25.0);
        float4 layers = wd_cloud_layers(
            cloud_dome_lower.SampleLevel(sky_wrap, (uv + wind * tiling.z) * tiling.x, mip),
            cloud_dome_upper.SampleLevel(sky_wrap, (uv + wind * tiling.w) * tiling.y, mip),
            float3(xy, r * slope), wd_light.cloud_ambient.w, wd_light.cloud_upper.w);
        colour = lerp(colour, colour * layers.a + layers.rgb, rim);
    }
    // The ring is a cylinder one across and one high before its scale.
    float v = (slope - wd_light.cloud_shape.w + 0.01) / max(wd_light.cloud_shape.z, 0.001);
    if (v > 0.0 && v < 1.0) {
        float2 uv = float2(atan2(ray.y, ray.x) * 0.15915494, clamp(v, 0.002, 0.998));
        float4 tiling = wd_light.cloud_ring;
        float4 layers = wd_cloud_layers(
            cloud_ring_lower.SampleLevel(sky_wrap, (uv + wind * tiling.z) * float2(tiling.x, 1.0), lod),
            cloud_ring_upper.SampleLevel(sky_wrap, (uv + wind * tiling.w) * float2(tiling.y, 1.0), lod),
            float3(ray.xy / across, slope), wd_light.cloud_lower.w, wd_light.cloud_border.w);
        colour = colour * layers.a + layers.rgb;
    }
    return colour;
}

float3 wd_celestial(float3 ray)
{
    float3 sun = wd_light.sun_hour.xyz;
    float3 moon = wd_light.moon_night.xyz;
    float radius = length(ray - sun);
    float disc = 1.0 - smoothstep(0.009, 0.012, radius);
    float halo = 0.15 * exp(-radius * 12.0) + 0.65 * exp(-radius * 62.0);
    float3 tint = lerp(float3(1.0, 0.4, 0.12), float3(1.0, 0.95, 0.85), smoothstep(0.0, 0.45, sun.z));
    float3 light = tint * (disc + halo) * wd_light.sprites.x * smoothstep(-0.02, 0.05, sun.z);
    if (dot(ray, moon) > 0.99) {
        float3 right = normalize(cross(moon, float3(0, 0, 1)));
        float2 uv = float2(dot(ray, right), dot(ray, cross(moon, right))) * 10.0 + 0.5;
        float4 sprite = moon_map.SampleLevel(sky_wrap, clamp(uv, (float2)0.002, (float2)0.998), 2.0);
        light += srgb_to_linear(sprite.rgb) * sprite.a * wd_light.sprites.y * wd_light.moon_night.w;
    }
    return light;
}

float4 fs_sky(SkyVertex input) : SV_Target0
{
    float3 ray = normalize(input.ray);
    return float4(wd_clouds(ray, wd_sky_colour(ray) + wd_celestial(ray), 0.0), 1.0);
}

struct SkyMapVertex {
    float4 position : SV_Position;
    float2 uv : LOC0;
};

SkyMapVertex MakeSkyMapVertex(float4 position, float2 uv)
{
    SkyMapVertex value = { position, uv };
    return value;
}

SkyMapVertex vs_sky_map(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return MakeSkyMapVertex(float4(corner * 2.0 - 1.0, 0.0, 1.0), float2(corner.x, 1.0 - corner.y));
}

// What the world reflects, before its exposure: its sky and clouds in the map's right half, and in its left, below the
// horizon, a grey ground in the hour's light, as the game's map has its streets there.
float4 fs_sky_map(SkyMapVertex input) : SV_Target0
{
    bool upper = input.uv.x >= 0.5;
    float2 p = float2((upper ? (input.uv.x - 0.75) * 4.0 : (0.25 - input.uv.x) * 4.0), (0.5 - input.uv.y) * 2.0);
    p /= max(length(p), 1.0);
    float q = dot(p, p);
    if (!upper) {
        float3 sun = wd_light.sun_front.rgb * max(wd_light.sun_hour.z, 0.0);
        return float4((sun + wd_light.ambient_sky.rgb) * 0.12, 1.0);
    }
    float3 ray = float3(2.0 * p, 1.0 - q) / (1.0 + q);
    return float4(wd_clouds(ray, wd_sky_colour(ray), 3.0) / max(wd_light.parameters.x, 0.0001), 1.0);
}

// InfiniteWaterSystem.fWaterLevel in windy_city.game.xml. Draw over the opaque scene after copying
// its colour and depth, so banks and piers can appear in the reflection.
SkyVertex vs_water(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1),
        float2(-1, -1), float2(1, 1), float2(-1, 1) };
    float3 pointPos = float3(scene.eye.xy + corners[index] * 12000.0, 59.0);
    return MakeSkyVertex(mul(float4(pointPos - scene.origin.xyz, 1.0), scene.view_projection), pointPos - scene.eye.xyz);
}

float4 fs_water(SkyVertex input) : SV_Target0
{
    if (input.ray.z >= 0.0) { discard; }
    float2 xy = input.ray.xy + scene.eye.xy;
    float distance = length(input.ray);
    float3 ray = input.ray / distance;
    // DriverWater combines three scrolling normal samples with a larger wave in the other direction.
    float2 uv = xy.yx * 0.06;
    float speed = wd_light.parameters.w * 0.55;
    float lod = max(0.0, log2(distance * 0.045));
    float2 a = water_map.SampleLevel(sky_wrap, uv + float2(0.001, 0.03) * speed, lod).ag;
    float2 b = water_map.SampleLevel(sky_wrap, uv + float2(0.0015, -0.03) * speed, lod).ag;
    float2 c = water_map.SampleLevel(sky_wrap, uv + float2(0.03, 0.0) * speed, lod).ag;
    float2 swell = water_map.SampleLevel(sky_wrap, uv.yx * 0.2 + float2(0.005, 0.0) * speed, max(0.0, lod - 2.0)).ag;
    float2 slope = ((a + b + c - 1.5) * 0.09 + (swell - 0.5) * 0.12) * (1.0 - smoothstep(65.0, 460.0, distance));
    float3 normal = normalize(float3(slope.yx, 1.0));
    float3 reflected = reflect(ray, normal);
    float3 sky = wd_clouds(reflected, wd_sky_colour(reflected), 2.0);
    float fresnel = 0.025 + 0.975 * pow(1.0 - saturate(-dot(ray, normal)), 5.0);
    float3 water = wd_light.ambient_sky.rgb * float3(0.04, 0.11, 0.12) * wd_light.parameters.x;
    float glint = pow(saturate(dot(reflected, light.sun_direction.xyz)), 600.0);
    float3 pointPos = input.ray + (scene.eye.xyz - scene.origin.xyz);
    float3 reflection = water_scene_reflection(pointPos, float3(0.0, 0.0, 1.0), reflected, sky);
    int2 pixel = (int2)input.position.xy;
    float depth = max(0.0, water_view_distance(water_depth_at(pixel)) - water_view_distance(input.position.z));
    int2 offset = (int2)(slope * min(depth, 2.0) * 40.0);
    int2 bed = (water_depth_at(pixel + offset) < input.position.z ? pixel + offset : pixel);
    float3 absorption = exp(-depth * float3(1.6, 0.85, 0.65));
    float3 base = lerp(water, water_background_at(bed), absorption);
    float3 colour = lerp(base, reflection, fresnel) + glint * wd_light.sun_front.rgb * wd_light.parameters.x;
    // The plane ends short of the horizon: the sky just above it takes over before that.
    float3 fogged = lerp(colour, wd_fog_colour(ray), wd_fog_factor(input.ray));
    float3 edge = wd_sky_colour(float3(ray.xy, 0.0));
    return float4(lerp(fogged, edge, smoothstep(2500.0, 9000.0, distance)), 1.0);
}
