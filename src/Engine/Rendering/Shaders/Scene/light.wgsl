// The light drawables are shaded with, shared by every game's surfaces, Scene/ground_shadow.wgsl, Post/bloom.wgsl and
// Post/tonemap.wgsl: the timecycle's light at the viewer's time of day (Timecycle.cs), the exposure, bloom and filmic curve
// its post-process settles on, the directional light's shadow map, the reflection map (Scene/reflection_map.wgsl), and the
// local lights. Put after Scene/scene.wgsl, as group 2; a game's own lighting goes after it.

struct Light {
    // Unit direction towards the directional light (the sun, or the moon).
    sun_direction: vec4f,
    // The directional light's colour times its multiplier, as the directional pass reads it.
    sun_colour: vec4f,
    // The natural ambient's down light (from the sky, on what faces up), with the down wrap in w.
    natural_down: vec4f,
    // The natural ambient's up light, its base, which every surface has whichever way it faces.
    natural_up: vec4f,
    // The directional ambient's colour times its intensity.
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
    // The frame's clocks, in seconds: since the view began, an hour round (the water's time), and the level of detail
    // fades' (lod_fade_keeps); then the frame's near plane (depth is near over distance).
    clock: vec4f,
    // Each game's own, a block each where its GameLighting.LightBlock puts it, read by its shaders by name.
    game: array<vec4f, 16>,
};

@group(2) @binding(0) var<uniform> light: Light;
@group(2) @binding(1) var shadow_map: texture_depth_2d_array;
@group(2) @binding(2) var shadow_compare: sampler_comparison;
@group(2) @binding(3) var reflection_map: texture_2d<f32>;
@group(2) @binding(4) var reflection_sampler: sampler;

// The local lights drawables are lit by (ViewportRenderer.LocalLights.cs, the frame's local lights): a model's own in the 3D viewer, the cut's in
// a world. At most 512 nearest the camera that reach the screen, each a position relative to the scene's origin and
// its radius, its colour times its intensity and its type (1 a spot, 2 a capsule), its direction and a spot's inner
// cosine, then its outer cosine, falloff exponent and a capsule's length; a plane it lights only the front of (its
// normal and offset from the scene's origin; none at zero); its flags (LocalLightFlags) and how much of its specular
// is left (its game's rules, DrawableLightRules), and its shadow's place in local_shadows, counted from one (none at
// nought); and its projected texture's way up and its layer of light_textures counted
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
@group(2) @binding(6) var<storage, read> local_light_tiles: array<u32, 551936>;

// The scene behind the water, copied before water is drawn (ViewportRenderer.WaterBackground.cs): its colour and its depth.
@group(2) @binding(7) var water_background: texture_2d<f32>;
@group(2) @binding(8) var water_depth: texture_depth_2d;

// The local lights' shadows (ViewportRenderer.LocalShadows.cs): the axes a light's maps are turned to, across, up and
// along it, with the tangent of half a map's angle, how much of the shadow shows, and the depth the maps start at; the
// layer of each map, its cube's faces along, right, left, up, down and behind (one map alone, along a narrow spot's
// cone, has none after the first); then the maps' texels across, below nought for local_shadow_low's, and the
// shadow's blur as a share of them. Depths from the light, nearer is smaller.
struct LocalShadow {
    right_tangent: vec4f,
    up_strength: vec4f,
    forward_near: vec4f,
    layers: vec4f,
    layers_size_blur: vec4f,
};

@group(2) @binding(23) var<storage, read> local_shadows: array<LocalShadow, 160>;
@group(2) @binding(24) var local_shadow_high: texture_depth_2d_array;
@group(2) @binding(25) var local_shadow_low: texture_depth_2d_array;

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

// A direction from a light in the axes of the cube's face it's in (LocalShadowView.FaceAxes), and which that is.
fn local_shadow_face(v: vec3f) -> vec4f {
    let a = abs(v);
    if (a.z >= a.x && a.z >= a.y) {
        return select(vec4f(-v.x, v.y, -v.z, 5.0), vec4f(v, 0.0), v.z >= 0.0);
    }
    if (a.x >= a.y) {
        return select(vec4f(v.z, v.y, -v.x, 2.0), vec4f(-v.z, v.y, v.x, 1.0), v.x >= 0.0);
    }
    return select(vec4f(v.x, v.z, -v.y, 4.0), vec4f(v.x, -v.z, v.y, 3.0), v.y >= 0.0);
}

