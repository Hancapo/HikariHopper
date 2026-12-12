// The light drawables are shaded with, shared by Gta5/surface.wgsl, Scene/ground_shadow.wgsl, Post/bloom.wgsl and Post/tonemap.wgsl:
// GTA V's timecycle light at the viewer's time of day (Timecycle.cs), the exposure, bloom and filmic curve its
// post-process settles on, the directional light's shadow map, the reflection map (Scene/reflection_map.wgsl), and the local
// lights. Put after Scene/scene.wgsl, as group 2.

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

// GTA V's LOD lights in a world (ViewportRenderer.LocalLights.cs, GtaLodLightSelection): at most 6144 as LocalLights,
// and the clusters of the view (GtaLodLightFrame: 64 by 36 tiles of the screen, 20 slices along the view) as a list of each
// one's: its first light's place and how many, then the places.
@group(2) @binding(11) var<storage, read> lod_lights: array<LocalLight, 6144>;
@group(2) @binding(12) var<storage, read> lod_light_tiles: array<u32, 616448>;

// Where the cluster holding the pixel being shaded starts in lod_light_tiles: its slice by the depth along the view of
// where it is (local_place, from the camera in a world), the first to 2 m, the rest further by a factor each to 12 km.
fn lod_light_cluster() -> u32 {
    let cell = min(vec2u(local_pixel / max(scene.viewport.zw, vec2f(1.0)) * vec2f(64.0, 36.0)), vec2u(63u, 35u));
    let depth = dot(local_place, scene.forward.xyz);
    var slice = 0u;
    if (depth >= 2.0) {
        slice = min(1u + u32(floor(log(depth / 2.0) * (19.0 / log(6000.0)))), 19u);
    }
    return ((slice * 36u + cell.y) * 64u + cell.x) * 2u;
}

// The scene behind the water, copied before water is drawn (ViewportRenderer.WaterBackground.cs): its colour and its depth.
@group(2) @binding(7) var water_background: texture_2d<f32>;
@group(2) @binding(8) var water_depth: texture_depth_2d;
// What GTA V's water reflects: its sky and clouds, drawn from the mirrored view (light.water_reflection).
@group(2) @binding(13) var water_reflection_map: texture_2d<f32>;
// GTA V's water ripples, simulated each frame (Gta5/water_ripples.wgsl): the bump all its water reads.
@group(2) @binding(14) var water_ripple_map: texture_2d<f32>;
// GTA V's water waves' heights over their square, simulated each frame (Gta5/water_waves.wgsl).
@group(2) @binding(15) var water_wave_heights: texture_2d<f32>;
// The foam the waves raise over their square, which the water and the shore's foam read (Gta5/water_wet.wgsl).
@group(2) @binding(16) var water_wave_foam: texture_2d<f32>;
// GTA V's lights' projected textures in use, one a layer (GtaLighting.LightTextures.cs), read clamped at their top mip.
@group(2) @binding(17) var light_textures: texture_2d_array<f32>;
@group(2) @binding(18) var light_texture_sampler: sampler;

// Set by a fragment entry point that takes the local lights: the pixel and the point being shaded, relative to the
// scene's origin. Left off where the screen's tiles don't apply (the reflection map).
var<private> local_lights_on: bool = false;

// The interior room the point being shaded is in (World/world_instances.wgsl's instance_room), set by its fragment entry
// point: nought outside, and in the viewer.
var<private> shaded_room: vec4f = vec4f(0.0);

fn use_room(room: vec4f) {
    shaded_room = room;
}

// A colour packed a byte a channel over 0 to 4 (InteriorAmbient.Pack).
fn unpack_ambient(packed: f32) -> vec3f {
    let bits = u32(packed + 0.5);
    return vec3f(f32(bits & 255u), f32((bits >> 8u) & 255u), f32((bits >> 16u) & 255u)) * (4.0 / 255.0);
}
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

