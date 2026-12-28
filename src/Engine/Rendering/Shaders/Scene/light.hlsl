// The light drawables are shaded with, shared by every game's surfaces, Scene/ground_shadow.hlsl, Post/bloom.hlsl and
// Post/tonemap.hlsl: the timecycle's light at the viewer's time of day (Timecycle.cs), the exposure, bloom and filmic curve
// its post-process settles on, the directional light's shadow map, the reflection map (Scene/reflection_map.hlsl), and the
// local lights. Put after Scene/scene.hlsl, as group 2; a game's own lighting goes after it.

struct Light {
    // Unit direction towards the directional light (the sun, or the moon).
    float4 sun_direction;
    // The directional light's colour times its multiplier, as the directional pass reads it.
    float4 sun_colour;
    // The natural ambient's down light (from the sky, on what faces up), with the down wrap in w.
    float4 natural_down;
    // The natural ambient's up light, its base, which every surface has whichever way it faces.
    float4 natural_up;
    // The directional ambient's colour times its intensity.
    float4 directional_ambient;
    // The way the directional ambient comes from, a unit vector.
    float4 directional_ambient_direction;
    // The exposure curve: scale, power and offset (visualsettings.dat), and the timecycle's exposure plus the viewer's.
    float4 exposure_curve;
    // The timecycle's exposure range, then TonemapParams: how far the filmic curve is from the bright one to the dark
    // one is saturate(exposure * z + w), one over the dark exposure less the bright one, and minus the bright one over that.
    float4 exposure_range;
    // The bright and dark filmic curves: A, B, C, D; then E, F and the white point W. The bright one's w is
    // PS_Composite's Gamma, which the tone-mapped colour is raised to: one over the display gamma.
    float4 filmic_bright0;
    float4 filmic_bright1;
    float4 filmic_dark0;
    float4 filmic_dark1;
    // The reflection map's mip count (gReflectionMipCount), in x; the day/night balance (globalScalars2.y: nought by
    // day, one while the night emissives are on, NightEmissives.cs), in y.
    float4 reflection;
    // From origin-relative positions to each of the shadow's cascades' clip space (ViewportRenderer.FitCascades).
    float4x4 shadow[4];
    // How far from the camera, along its view, each cascade reaches; past the last, nothing casts.
    float4 shadow_splits;
    // Each cascade's texel in metres.
    float4 shadow_texels;
    // Each cascade's depth range in metres.
    float4 shadow_depths;
    // The cascades' resolution in z, and whether shadows are on in w.
    float4 shadow_parameters;
    // The bloom (BloomParams): the exposed luminance its bright pass starts at, the timecycle's bloom intensity, and
    // one over the luminance range it fades in over.
    float4 bloom;
    // The frame's clocks, in seconds: since the view began, an hour round (the water's time), and the level of detail
    // fades' (lod_fade_keeps); then the frame's near plane (depth is near over distance).
    float4 clock;
    // Each game's own, a block each where its GameLighting.LightBlock puts it, read by its shaders by name.
    float4 game[19];
};

ConstantBuffer<Light> light : register(b0, space3);
Texture2DArray<float> shadow_map : register(t1, space3);
static const SamplerComparisonState shadow_compare = comparisonSamplers[samplerIndices2[2]];
Texture2D<float4> reflection_map : register(t3, space3);
static const SamplerState reflection_sampler = samplers[samplerIndices2[4]];

