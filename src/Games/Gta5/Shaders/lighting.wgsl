// GTA V's lighting over Scene/light.wgsl: its LOD lights, its local lights as its deferred passes light them (with their
// projected textures), its artificial ambient and interior rooms, its reflection, its foliage's scatter depth, its water's
// maps, and gta_lit, which puts them together. Put after Scene/light.wgsl (GtaLighting.cs binds its part of group 2).

// GTA V's block of the light's game vectors (Scene/light.wgsl's light.game, GtaLighting.WriteLight), from its start.
const GTA_LIGHT: u32 = 0u;

// The timecycle's ambient occlusion multipliers: the props' (light_amb_occ_mult_prop), the vehicles'
// (light_amb_occ_mult_veh) and the peds' (light_amb_occ_mult_ped); then the peds' rim light's (light_ped_rim_mult).
fn gta_occlusion() -> vec4f {
    return light.game[GTA_LIGHT];
}

// The ocean's specular intensity (water_specular_intensity) and the timecycle's water_foglight.
fn gta_water_light() -> vec4f {
    return light.game[GTA_LIGHT + 1u];
}

// The artificial ambient outside interiors, its down light and its base, as the natural ambient's
// (light_artificial_ext_*); with the timecycle's light_ambient_bake_ramp (gBakeAdjust) in the down light's w, and in
// the base's what the game's alpha pass keeps of the directional light (one less cloud_shadow_opacity).
fn gta_artificial_down() -> vec4f {
    return light.game[GTA_LIGHT + 2u];
}

fn gta_artificial_up() -> vec4f {
    return light.game[GTA_LIGHT + 3u];
}

// The view the water's reflection is drawn from, the scene's mirrored in the water's plane, from origin-relative
// positions to clip space (GtaLighting.WaterReflection.cs).
fn gta_water_reflection() -> mat4x4f {
    return mat4x4f(light.game[GTA_LIGHT + 4u], light.game[GTA_LIGHT + 5u], light.game[GTA_LIGHT + 6u],
        light.game[GTA_LIGHT + 7u]);
}

// The water waves' square (GtaLighting.WaterWaves.cs): its corner on the map, how far their slope pushes the water
// sideways, and whether they're simulated this frame.
fn gta_water_window() -> vec4f {
    return light.game[GTA_LIGHT + 8u];
}

// The artificial ambient inside interiors (light_artificial_int_*), as the one outside: the rooms' the camera is in or
// sees, by their timecycle modifiers.
fn gta_interior_down() -> vec3f {
    return light.game[GTA_LIGHT + 9u].rgb;
}

fn gta_interior_up() -> vec3f {
    return light.game[GTA_LIGHT + 10u].rgb;
}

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

// What GTA V's water reflects: its sky and clouds, drawn from the mirrored view (gta_water_reflection()).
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

// Sets the interior room the point being shaded is in (Scene/light.wgsl's shaded_room), from its fragment entry point.
fn use_room(room: vec4f) {
    shaded_room = room;
}

// The natural and artificial ambient scales of what's being shaded in an interior, for the shaders that don't take its
// placement's (World/world_instances.wgsl's instance_ambient_scales): one each outside interiors.
fn room_scales() -> vec2f {
    return select(vec2f(1.0), shaded_room.xy, shaded_room.w > 0.5);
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

// GTA's local lights over what a deferred shader wrote, as PS_pointCM_standard and PS_spotCM_standard light it (in
// Enhanced's programs, Legacy's alike), without their occlusion and contact shadows:
//   - Falloff: a = saturate(1 - d^2 / r^2), shaped by a / ((1 - k) a + k), Schlick's stand-in for a^k with k the light's
//     falloff exponent.
//   - A spot's cone: linear from its outer cosine to its inner one (gLightConeScale and gLightConeOffset).
//   - A capsule (PS_capsule's): lit from the nearest point of its segment, along its direction, its middle at its
//     position.
//   - Its shadow, where its flags have it cast one (Scene/light.wgsl's local_shadow).
//   - Then the directional pass's own arithmetic: the diffuse less what the surface reflects, normalised Blinn-Phong.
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
            if (n_dot_l <= 0.0) { continue; }
            attenuation *= local_shadow(source, -delta, normal, abs(cosine));
            if (attenuation < 1e-6) { continue; }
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

// PS_directional_ambient's artificial ambient for this normal, its base and its down light as the natural one's: the
// interiors', or the one outside them (the game tells them apart by a stencil bit its interiors set).
fn gta_artificial_ambient(n: vec3f) -> vec3f {
    let h = ambient_down_share(n);
    if (shaded_room.w > 0.5) {
        return gta_interior_up() + gta_interior_down() * h;
    }
    return gta_artificial_up().rgb + gta_artificial_down().rgb * h;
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

// GTA's directional pass (PS_directional_just_dir) and the core of its ambient one (PS_directional_ambient) over what
// a deferred shader wrote to its G-buffer: albedo as stored (gamma 2, squared here as the passes read it), normal,
// specular intensity, power and fresnel, and the ambient scale. The game's lighting has no 1/pi.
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
    let ambient = albedo * kept * (timecycle_ambient(normal) * ambient_scale + gta_artificial_ambient(normal) * artificial_scale);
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

// What the water reflects in a direction: where that direction meets the water reflection, drawn from the mirrored view,
// projected as the game projects it (with no position, w nought).
fn water_reflected(direction: vec3f) -> vec3f {
    let clip = gta_water_reflection() * vec4f(direction, 0.0);
    let uv = clip.xy / max(clip.w, 1e-6) * vec2f(0.5, -0.5) + 0.5;
    return textureSampleLevel(water_reflection_map, reflection_sampler, uv, 0.0).rgb;
}
