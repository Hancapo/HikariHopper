// The light drawables are shaded with, shared by every game's surfaces, Scene/ground_shadow.wgsl, Post/bloom.wgsl and
// Post/tonemap.wgsl: the timecycle's light at the viewer's time of day (Timecycle.cs), the exposure, bloom and filmic curve
// its post-process settles on, the directional light's shadow map, the reflection map (Scene/reflection_map.wgsl), and the
// local lights. Put after Scene/scene.wgsl, as group 2; a game's own lighting goes with it (Gta5/lighting.wgsl).

struct Light {
    // Unit direction towards the directional light (the sun, or the moon).
    sun_direction: vec4f,
    // The directional light's colour times its multiplier, as the directional pass reads it.
    sun_colour: vec4f,
    // The natural ambient's down light (from the sky, on what faces up), with the down wrap in w.
    natural_down: vec4f,
    // The natural ambient's up light, its base, which every surface has whichever way it faces, with the props'
    // occlusion multiplier in w.
    natural_up: vec4f,
    // The directional ambient's colour times its intensity, with the vehicles' occlusion multiplier in w.
    directional_ambient: vec4f,
    // The way the directional ambient comes from, a unit vector.
    directional_ambient_direction: vec4f,
    // The exposure curve: scale, power and offset (visualsettings.dat), and the timecycle's exposure plus the viewer's.
    exposure_curve: vec4f,
    // The timecycle's exposure range, then TonemapParams: how far the filmic curve is from the bright one to the dark
    // one is saturate(exposure * z + w), one over the dark exposure less the bright one, and minus the bright one over that.
    exposure_range: vec4f,
    // The bright and dark filmic curves: A, B, C, D; then E, F and the white point W. The bright one's w is
    // PS_Composite's Gamma, which the tone-mapped colour is raised to: one over the display gamma.
    filmic_bright0: vec4f,
    filmic_bright1: vec4f,
    filmic_dark0: vec4f,
    filmic_dark1: vec4f,
    // The reflection map's mip count (gReflectionMipCount), in x; the day/night balance (globalScalars2.y: nought by
    // day, one while the night emissives are on, NightEmissives.cs), in y.
    reflection: vec4f,
    // From origin-relative positions to each of the shadow's cascades' clip space (ViewportRenderer.FitCascades).
    shadow: array<mat4x4f, 4>,
    // How far from the camera, along its view, each cascade reaches; past the last, nothing casts.
    shadow_splits: vec4f,
    // Each cascade's texel in metres.
    shadow_texels: vec4f,
    // Each cascade's depth range in metres.
    shadow_depths: vec4f,
    // The cascades' resolution in z, and whether shadows are on in w.
    shadow_parameters: vec4f,
    // The bloom (BloomParams): the exposed luminance its bright pass starts at, the timecycle's bloom intensity, and
    // one over the luminance range it fades in over.
    bloom: vec4f,
    // The peds' ambient occlusion multiplier (light_amb_occ_mult_ped) and their rim light's (light_ped_rim_mult); then
    // the ocean's specular intensity (water_specular_intensity).
    ped: vec4f,
    // The artificial ambient outside interiors, its down light and its base, as the natural ambient's
    // (light_artificial_ext_*); with the timecycle's light_ambient_bake_ramp (gBakeAdjust) in the first's w, and in the
    // second's what the game's alpha pass keeps of the directional light (one less cloud_shadow_opacity).
    artificial_down: vec4f,
    artificial_up: vec4f,
    // The water's: seconds since the view began (its ripples' time), the timecycle's water_foglight, and the frame's
    // near plane (depth is near over distance); then the level of detail fades' clock (lod_fade_keeps).
    water: vec4f,
    // The view GTA V's water reflection is drawn from, the scene's mirrored in the water's plane, from origin-relative
    // positions to clip space (GtaLighting.WaterReflection.cs).
    water_reflection: mat4x4<f32>,
    // GTA V's water waves' square (GtaLighting.WaterWaves.cs): its corner on the map, how far their slope pushes
    // the water sideways, and whether they're simulated this frame.
    water_window: vec4f,
    // Red Dead Redemption 2's sky's light on its world, in its own units, written each frame on the GPU
    // (Rdr2/sky.wgsl's cs_rdr2_sky_light): the key light's illuminance, with one in w where it's given (none outside an
    // RDR2 world with its sky); then its ambient cube (+x, -x, +z, +y, -y, -z), the irradiance over pi on what faces each.
    rdr2_sun: vec4f,
    rdr2_ambient: array<vec4f, 6>,
};

@group(2) @binding(0) var<uniform> light: Light;
@group(2) @binding(1) var shadow_map: texture_depth_2d_array;
@group(2) @binding(2) var shadow_compare: sampler_comparison;
@group(2) @binding(3) var reflection_map: texture_2d<f32>;
@group(2) @binding(4) var reflection_sampler: sampler;