// The local lights drawables are lit by (ViewportRenderer.LocalLights.cs, the frame's local lights): a model's own in the 3D viewer, the cut's in
// a world. At most 512 nearest the camera that reach the screen, each a position relative to the scene's origin and
// its radius, its colour times its intensity and its type (1 a spot, 2 a capsule), its direction and a spot's inner
// cosine, then its outer cosine, falloff exponent and a capsule's length; a plane it lights only the front of (its
// normal and offset from the scene's origin; none at zero); its flags (LocalLightFlags) and how much of its specular
// is left (its game's rules, DrawableLightRules), and its shadow's place in local_shadows, counted from one (none at
// nought); and its projected texture's way up and its layer of light_textures counted
// from one (none at nought); and a 32 by 18 grid of the screen, each tile's lights as a 512-bit mask.
struct LocalLight {
    float4 position_radius;
    float4 colour_type;
    float4 direction_inner;
    float4 outer_falloff;
    float4 cull_plane;
    float4 flags_specular;
    float4 tangent_texture;
    // How it fades and goes round a surface, where its game says (LocalLightShape): what's added to the square of the
    // distance, the light near it (times, plus) and how a surface takes it (times); then its plus, and how much of the sky's
    // light it takes, of its strength and of its colour.
    float4 shape;
    float4 facing_sky;
};

// LocalLightFlags.
static const uint LOCAL_LIGHT_INTERIOR_ONLY = 1u;
static const uint LOCAL_LIGHT_EXTERIOR_ONLY = 2u;
static const uint LOCAL_LIGHT_NO_SPECULAR = 4u;
static const uint LOCAL_LIGHT_NO_ALPHA = 8u;
static const uint LOCAL_LIGHT_FROM_SUN = 16u;
static const uint LOCAL_LIGHT_INVERSE_SQUARE = 32u;
static const uint LOCAL_LIGHT_TIMES_SKY = 64u;

ByteAddressBuffer local_lights : register(t5, space3);
// The clusters of the view (LocalLightFrame: 32 by 18 tiles of the screen, 24 slices along the view) as a list of each
// one's lights: its first light's place and how many, then the places.
ByteAddressBuffer local_light_tiles : register(t6, space3);

// The scene behind the water, copied before water is drawn (ViewportRenderer.WaterBackground.cs): its colour and its depth.
Texture2D<float4> water_background : register(t7, space3);
Texture2D<float> water_depth : register(t8, space3);

// The local lights' shadows (ViewportRenderer.LocalShadows.cs): the axes a light's maps are turned to, across, up and
// along it, with the tangent of half a map's angle, how much of the shadow shows, and the depth the maps start at; the
// layer of each map, its cube's faces along, right, left, up, down and behind (one map alone, along a narrow spot's
// cone, has none after the first); then the maps' texels across, below nought for local_shadow_low's, and the
// shadow's blur as a share of them. Depths from the light, nearer is smaller.
struct LocalShadow {
    float4 right_tangent;
    float4 up_strength;
    float4 forward_near;
    float4 layers;
    float4 layers_size_blur;
};

ByteAddressBuffer local_shadows : register(t23, space3);
Texture2DArray<float> local_shadow_high : register(t24, space3);
Texture2DArray<float> local_shadow_low : register(t25, space3);

// Set by a fragment entry point that takes the local lights: the pixel and the point being shaded, relative to the
// scene's origin. Left off where the screen's tiles don't apply (the reflection map).
static bool local_lights_on = false;

// The interior room the point being shaded is in (World/world_instances.hlsl's instance_room), set by its fragment entry
// point: nought outside, and in the viewer.
static float4 shaded_room = (float4)0.0;

static float2 local_pixel;
static float3 local_place;

void use_local_lights(float2 pixel, float3 place)
{
    local_lights_on = true;
    local_pixel = pixel;
    local_place = place;
}