// GTA's local lights over what a deferred shader wrote, as PS_pointCM_standard and PS_spotCM_standard light it (in
// Enhanced's programs, Legacy's alike), without their shadows, occlusion and contact shadows:
//   - Falloff: a = saturate(1 - d^2 / r^2), shaped by a / ((1 - k) a + k), Schlick's stand-in for a^k with k the light's
//     falloff exponent.
//   - A spot's cone: linear from its outer cosine to its inner one (gLightConeScale and gLightConeOffset).
//   - A capsule (PS_capsule's): lit from the nearest point of its segment, along its direction, its middle at its
//     position.
//   - Then the directional pass's own arithmetic: the diffuse less what the surface reflects, normalised Blinn-Phong.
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

// GTA V's LOD lights (its LOD-light renderer's instanced light volumes, checked against Enhanced's): as the local lights
// fall off and turn, diffuse only (they have no specular), by what the fresnel leaves; none inside an interior.
fn gta_lod_lights(albedo: vec3f, kept: f32, normal: vec3f) -> vec3f {
    if (!local_lights_on || shaded_room.w > 0.5) {
        return vec3f(0.0);
    }
    let tile = lod_light_cluster();
    let first = lod_light_tiles[tile];
    let count = lod_light_tiles[tile + 1u];
    var radiance = vec3f(0.0);
    for (var i = 0u; i < count; i++) {
        let source = lod_lights[lod_light_tiles[first + i]];
        let delta = local_light_point(source) - local_place;
        let distance2 = dot(delta, delta);
        let radius = source.position_radius.w;
        let a = saturate(1.0 - distance2 / max(radius * radius, 1e-6));
        if (a <= 0.0) { continue; }
        let k = max(source.outer_falloff.y, 1e-6);
        var attenuation = a / ((1.0 - k) * a + k);
        let to_light = delta * inverseSqrt(max(distance2, 1e-8));
        if (source.colour_type.w > 0.5 && source.colour_type.w < 1.5) {
            let cosine = dot(to_light, -source.direction_inner.xyz);
            let inner = source.direction_inner.w;
            let outer = source.outer_falloff.x;
            attenuation *= saturate((cosine - outer) / max(inner - outer, 1e-6));
        }
        if (attenuation < 1e-6) { continue; }
        radiance += source.colour_type.rgb * attenuation * saturate(dot(normal, to_light)) * albedo * kept;
    }
    return radiance;
}

fn gta_local_lights(albedo: vec3f, kept: f32, spec: f32, exponent: f32, fresnel_value: f32, normal: vec3f, view: vec3f) -> vec3f {
    return local_lights_by(albedo, kept, spec, exponent, fresnel_value, normal, view, -1.0);
}

// The local lights as the forward glass takes them (USE_GLASS_LIGHTING): each light's cosine from |N.L| towards N.L by
// the glass's alpha, so a clear pane is lit from either side.
fn gta_local_lights_glass(albedo: vec3f, kept: f32, spec: f32, exponent: f32, fresnel_value: f32, normal: vec3f, view: vec3f,
    alpha: f32) -> vec3f {
    return local_lights_by(albedo, kept, spec, exponent, fresnel_value, normal, view, saturate(alpha));
}

// What a light's projected texture lets through towards a point, from the light to it (PS_spot's and PS_point's
// textured passes): across a spot's cone, to its outer angle's edge; round a point light as a paraboloid about its
// direction; turned by its tangent, the texture's colour squared as the game takes diffuse colours.
fn projected_light(source: LocalLight, light_to_surface: vec3f) -> vec3f {
    let direction = source.direction_inner.xyz;
    let tangent = source.tangent_texture.xyz;
    var uv = vec3f(dot(cross(-direction, tangent), light_to_surface), dot(tangent, light_to_surface), dot(-direction, light_to_surface));
    var at: vec2f;
    if (source.colour_type.w > 0.5) {
        let outer = source.outer_falloff.x;
        let t = outer / sqrt(max(1.0 - outer * outer, 1e-8));
        at = saturate(uv.xy * (0.5 * t / uv.z) + 0.5);
    } else {
        let distance = length(light_to_surface);
        at = uv.xy / max(distance - uv.z, 1e-6) * 0.5 + 0.5;
    }
    let layer = i32(source.tangent_texture.w + 0.5) - 1;
    let texel = textureSampleLevel(light_textures, light_texture_sampler, at, layer, 0.0).rgb;
    return texel * texel;
}