// The local lights drawables are lit by (ViewportRenderer.LocalLights.cs): a model's own in the 3D viewer, the cut's in
// a world. At most 512 nearest the camera that reach the screen, each a position relative to the scene's origin and
// its radius, its colour times its intensity and its type (1 a spot, 2 a capsule), its direction and a spot's inner
// cosine, then its outer cosine, falloff exponent and a capsule's length; a plane it lights only the front of (its
// normal and offset from the scene's origin; none at zero); its flags (LocalLightFlags) and how much of its specular
// is left (GTA V's rules, GtaLightRules); and its projected texture's way up and its layer of light_textures counted
// from one (none at nought); and a 32 by 18 grid of the screen, each tile's lights as a 512-bit mask.
struct LocalLight {
    position_radius: vec4f,
    colour_type: vec4f,
    direction_inner: vec4f,
    outer_falloff: vec4f,
    cull_plane: vec4f,
    flags_specular: vec4f,
    tangent_texture: vec4f,
};

// LocalLightFlags.
const LOCAL_LIGHT_INTERIOR_ONLY: u32 = 1u;
const LOCAL_LIGHT_EXTERIOR_ONLY: u32 = 2u;
const LOCAL_LIGHT_NO_SPECULAR: u32 = 4u;
const LOCAL_LIGHT_NO_ALPHA: u32 = 8u;
const LOCAL_LIGHT_FROM_SUN: u32 = 16u;

@group(2) @binding(5) var<storage, read> local_lights: array<LocalLight, 512>;
// The clusters of the view (LocalLightFrame: 32 by 18 tiles of the screen, 24 slices along the view) as a list of each
// one's lights: its first light's place and how many, then the places.
@group(2) @binding(6) var<storage, read> local_light_tiles: array<u32, 158720>;

// The scene behind the water, copied before water is drawn (ViewportRenderer.WaterBackground.cs): its colour and its depth.
@group(2) @binding(7) var water_background: texture_2d<f32>;
@group(2) @binding(8) var water_depth: texture_depth_2d;
// Set by a fragment entry point that takes the local lights: the pixel and the point being shaded, relative to the
// scene's origin. Left off where the screen's tiles don't apply (the reflection map).
var<private> local_lights_on: bool = false;

// The interior room the point being shaded is in (World/world_instances.wgsl's instance_room), set by its fragment entry
// point: nought outside, and in the viewer.
var<private> shaded_room: vec4f = vec4f(0.0);

var<private> local_pixel: vec2f;
var<private> local_place: vec3f;

fn use_local_lights(pixel: vec2f, place: vec3f) {
    local_lights_on = true;
    local_pixel = pixel;
    local_place = place;
}

// The lights that can reach the pixel being shaded: where its cluster's list starts in local_light_tiles and how many
// it has; none unless use_local_lights was called. Its tile of the frame the surfaces are drawn into
// (scene.viewport.zw), its slice by its depth along the view from the camera (the viewer draws from the model's middle),
// the first to 1 m, the rest further by a factor each to 2 km.
fn local_light_list() -> vec2u {
    if (!local_lights_on) {
        return vec2u(0u);
    }
    let cell = min(vec2u(local_pixel / max(scene.viewport.zw, vec2f(1.0)) * vec2f(32.0, 18.0)), vec2u(31u, 17u));
    let depth = dot(local_place + scene.origin.xyz - scene.eye.xyz, scene.forward.xyz);
    var slice = 0u;
    if (depth >= 1.0) {
        slice = min(1u + u32(floor(log(depth) * (23.0 / log(2000.0)))), 23u);
    }
    let cluster = ((slice * 18u + cell.y) * 32u + cell.x) * 2u;
    return vec2u(local_light_tiles[cluster], local_light_tiles[cluster + 1u]);
}

// Where a light shines from, relative to the scene's origin: a capsule from the nearest point of its segment.
fn local_light_point(source: LocalLight) -> vec3f {
    if (source.colour_type.w < 1.5) {
        return source.position_radius.xyz;
    }
    let extent = source.outer_falloff.z;
    let axis = source.direction_inner.xyz;
    let start = source.position_radius.xyz - axis * (extent * 0.5);
    return start + axis * (saturate(dot(local_place - start, axis) / max(extent, 1e-4)) * extent);
}

// How far the filmic curve has moved from the bright one to the dark one at this exposure.
fn filmic_blend(stops: f32) -> f32 {
    let range = light.exposure_range;
    return saturate(stops * range.z + range.w);
}

// How much of an ambient's down light reaches a unit normal, as PS_directional_ambient has it: all of it on what faces
// up, wrapping past the horizon by the down wrap, none on what faces further down.
fn ambient_down_share(n: vec3f) -> f32 {
    let wrap = light.natural_down.w;
    return max(0.0, (n.z + wrap) / (1.0 + wrap));
}

// PS_directional_ambient's natural ambient for a unit normal: the up light, its base, everywhere, plus the down light
// by its share (ambient_down_share); and the directional ambient on what faces it.
fn timecycle_ambient(n: vec3f) -> vec3f {
    // An interior room keeps only so much of the natural ambient.
    let room_natural = select(1.0, shaded_room.z, shaded_room.w > 0.5);
    let natural = (light.natural_up.rgb + light.natural_down.rgb * ambient_down_share(n)) * room_natural;
    let directional = light.directional_ambient.rgb * saturate(dot(light.directional_ambient_direction.xyz, n));
    return natural + directional;
}