// The lights that can reach the pixel being shaded: where its cluster's list starts in local_light_tiles and how many
// it has; none unless use_local_lights was called. Its tile of the frame the surfaces are drawn into
// (scene.viewport.zw), its slice by its depth along the view from the camera (the viewer draws from the model's middle),
// the first to 1 m, the rest further by a factor each to 2 km.
uint2 local_light_list()
{
    if (!local_lights_on) {
        return (uint2)0u;
    }
    uint2 cell = min((uint2)(local_pixel / max(scene.viewport.zw, (float2)1.0) * float2(32.0, 18.0)), uint2(31u, 17u));
    float depth = dot(local_place + scene.origin.xyz - scene.eye.xyz, scene.forward.xyz);
    uint slice = 0u;
    if (depth >= 1.0) {
        slice = min(1u + uint(floor(log(depth) * (23.0 / log(2000.0)))), 23u);
    }
    uint cluster = ((slice * 18u + cell.y) * 32u + cell.x) * 2u;
    return uint2(local_light_tiles.Load<uint>(cluster * 4), local_light_tiles.Load<uint>((cluster + 1u) * 4));
}

// Where a light shines from, relative to the scene's origin: a capsule from the nearest point of its segment.
float3 local_light_point(LocalLight source)
{
    if (source.colour_type.w < 1.5) {
        return source.position_radius.xyz;
    }
    float extent = source.outer_falloff.z;
    float3 axis = source.direction_inner.xyz;
    float3 start = source.position_radius.xyz - axis * (extent * 0.5);
    return start + axis * (saturate(dot(local_place - start, axis) / max(extent, 1e-4)) * extent);
}

// A direction from a light in the axes of the cube's face it's in (LocalShadowView.FaceAxes), and which that is.
float4 local_shadow_face(float3 v)
{
    float3 a = abs(v);
    if (a.z >= a.x && a.z >= a.y) {
        return (v.z >= 0.0 ? float4(v, 0.0) : float4(-v.x, v.y, -v.z, 5.0));
    }
    if (a.x >= a.y) {
        return (v.x >= 0.0 ? float4(-v.z, v.y, v.x, 1.0) : float4(v.z, v.y, -v.x, 2.0));
    }
    return (v.y >= 0.0 ? float4(v.x, -v.z, v.y, 3.0) : float4(v.x, v.z, -v.y, 4.0));
}

float local_shadow_tap(float2 uv, int layer, float reference, bool high)
{
    if (high) {
        return local_shadow_high.SampleCmpLevelZero(shadow_compare, float3(uv, layer), reference);
    }
    return local_shadow_low.SampleCmpLevelZero(shadow_compare, float3(uv, layer), reference);
}