fn local_shadow_tap(uv: vec2f, layer: i32, reference: f32, high: bool) -> f32 {
    if (high) {
        return textureSampleCompareLevel(local_shadow_high, shadow_compare, uv, layer, reference);
    }
    return textureSampleCompareLevel(local_shadow_low, shadow_compare, uv, layer, reference);
}

// How much of a local light reaches a point, light_to_surface from it, past what casts into its maps; n is the point's
// normal, cosine the light's on it. The point is moved off its surface by its texel's footprint, more where the light
// grazes it, as the sun's shadow has it. Four taps half a texel out, or with a blur the game's nine, on a disc turned
// for each pixel.
fn local_shadow(source: LocalLight, light_to_surface: vec3f, n: vec3f, cosine: f32) -> f32 {
    let place = u32(source.flags_specular.z + 0.5);
    if (place == 0u) {
        return 1.0;
    }
    let shadow = local_shadows[place - 1u];
    let axes = mat3x3f(shadow.right_tangent.xyz, shadow.up_strength.xyz, shadow.forward_near.xyz);
    let tangent = shadow.right_tangent.w;
    let near = shadow.forward_near.w;
    let far = max(source.position_radius.w, 0.1);
    let high = shadow.layers_size_blur.z > 0.0;
    let texel = 1.0 / abs(shadow.layers_size_blur.z);
    let blur = shadow.layers_size_blur.w;
    let v = light_to_surface * axes;
    let single = shadow.layers.y < 0.0;
    let along = select(max(abs(v.x), max(abs(v.y), abs(v.z))), v.z, single);
    // The footprint of a texel there, or of the blur if that's wider.
    let footprint = 2.0 * tangent * max(along, near) * max(texel, blur * 0.5);
    let moved = v + (n * axes) * footprint * (0.75 + 1.75 * (1.0 - saturate(cosine)));
    var at = vec4f(moved, 0.0);
    if (!single) {
        at = local_shadow_face(moved);
    }
    let depth = at.z - footprint;
    if (depth <= near) {
        return 1.0;
    }
    let face = u32(at.w);
    var layer = shadow.layers_size_blur[face & 1u];
    if (face < 4u) {
        layer = shadow.layers[face];
    }
    // No map behind a spot, where it doesn't shine.
    if (layer < 0.0) {
        return 1.0;
    }
    let index = i32(layer + 0.5);
    let uv = vec2f(at.x, -at.y) / (at.z * tangent) * 0.5 + 0.5;
    let reference = far / (far - near) * (1.0 - near / depth);
    var sum = 0.0;
    if (blur <= texel * 0.5) {
        for (var i = 0u; i < 4u; i++) {
            let corner = vec2f(f32(i & 1u), f32(i >> 1u)) - 0.5;
            sum += local_shadow_tap(uv + corner * texel, index, reference, high);
        }
        sum *= 0.25;
    } else {
        let angle = 6.2831853 * fract(52.9829189 * fract(dot(floor(local_pixel), vec2f(0.06711056, 0.00583715))));
        var turned = vec2f(cos(angle), sin(angle)) * blur;
        for (var ring = 0u; ring < 3u; ring++) {
            sum += local_shadow_tap(uv + turned, index, reference, high);
            sum += local_shadow_tap(uv + vec2f(-turned.y, turned.x) * 0.5, index, reference, high);
            sum += local_shadow_tap(uv + vec2f(turned.y, -turned.x) * 0.25, index, reference, high);
            // An eighth and a quarter round, and in to 0.77 of it, then 0.44.
            turned = vec2f(-turned.x - turned.y, turned.x - turned.y) * (0.70710678 * select(0.77, 0.5714, ring == 1u));
        }
        sum /= 9.0;
    }
    return mix(1.0, sum, shadow.up_strength.w);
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
// the fade began on the fades' clock (clock.y) and which way, 1 in, -1 out, 0 none.
fn lod_fade_keeps(pixel: vec2f, fade: vec2f) -> bool {
    if (abs(fade.y) < 0.5) {
        return true;
    }
    let t = saturate((light.clock.y - fade.x) / LOD_FADE_SECONDS);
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