// Either: the glass's alpha, or below nought for the cosine as it is.
fn local_lights_by(albedo: vec3f, kept: f32, spec: f32, exponent: f32, fresnel_value: f32, normal: vec3f, view: vec3f,
    glass_alpha: f32) -> vec3f {
    let list = local_light_list();
    var radiance = vec3f(0.0);
    for (var i = 0u; i < list.y; i++) {
        {
            let source = local_lights[local_light_tiles[list.x + i]];
            // GTA V's rules (the deferred lights' programs): an interior's lights light only what's inside it, the
            // outside's only what's out; one kept off see-through surfaces doesn't light the glass; and a light lights
            // only the front of its culling plane.
            let flags = u32(source.flags_specular.x);
            let inside = shaded_room.w > 0.5;
            if (((flags & LOCAL_LIGHT_INTERIOR_ONLY) != 0u && !inside) || ((flags & LOCAL_LIGHT_EXTERIOR_ONLY) != 0u && inside)
                || ((flags & LOCAL_LIGHT_NO_ALPHA) != 0u && glass_alpha >= 0.0)) {
                continue;
            }
            if (any(source.cull_plane != vec4f(0.0)) && dot(vec4f(local_place, 1.0), source.cull_plane) < 0.0) { continue; }
            let delta = local_light_point(source) - local_place;
            let distance2 = dot(delta, delta);
            let radius = source.position_radius.w;
            let a = saturate(1.0 - distance2 / max(radius * radius, 1e-6));
            if (a <= 0.0) { continue; }
            let k = max(source.outer_falloff.y, 1e-3);
            var attenuation = a / ((1.0 - k) * a + k);
            let to_light = delta * inverseSqrt(max(distance2, 1e-8));
            if (source.colour_type.w > 0.5 && source.colour_type.w < 1.5) {
                let cosine = dot(to_light, -source.direction_inner.xyz);
                let inner = source.direction_inner.w;
                let outer = source.outer_falloff.x;
                attenuation *= saturate((cosine - outer) / max(inner - outer, 1e-4));
            }
            if (attenuation < 1e-6) { continue; }
            let half_vector = normalize(to_light + view);
            let cosine = dot(normal, to_light);
            var n_dot_l = saturate(cosine);
            if (glass_alpha >= 0.0) {
                n_dot_l = abs(cosine) + glass_alpha * (n_dot_l - abs(cosine));
            }
            let h_dot_l = saturate(dot(half_vector, to_light));
            let n_dot_h = saturate(dot(normal, half_vector));
            // Its specular as far as its specular fade leaves it; none for a light without one.
            let specular = select(source.flags_specular.y, 0.0, (flags & LOCAL_LIGHT_NO_SPECULAR) != 0u);
            let highlight = (exponent + 2.0) / 8.0 * pow(n_dot_h + 1e-8, exponent) * fresnel(fresnel_value, h_dot_l) * specular;
            // A light made from the sun takes the directional light's colour.
            var colour = select(source.colour_type.rgb, source.colour_type.rgb * light.sun_colour.rgb, (flags & LOCAL_LIGHT_FROM_SUN) != 0u);
            if (source.tangent_texture.w > 0.5) {
                colour *= projected_light(source, -delta);
            }
            radiance += colour * attenuation * n_dot_l * (albedo * kept + vec3f(spec * highlight));
        }
    }
    return radiance;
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
fn gta_ambient(n: vec3f) -> vec3f {
    // An interior room keeps only so much of the natural ambient.
    let room_natural = select(1.0, shaded_room.z, shaded_room.w > 0.5);
    let natural = (light.natural_up.rgb + light.natural_down.rgb * ambient_down_share(n)) * room_natural;
    let directional = light.directional_ambient.rgb * saturate(dot(light.directional_ambient_direction.xyz, n));
    return natural + directional;
}

// PS_directional_ambient's artificial ambient for this normal, its base and its down light as the natural one's: an
// interior room's own (its timecycle modifiers'), or the weather's outside interiors (the game tells them apart by a
// stencil bit its interiors set).
fn gta_artificial_ambient(n: vec3f) -> vec3f {
    let h = ambient_down_share(n);
    if (shaded_room.w > 0.5) {
        return unpack_ambient(shaded_room.y) + unpack_ambient(shaded_room.x) * h;
    }
    return light.artificial_up.rgb + light.artificial_down.rgb * h;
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

// How deep under the sun's first caster a point is, as the game's PS_directional_scatter measures it for its foliage's
// scatter: the point pulled 0.073 m back along its normal, its depth in the cascade it falls in against the mean of the
// four texels around it, in the cascade's depth (0 to 1). Nought without shadows, or outside every cascade.
fn tree_scatter_depth(p: vec3f, n: vec3f) -> f32 {
    if (light.shadow_parameters.w < 0.5) {
        return 0.0;
    }
    let shrunk = p - 0.073 * n;
    let distance = (scene.view_projection * vec4f(shrunk, 1.0)).w;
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
    let clip = light.shadow[cascade] * vec4f(shrunk, 1.0);
    let uvz = vec3f(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5, clip.z);
    if (any(uvz.xy <= vec2f(0.0)) || any(uvz.xy >= vec2f(1.0)) || uvz.z >= 1.0 || uvz.z <= 0.0) {
        return 0.0;
    }
    let size = i32(light.shadow_parameters.z);
    let texel = clamp(vec2i(uvz.xy * light.shadow_parameters.z), vec2i(1), vec2i(size - 2));
    let layer = i32(cascade);
    let mean = 0.25 * (textureLoad(shadow_map, texel - vec2i(1, 0), layer, 0) + textureLoad(shadow_map, texel + vec2i(1, 0), layer, 0)
        + textureLoad(shadow_map, texel - vec2i(0, 1), layer, 0) + textureLoad(shadow_map, texel + vec2i(0, 1), layer, 0));
    return abs(uvz.z - mean);
}

// Where PS_directional_ambient looks a direction up in the reflection map: a dual paraboloid, the upper hemisphere on
// the right half of the map and the lower on the left.
fn paraboloid_uv(r: vec3f) -> vec2f {
    let p = r.xy / (abs(r.z) + 1.0);
    let u = select(0.25 - 0.25 * p.x, 0.75 + 0.25 * p.x, r.z > 0.0);
    return vec2f(u, 0.5 - 0.5 * p.y);
}

// PS_directional_ambient's reflection: the map in the reflected direction, at a mip chosen by gloss (the specular
// exponent over 1500) with the game's curve, times what the surface reflects at this angle (fresnel times specular
// intensity), and an energy term that runs from 1/pi for dull surfaces to one for glossy ones (the exponent over 563).
// The caller scales it by the greater of the natural and artificial ambient scales, as the game does.
fn gta_reflection(normal: vec3f, view: vec3f, exponent: f32, reflected_share: f32) -> vec3f {
    let direction = reflect(-view, normal);
    let rough = 1.0 - saturate(exponent / 1500.0);
    let mips = light.reflection.x;
    let level = select(rough * rough * 5.0 + mips - 5.0, rough * mips - 5.0, rough * mips < mips - 5.0);
    var environment = textureSampleLevel(reflection_map, reflection_sampler, paraboloid_uv(direction), max(level, 0.0)).rgb;
    // Inside an interior the game's reflection map, drawn from the camera, holds the room; the viewer's holds only the
    // sky, so a room reflects its own artificial ambient in its place.
    if (shaded_room.w > 0.5) {
        environment = gta_artificial_ambient(direction);
    }
    let energy = 0.31830987 + 0.68169010 * saturate(exponent / 563.0);
    return environment * reflected_share * energy;
}

// Schlick's approximation as GTA writes it: the fresnel constant is how much of the light it lets through, so F0
// is one less it.
fn fresnel(fresnel_value: f32, cosine: f32) -> f32 {
    let m = 1.0 - cosine;
    let m2 = m * m;
    return (1.0 - fresnel_value) + fresnel_value * m * m2 * m2;
}

// GTA's directional pass (PS_directional_just_dir) and the core of its ambient one (PS_directional_ambient) over what
// a deferred shader wrote to its G-buffer: albedo as stored (gamma 2, squared here as the passes read it), normal,
// specular intensity, power and fresnel, and the ambient scale. The game's lighting has no 1/pi.
// What screen-space ambient occlusion (Post/ambient_occlusion.wgsl) takes back out of a world's solid surface: the ambient
// it was lit with and the occlusion already baked into that (one where the ambient holds it already); its normal, and its
// albedo's luminance (nought where there's nothing to take out).
var<private> occludable_ambient: vec4f = vec4f(0.0, 0.0, 0.0, 1.0);
var<private> occludable_normal: vec4f = vec4f(0.0);

fn occludable(ambient: vec3f, baked: f32, normal: vec3f, albedo: vec3f) {
    occludable_ambient = vec4f(ambient, baked);
    occludable_normal = vec4f(normal, max(dot(albedo, vec3f(0.2126, 0.7152, 0.0722)), 1e-4));
}

fn gta_lit(stored: vec3f, normal: vec3f, view: vec3f, intensity: f32, power: f32, fresnel_value: f32, ambient_scale: f32,
    shadow: f32, reflection_scale: f32, artificial_scale: f32) -> vec3f {
    let to_light = normalize(light.sun_direction.xyz);
    let albedo = stored * stored;
    let spec = saturate(intensity);
    // GTA's exponent from the stored power: three times it up to 500, steeply beyond. The G-buffer is 8-bit and holds
    // the square root of the power over 512, so no power goes past 512.
    let p = clamp(power, 0.0, 512.0);
    let exponent = 3.0 * min(p, 500.0) + 558.0 * max(0.0, p - 500.0);

    let half_vector = normalize(to_light + view);
    let n_dot_l = saturate(dot(normal, to_light));
    let n_dot_v = saturate(dot(normal, view));
    let h_dot_l = saturate(dot(half_vector, to_light));
    let n_dot_h = saturate(dot(normal, half_vector) + 1e-8);

    // Diffuse loses what the surface reflects at this angle; specular is normalised Blinn-Phong.
    let kept = 1.0 - fresnel(fresnel_value, n_dot_v) * spec;
    let highlight = (exponent + 2.0) / 8.0 * pow(n_dot_h, exponent + 1e-8) * fresnel(fresnel_value, h_dot_l);
    let sun = light.sun_colour.rgb * shadow * (albedo * kept * n_dot_l + vec3f(n_dot_l * spec * highlight));

    // Ambient: the timecycle's natural and directional ambient for this normal, by the ambient scale, and its
    // artificial ambient by the artificial scale (what the vertex green stores).
    let ambient = albedo * kept * (gta_ambient(normal) * ambient_scale + gta_artificial_ambient(normal) * artificial_scale);
    // Its vertex occlusion is in the ambient scales already.
    occludable(ambient, 1.0, normal, albedo);

    // Reflection: what the surface reflects (the share the diffuse loses), by the greater of the natural and artificial
    // ambient scales, and by the scale the G-buffer's last channel holds (one for all but peds, whose deferred shaders
    // write their own).
    let reflection = gta_reflection(normal, view, exponent, 1.0 - kept) * max(ambient_scale, artificial_scale) * reflection_scale;

    // The local lights, lit as the sun is, after their falloff; and GTA V's LOD lights in a world.
    let local = gta_local_lights(albedo, kept, spec, exponent, fresnel_value, normal, view) + gta_lod_lights(albedo, kept, normal);
    return sun + ambient + reflection + local;
}