// How much of a local light reaches a point, light_to_surface from it, past what casts into its maps; n is the point's
// normal, cosine the light's on it. The point is moved off its surface by its texel's footprint, more where the light
// grazes it, as the sun's shadow has it. Four taps half a texel out, or with a blur the game's nine, on a disc turned
// for each pixel.
float local_shadow(LocalLight source, float3 light_to_surface, float3 n, float cosine)
{
    uint place = uint(source.flags_specular.z + 0.5);
    if (place == 0u) {
        return 1.0;
    }
    LocalShadow shadow = local_shadows.Load<LocalShadow>((place - 1u) * sizeof(LocalShadow));
    float3x3 axes = float3x3(shadow.right_tangent.xyz, shadow.up_strength.xyz, shadow.forward_near.xyz);
    float tangent = shadow.right_tangent.w;
    float near = shadow.forward_near.w;
    float far = max(source.position_radius.w, 0.1);
    bool high = shadow.layers_size_blur.z > 0.0;
    float texel = 1.0 / abs(shadow.layers_size_blur.z);
    float blur = shadow.layers_size_blur.w;
    float3 v = mul(axes, light_to_surface);
    bool single = shadow.layers.y < 0.0;
    float along = (single ? v.z : max(abs(v.x), max(abs(v.y), abs(v.z))));
    // The footprint of a texel there, or of the blur if that's wider.
    float footprint = 2.0 * tangent * max(along, near) * max(texel, blur * 0.5);
    float3 moved = v + (mul(axes, n)) * footprint * (0.75 + 1.75 * (1.0 - saturate(cosine)));
    float4 at = float4(moved, 0.0);
    if (!single) {
        at = local_shadow_face(moved);
    }
    float depth = at.z - footprint;
    if (depth <= near) {
        return 1.0;
    }
    uint face = uint(at.w);
    float layer = shadow.layers_size_blur[face & 1u];
    if (face < 4u) {
        layer = shadow.layers[face];
    }
    // No map behind a spot, where it doesn't shine.
    if (layer < 0.0) {
        return 1.0;
    }
    int index = int(layer + 0.5);
    float2 uv = float2(at.x, -at.y) / (at.z * tangent) * 0.5 + 0.5;
    float reference = far / (far - near) * (1.0 - near / depth);
    float sum = 0.0;
    if (blur <= texel * 0.5) {
        for (uint i = 0u; i < 4u; i++) {
            float2 corner = float2(float(i & 1u), float(i >> 1u)) - 0.5;
            sum += local_shadow_tap(uv + corner * texel, index, reference, high);
        }
        sum *= 0.25;
    } else {
        float angle = 6.2831853 * frac(52.9829189 * frac(dot(floor(local_pixel), float2(0.06711056, 0.00583715))));
        float2 turned = float2(cos(angle), sin(angle)) * blur;
        for (uint ring = 0u; ring < 3u; ring++) {
            sum += local_shadow_tap(uv + turned, index, reference, high);
            sum += local_shadow_tap(uv + float2(-turned.y, turned.x) * 0.5, index, reference, high);
            sum += local_shadow_tap(uv + float2(turned.y, -turned.x) * 0.25, index, reference, high);
            // An eighth and a quarter round, and in to 0.77 of it, then 0.44.
            turned = float2(-turned.x - turned.y, turned.x - turned.y) * (0.70710678 * (ring == 1u ? 0.5714 : 0.77));
        }
        sum /= 9.0;
    }
    return lerp(1.0, sum, shadow.up_strength.w);
}

// How far the filmic curve has moved from the bright one to the dark one at this exposure.
float filmic_blend(float stops)
{
    float4 range = light.exposure_range;
    return saturate(stops * range.z + range.w);
}

// How much of an ambient's down light reaches a unit normal, as PS_directional_ambient has it: all of it on what faces
// up, wrapping past the horizon by the down wrap, none on what faces further down.
float ambient_down_share(float3 n)
{
    float wrap = light.natural_down.w;
    return max(0.0, (n.z + wrap) / (1.0 + wrap));
}

// PS_directional_ambient's natural ambient for a unit normal: the up light, its base, everywhere, plus the down light
// by its share (ambient_down_share); and the directional ambient on what faces it.
float3 timecycle_ambient(float3 n)
{
    float3 natural = light.natural_up.rgb + light.natural_down.rgb * ambient_down_share(n);
    float3 directional = light.directional_ambient.rgb * saturate(dot(light.directional_ambient_direction.xyz, n));
    return natural + directional;
}

// How long a placement takes to fade in or out as the levels of detail change, in seconds.
static const float LOD_FADE_SECONDS = 0.4;

// Whether a pixel of a placement fading between levels of detail is drawn (after GTA's dithered entity fade): one fading
// in is drawn on more of its pixels each moment, one fading out on fewer, by a 4x4 ordered dither, so a model and the
// ones replacing it, which began together, share the pixels between them as one gives way to the other. fade is when
// the fade began on the fades' clock (clock.y) and which way, 1 in, -1 out, 0 none.
bool lod_fade_keeps(float2 pixel, float2 fade)
{
    if (abs(fade.y) < 0.5) {
        return true;
    }
    float t = saturate((light.clock.y - fade.x) / LOD_FADE_SECONDS);
    float bayer[16] = { 0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0 };
    uint2 cell = (uint2)(max(pixel, (float2)0.0)) % (uint2)4u;
    // Another part of the pixels each frame, for the temporal anti-aliasing to blend.
    float threshold = frac((bayer[cell.y * 4u + cell.x] + 0.5) / 16.0 + scene.eye.w * 0.618034);
    return ((fade.y > 0.0) ? (threshold < t) : (threshold >= t));
}