// How long a placement takes to fade in or out as the levels of detail change, in seconds.
const LOD_FADE_SECONDS: f32 = 0.4;

// Whether a pixel of a placement fading between levels of detail is drawn (after GTA's dithered entity fade): one fading
// in is drawn on more of its pixels each moment, one fading out on fewer, by a 4x4 ordered dither, so a model and the
// ones replacing it, which began together, share the pixels between them as one gives way to the other. fade is when
// the fade began on the fades' clock (water.w) and which way, 1 in, -1 out, 0 none.
fn lod_fade_keeps(pixel: vec2f, fade: vec2f) -> bool {
    if (abs(fade.y) < 0.5) {
        return true;
    }
    let t = saturate((light.water.w - fade.x) / LOD_FADE_SECONDS);
    var bayer = array<f32, 16>(0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
    let cell = vec2u(max(pixel, vec2f(0.0))) % vec2u(4u);
    let threshold = (bayer[cell.y * 4u + cell.x] + 0.5) / 16.0;
    return select((threshold >= t), (threshold < t), (fade.y > 0.0));
}

// The key light's shadow at a point, from the cascade its distance from the camera falls in, as RedFury's cascade_pcf
// reads one: nine bilinear comparison taps one
// texel apart (a smooth 4x4 tent), offset along the normal by the texel's footprint, which keeps grazing surfaces
// from shadowing themselves in stripes. n is the geometric normal of the side being shaded (the back of a surface
// drawn from both sides faces the other way). A side facing away from the sun is offset away from it too, into its
// own shadow, and fades out across the terminator: its bump-mapped normals can still face the sun, but no sunlight
// reaches it.
fn sun_shadow(p: vec3f, n: vec3f) -> f32 {
    let sun = light.sun_direction.xyz;
    let facing = dot(n, sun);
    let terminator = saturate(facing * 10.0 + 0.5);
    if (light.shadow_parameters.w < 0.5 || terminator <= 0.0) {
        return terminator;
    }
    // The cascade: the first that reaches as far from the camera as the point is (a perspective clip w is the depth
    // along the view).
    let distance = (scene.view_projection * vec4f(p, 1.0)).w;
    var cascade = 3u;
    if (distance < light.shadow_splits.z) {
        cascade = 2u;
    }
    if (distance < light.shadow_splits.y) {
        cascade = 1u;
    }
    if (distance < light.shadow_splits.x) {
        cascade = 0u;
    }
    let texel_world = light.shadow_texels[cascade];
    let offset = p + n * texel_world * (0.75 + 1.75 * (1.0 - abs(facing))) + sun * texel_world * 0.5 * saturate(facing * 10.0);
    let clip = light.shadow[cascade] * vec4f(offset, 1.0);
    let uvz = vec3f(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5, clip.z);
    if (any(uvz.xy <= vec2f(0.0)) || any(uvz.xy >= vec2f(1.0)) || uvz.z >= 1.0 || uvz.z <= 0.0) {
        return terminator;
    }
    let texel = 1.0 / light.shadow_parameters.z;
    let reference = uvz.z - texel_world / light.shadow_depths[cascade];
    var sum = 0.0;
    for (var y = -1; y <= 1; y++) {
        for (var x = -1; x <= 1; x++) {
            sum += textureSampleCompareLevel(shadow_map, shadow_compare, uvz.xy + vec2f(f32(x), f32(y)) * texel, i32(cascade), reference);
        }
    }
    return sum / 9.0 * terminator;
}

// Where PS_directional_ambient looks a direction up in the reflection map: a dual paraboloid, the upper hemisphere on
// the right half of the map and the lower on the left.
fn paraboloid_uv(r: vec3f) -> vec2f {
    let p = r.xy / (abs(r.z) + 1.0);
    let u = select(0.25 - 0.25 * p.x, 0.75 + 0.25 * p.x, r.z > 0.0);
    return vec2f(u, 0.5 - 0.5 * p.y);
}

// Schlick's approximation as GTA writes it: the fresnel constant is how much of the light it lets through, so F0
// is one less it.
fn fresnel(fresnel_value: f32, cosine: f32) -> f32 {
    let m = 1.0 - cosine;
    let m2 = m * m;
    return (1.0 - fresnel_value) + fresnel_value * m * m2 * m2;
}

// What screen-space ambient occlusion (Post/ambient_occlusion.wgsl) takes back out of a world's solid surface: the ambient
// it was lit with and the occlusion already baked into that (one where the ambient holds it already); its normal, and its
// albedo's luminance (nought where there's nothing to take out).
var<private> occludable_ambient: vec4f = vec4f(0.0, 0.0, 0.0, 1.0);
var<private> occludable_normal: vec4f = vec4f(0.0);

fn occludable(ambient: vec3f, baked: f32, normal: vec3f, albedo: vec3f) {
    occludable_ambient = vec4f(ambient, baked);
    occludable_normal = vec4f(normal, max(dot(albedo, vec3f(0.2126, 0.7152, 0.0722)), 1e-4));
}