// The key light's shadow at a point, from the cascade its distance from the camera falls in, as RedFury's cascade_pcf
// reads one: nine bilinear comparison taps one
// texel apart (a smooth 4x4 tent), offset along the normal by the texel's footprint, which keeps grazing surfaces
// from shadowing themselves in stripes. n is the geometric normal of the side being shaded (the back of a surface
// drawn from both sides faces the other way). A side facing away from the sun is offset away from it too, into its
// own shadow, and fades out across the terminator: its bump-mapped normals can still face the sun, but no sunlight
// reaches it.
float sun_shadow(float3 p, float3 n)
{
    float3 sun = light.sun_direction.xyz;
    float facing = dot(n, sun);
    float terminator = saturate(facing * 10.0 + 0.5);
    if (light.shadow_parameters.w < 0.5 || terminator <= 0.0) {
        return terminator;
    }
    // The cascade: the first that reaches as far from the camera as the point is (a perspective clip w is the depth
    // along the view).
    float distance = (mul(float4(p, 1.0), scene.view_projection)).w;
    uint cascade = 3u;
    if (distance < light.shadow_splits.z) {
        cascade = 2u;
    }
    if (distance < light.shadow_splits.y) {
        cascade = 1u;
    }
    if (distance < light.shadow_splits.x) {
        cascade = 0u;
    }
    float texel_world = light.shadow_texels[cascade];
    float3 offset = p + n * texel_world * (0.75 + 1.75 * (1.0 - abs(facing))) + sun * texel_world * 0.5 * saturate(facing * 10.0);
    float4 clip = mul(float4(offset, 1.0), light.shadow[cascade]);
    float3 uvz = float3(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5, clip.z);
    if (any(uvz.xy <= (float2)0.0) || any(uvz.xy >= (float2)1.0) || uvz.z >= 1.0 || uvz.z <= 0.0) {
        return terminator;
    }
    float texel = 1.0 / light.shadow_parameters.z;
    float reference = uvz.z - texel_world / light.shadow_depths[cascade];
    float sum = 0.0;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            sum += shadow_map.SampleCmpLevelZero(shadow_compare, float3(uvz.xy + float2(float(x), float(y)) * texel, int(cascade)), reference);
        }
    }
    return sum / 9.0 * terminator;
}

// Where PS_directional_ambient looks a direction up in the reflection map: a dual paraboloid, the upper hemisphere on
// the right half of the map and the lower on the left.
float2 paraboloid_uv(float3 r)
{
    float2 p = r.xy / (abs(r.z) + 1.0);
    float u = (r.z > 0.0 ? 0.75 + 0.25 * p.x : 0.25 - 0.25 * p.x);
    return float2(u, 0.5 - 0.5 * p.y);
}

// Schlick's approximation as GTA writes it: the fresnel constant is how much of the light it lets through, so F0
// is one less it.
float fresnel(float fresnel_value, float cosine)
{
    float m = 1.0 - cosine;
    float m2 = m * m;
    return (1.0 - fresnel_value) + fresnel_value * m * m2 * m2;
}

// What screen-space ambient occlusion (Post/ambient_occlusion.hlsl) takes back out of a world's solid surface: the ambient
// it was lit with and the occlusion already baked into that (one where the ambient holds it already); its normal, and its
// albedo's luminance (nought where there's nothing to take out).
static float4 occludable_ambient = float4(0.0, 0.0, 0.0, 1.0);
static float4 occludable_normal = (float4)0.0;

void occludable(float3 ambient, float baked, float3 normal, float3 albedo)
{
    occludable_ambient = float4(ambient, baked);
    occludable_normal = float4(normal, max(dot(albedo, float3(0.2126, 0.7152, 0.0722)), 1e-4));
}
