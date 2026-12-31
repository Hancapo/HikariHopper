// GTA V's lighting over Scene/light.hlsl: its LOD lights, its local lights as its deferred passes light them (with their
// projected textures), its artificial ambient and interior rooms, its reflection, its foliage's scatter depth, its water's
// maps, and gta_lit, which puts them together. Put after Scene/light.hlsl (GtaLighting.cs binds its part of group 2).

// GTA V's block of the light's game vectors (Scene/light.hlsl's light.game, GtaLighting.WriteLight), from its start.
static const uint GTA_LIGHT = 0u;

// The timecycle's ambient occlusion multipliers: the props' (light_amb_occ_mult_prop), the vehicles'
// (light_amb_occ_mult_veh) and the peds' (light_amb_occ_mult_ped); then the peds' rim light's (light_ped_rim_mult).
float4 gta_occlusion()
{
    return light.game[GTA_LIGHT];
}

// The ocean's specular intensity (water_specular_intensity) and the timecycle's water_foglight; then how much the
// weather's ripples and its static bumps bend the ocean, nought where its materials say.
float4 gta_water_light()
{
    return light.game[GTA_LIGHT + 1u];
}

// The artificial ambient outside interiors, its down light and its base, as the natural ambient's
// (light_artificial_ext_*); with the timecycle's light_ambient_bake_ramp (gBakeAdjust) in the down light's w, and in
// the base's what the game's alpha pass keeps of the directional light (one less cloud_shadow_opacity).
float4 gta_artificial_down()
{
    return light.game[GTA_LIGHT + 2u];
}

float4 gta_artificial_up()
{
    return light.game[GTA_LIGHT + 3u];
}

// The view the water's reflection is drawn from, the scene's mirrored in the water's plane, from origin-relative
// positions to clip space (GtaLighting.WaterReflection.cs).
float4x4 gta_water_reflection()
{
    return float4x4(light.game[GTA_LIGHT + 4u], light.game[GTA_LIGHT + 5u], light.game[GTA_LIGHT + 6u],
        light.game[GTA_LIGHT + 7u]);
}

// The water waves' square (GtaLighting.WaterWaves.cs): its corner on the map, how far their slope pushes the water
// sideways, and whether they're simulated this frame.
float4 gta_water_window()
{
    return light.game[GTA_LIGHT + 8u];
}

// The artificial ambient inside interiors (light_artificial_int_*), as the one outside: the rooms' the camera is in or
// sees, by their timecycle modifiers.
float3 gta_interior_down()
{
    return light.game[GTA_LIGHT + 9u].rgb;
}

float3 gta_interior_up()
{
    return light.game[GTA_LIGHT + 10u].rgb;
}

// GTA V's LOD lights in a world (ViewportRenderer.LocalLights.cs, GtaLodLightSelection): at most 6144 as LocalLights,
// and the clusters of the view (GtaLodLightFrame: 64 by 36 tiles of the screen, 20 slices along the view) as a list of each
// one's: its first light's place and how many, then the places.
ByteAddressBuffer lod_lights : register(t11, space3);
ByteAddressBuffer lod_light_tiles : register(t12, space3);

// Where the cluster holding the pixel being shaded starts in lod_light_tiles: its slice by the depth along the view of
// where it is (local_place, from the camera in a world), the first to 2 m, the rest further by a factor each to 12 km.
uint lod_light_cluster()
{
    uint2 cell = min((uint2)(local_pixel / max(scene.viewport.zw, (float2)1.0) * float2(64.0, 36.0)), uint2(63u, 35u));
    float depth = dot(local_place, scene.forward.xyz);
    uint slice = 0u;
    if (depth >= 2.0) {
        slice = min(1u + uint(floor(log(depth / 2.0) * (19.0 / log(6000.0)))), 19u);
    }
    return ((slice * 36u + cell.y) * 64u + cell.x) * 2u;
}

// What GTA V's water reflects: its sky and clouds, drawn from the mirrored view (gta_water_reflection()).
Texture2D<float4> water_reflection_map : register(t13, space3);
// GTA V's water ripples, simulated each frame (Gta5/water_ripples.hlsl): the bump all its water reads.
Texture2D<float4> water_ripple_map : register(t14, space3);
// GTA V's water waves' heights over their square, simulated each frame (Gta5/water_waves.hlsl).
Texture2D<float4> water_wave_heights : register(t15, space3);
// The foam the waves raise over their square, which the water and the shore's foam read (Gta5/water_wet.hlsl).
Texture2D<float4> water_wave_foam : register(t16, space3);
// GTA V's lights' projected textures in use, one a layer (GtaLighting.LightTextures.cs), read clamped at their top mip.
Texture2DArray<float4> light_textures : register(t17, space3);
static const SamplerState light_texture_sampler = samplers[samplerIndices2[18]];

// Sets the interior room the point being shaded is in (Scene/light.hlsl's shaded_room), from its fragment entry point.
void use_room(float4 room)
{
    shaded_room = room;
}

// The natural and artificial ambient scales of what's being shaded in an interior, for the shaders that don't take its
// placement's (World/world_instances.hlsl's instance_ambient_scales): one each outside interiors.
float2 room_scales()
{
    return (shaded_room.w > 0.5 ? shaded_room.xy : (float2)1.0);
}

// GTA V's LOD lights (its LOD-light renderer's instanced light volumes, checked against Enhanced's): as the local lights
// fall off and turn, diffuse only (they have no specular), by what the fresnel leaves; none inside an interior.
float3 gta_lod_lights(float3 albedo, float kept, float3 normal)
{
    if (!local_lights_on || shaded_room.w > 0.5) {
        return (float3)0.0;
    }
    uint tile = lod_light_cluster();
    uint first = lod_light_tiles.Load<uint>(tile * 4);
    uint count = lod_light_tiles.Load<uint>((tile + 1u) * 4);
    float3 radiance = (float3)0.0;
    for (uint i = 0u; i < count; i++) {
        LocalLight source = lod_lights.Load<LocalLight>((lod_light_tiles.Load<uint>((first + i) * 4)) * sizeof(LocalLight));
        float3 delta = local_light_point(source) - local_place;
        float distance2 = dot(delta, delta);
        float radius = source.position_radius.w;
        float a = saturate(1.0 - distance2 / max(radius * radius, 1e-6));
        if (a <= 0.0) { continue; }
        float k = max(source.outer_falloff.y, 1e-6);
        float attenuation = a / ((1.0 - k) * a + k);
        float3 to_light = delta * rsqrt(max(distance2, 1e-8));
        if (source.colour_type.w > 0.5 && source.colour_type.w < 1.5) {
            float cosine = dot(to_light, -source.direction_inner.xyz);
            float inner = source.direction_inner.w;
            float outer = source.outer_falloff.x;
            attenuation *= saturate((cosine - outer) / max(inner - outer, 1e-6));
        }
        if (attenuation < 1e-6) { continue; }
        radiance += source.colour_type.rgb * attenuation * saturate(dot(normal, to_light)) * albedo * kept;
    }
    return radiance;
}

float3 local_lights_by(float3 albedo, float kept, float spec, float exponent, float fresnel_value, float3 normal, float3 view, float glass_alpha);

// GTA's local lights over what a deferred shader wrote, as PS_pointCM_standard and PS_spotCM_standard light it (in
// Enhanced's programs, Legacy's alike), without their occlusion and contact shadows:
//   - Falloff: a = saturate(1 - d^2 / r^2), shaped by a / ((1 - k) a + k), Schlick's stand-in for a^k with k the light's
//     falloff exponent.
//   - A spot's cone: linear from its outer cosine to its inner one (gLightConeScale and gLightConeOffset).
//   - A capsule (PS_capsule's): lit from the nearest point of its segment, along its direction, its middle at its
//     position.
//   - Its shadow, where its flags have it cast one (Scene/light.hlsl's local_shadow).
//   - Then the directional pass's own arithmetic: the diffuse less what the surface reflects, normalised Blinn-Phong.
float3 gta_local_lights(float3 albedo, float kept, float spec, float exponent, float fresnel_value, float3 normal, float3 view)
{
    return local_lights_by(albedo, kept, spec, exponent, fresnel_value, normal, view, -1.0);
}

// The local lights as the forward glass takes them (USE_GLASS_LIGHTING): each light's cosine from |N.L| towards N.L by
// the glass's alpha, so a clear pane is lit from either side.
float3 gta_local_lights_glass(float3 albedo, float kept, float spec, float exponent, float fresnel_value, float3 normal, float3 view, float alpha)
{
    return local_lights_by(albedo, kept, spec, exponent, fresnel_value, normal, view, saturate(alpha));
}

// What a light's projected texture lets through towards a point, from the light to it (PS_spot's and PS_point's
// textured passes): across a spot's cone, to its outer angle's edge; round a point light as a paraboloid about its
// direction; turned by its tangent, the texture's colour squared as the game takes diffuse colours.
float3 projected_light(LocalLight source, float3 light_to_surface)
{
    float3 direction = source.direction_inner.xyz;
    float3 tangent = source.tangent_texture.xyz;
    float3 uv = float3(dot(cross(-direction, tangent), light_to_surface), dot(tangent, light_to_surface), dot(-direction, light_to_surface));
    float2 at = (float2)0;
    if (source.colour_type.w > 0.5) {
        float outer = source.outer_falloff.x;
        float t = outer / sqrt(max(1.0 - outer * outer, 1e-8));
        at = saturate(uv.xy * (0.5 * t / uv.z) + 0.5);
    } else {
        float distance = length(light_to_surface);
        at = uv.xy / max(distance - uv.z, 1e-6) * 0.5 + 0.5;
    }
    int layer = int(source.tangent_texture.w + 0.5) - 1;
    float3 texel = light_textures.SampleLevel(light_texture_sampler, float3(at, layer), 0.0).rgb;
    return texel * texel;
}

// Either: the glass's alpha, or below nought for the cosine as it is.
float3 local_lights_by(float3 albedo, float kept, float spec, float exponent, float fresnel_value, float3 normal, float3 view, float glass_alpha)
{
    uint2 list = local_light_list();
    float3 radiance = (float3)0.0;
    for (uint i = 0u; i < list.y; i++) {
        {
            LocalLight source = local_lights.Load<LocalLight>((local_light_tiles.Load<uint>((list.x + i) * 4)) * sizeof(LocalLight));
            // GTA V's rules (the deferred lights' programs): an interior's lights light only what's inside it, the
            // outside's only what's out; one kept off see-through surfaces doesn't light the glass; and a light lights
            // only the front of its culling plane.
            uint flags = uint(source.flags_specular.x);
            bool inside = shaded_room.w > 0.5;
            if (((flags & LOCAL_LIGHT_INTERIOR_ONLY) != 0u && !inside) || ((flags & LOCAL_LIGHT_EXTERIOR_ONLY) != 0u && inside)
                || ((flags & LOCAL_LIGHT_NO_ALPHA) != 0u && glass_alpha >= 0.0)) {
                continue;
            }
            if (any(source.cull_plane != (float4)0.0) && dot(float4(local_place, 1.0), source.cull_plane) < 0.0) { continue; }
            float3 delta = local_light_point(source) - local_place;
            float distance2 = dot(delta, delta);
            float radius = source.position_radius.w;
            float a = saturate(1.0 - distance2 / max(radius * radius, 1e-6));
            if (a <= 0.0) { continue; }
            float k = max(source.outer_falloff.y, 1e-3);
            float attenuation = a / ((1.0 - k) * a + k);
            float3 to_light = delta * rsqrt(max(distance2, 1e-8));
            if (source.colour_type.w > 0.5 && source.colour_type.w < 1.5) {
                float cosine = dot(to_light, -source.direction_inner.xyz);
                float inner = source.direction_inner.w;
                float outer = source.outer_falloff.x;
                attenuation *= saturate((cosine - outer) / max(inner - outer, 1e-4));
            }
            if (attenuation < 1e-6) { continue; }
            float3 half_vector = normalize(to_light + view);
            float cosine = dot(normal, to_light);
            float n_dot_l = saturate(cosine);
            if (glass_alpha >= 0.0) {
                n_dot_l = abs(cosine) + glass_alpha * (n_dot_l - abs(cosine));
            }
            if (n_dot_l <= 0.0) { continue; }
            attenuation *= local_shadow(source, -delta, normal, abs(cosine));
            if (attenuation < 1e-6) { continue; }
            float h_dot_l = saturate(dot(half_vector, to_light));
            float n_dot_h = saturate(dot(normal, half_vector));
            // Its specular as far as its specular fade leaves it; none for a light without one.
            float specular = ((flags & LOCAL_LIGHT_NO_SPECULAR) != 0u ? 0.0 : source.flags_specular.y);
            float highlight = (exponent + 2.0) / 8.0 * pow(n_dot_h + 1e-8, exponent) * fresnel(fresnel_value, h_dot_l) * specular;
            // A light made from the sun takes the directional light's colour.
            float3 colour = ((flags & LOCAL_LIGHT_FROM_SUN) != 0u ? source.colour_type.rgb * light.sun_colour.rgb : source.colour_type.rgb);
            if (source.tangent_texture.w > 0.5) {
                colour *= projected_light(source, -delta);
            }
            radiance += colour * attenuation * n_dot_l * (albedo * kept + (float3)(spec * highlight));
        }
    }
    return radiance;
}

// PS_directional_ambient's artificial ambient for this normal, its base and its down light as the natural one's: the
// interiors', or the one outside them (the game tells them apart by a stencil bit its interiors set).
float3 gta_artificial_ambient(float3 n)
{
    float h = ambient_down_share(n);
    if (shaded_room.w > 0.5) {
        return gta_interior_up() + gta_interior_down() * h;
    }
    return gta_artificial_up().rgb + gta_artificial_down().rgb * h;
}

// How deep under the sun's first caster a point is, as the game's PS_directional_scatter measures it for its foliage's
// scatter: the point pulled 0.073 m back along its normal, its depth in the cascade it falls in against the mean of the
// four texels around it, in the cascade's depth (0 to 1). Nought without shadows, or outside every cascade.
float tree_scatter_depth(float3 p, float3 n)
{
    if (light.shadow_parameters.w < 0.5) {
        return 0.0;
    }
    float3 shrunk = p - 0.073 * n;
    float distance = (mul(float4(shrunk, 1.0), scene.view_projection)).w;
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
    float4 clip = mul(float4(shrunk, 1.0), light.shadow[cascade]);
    float3 uvz = float3(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5, clip.z);
    if (any(uvz.xy <= (float2)0.0) || any(uvz.xy >= (float2)1.0) || uvz.z >= 1.0 || uvz.z <= 0.0) {
        return 0.0;
    }
    int size = int(light.shadow_parameters.z);
    int2 texel = clamp((int2)(uvz.xy * light.shadow_parameters.z), (int2)1, (int2)(size - 2));
    int layer = int(cascade);
    float mean = 0.25 * (shadow_map.Load(int4(texel - int2(1, 0), layer, 0)) + shadow_map.Load(int4(texel + int2(1, 0), layer, 0))
        + shadow_map.Load(int4(texel - int2(0, 1), layer, 0)) + shadow_map.Load(int4(texel + int2(0, 1), layer, 0)));
    return abs(uvz.z - mean);
}

// PS_directional_ambient's reflection: the map in the reflected direction, at a mip chosen by gloss (the specular
// exponent over 1500) with the game's curve, times what the surface reflects at this angle (fresnel times specular
// intensity), and an energy term that runs from 1/pi for dull surfaces to one for glossy ones (the exponent over 563).
// The caller scales it by the greater of the natural and artificial ambient scales, as the game does.
float3 gta_reflection(float3 normal, float3 view, float exponent, float reflected_share)
{
    float3 direction = reflect(-view, normal);
    float rough = 1.0 - saturate(exponent / 1500.0);
    float mips = light.reflection.x;
    float level = (rough * mips < mips - 5.0 ? rough * mips - 5.0 : rough * rough * 5.0 + mips - 5.0);
    float3 environment = reflection_map.SampleLevel(reflection_sampler, paraboloid_uv(direction), max(level, 0.0)).rgb;
    // Inside an interior the game's reflection map, drawn from the camera, holds the room; the viewer's holds only the
    // sky, so a room reflects its own artificial ambient in its place.
    if (shaded_room.w > 0.5) {
        environment = gta_artificial_ambient(direction);
    }
    float energy = 0.31830987 + 0.68169010 * saturate(exponent / 563.0);
    return environment * reflected_share * energy;
}

// GTA's directional pass (PS_directional_just_dir) and the core of its ambient one (PS_directional_ambient) over what
// a deferred shader wrote to its G-buffer: albedo as stored (gamma 2, squared here as the passes read it), normal,
// specular intensity, power and fresnel, and the ambient scale. The game's lighting has no 1/pi.
float3 gta_lit(float3 stored, float3 normal, float3 view, float intensity, float power, float fresnel_value, float ambient_scale, float shadow, float reflection_scale, float artificial_scale)
{
    float3 to_light = normalize(light.sun_direction.xyz);
    float3 albedo = stored * stored;
    float spec = saturate(intensity);
    // GTA's exponent from the stored power: three times it up to 500, steeply beyond. The G-buffer is 8-bit and holds
    // the square root of the power over 512, so no power goes past 512.
    float p = clamp(power, 0.0, 512.0);
    float exponent = 3.0 * min(p, 500.0) + 558.0 * max(0.0, p - 500.0);

    float3 half_vector = normalize(to_light + view);
    float n_dot_l = saturate(dot(normal, to_light));
    float n_dot_v = saturate(dot(normal, view));
    float h_dot_l = saturate(dot(half_vector, to_light));
    float n_dot_h = saturate(dot(normal, half_vector) + 1e-8);

    // Diffuse loses what the surface reflects at this angle; specular is normalised Blinn-Phong.
    float kept = 1.0 - fresnel(fresnel_value, n_dot_v) * spec;
    float highlight = (exponent + 2.0) / 8.0 * pow(n_dot_h, exponent + 1e-8) * fresnel(fresnel_value, h_dot_l);
    float3 sun = light.sun_colour.rgb * shadow * (albedo * kept * n_dot_l + (float3)(n_dot_l * spec * highlight));

    // Ambient: the timecycle's natural and directional ambient for this normal, by the ambient scale, and its
    // artificial ambient by the artificial scale (what the vertex green stores).
    float3 ambient = albedo * kept * (timecycle_ambient(normal) * ambient_scale + gta_artificial_ambient(normal) * artificial_scale);
    // Its vertex occlusion is in the ambient scales already.
    occludable(ambient, 1.0, normal, albedo);

    // Reflection: what the surface reflects (the share the diffuse loses), by the greater of the natural and artificial
    // ambient scales, and by the scale the G-buffer's last channel holds (one for all but peds, whose deferred shaders
    // write their own).
    float3 reflection = gta_reflection(normal, view, exponent, 1.0 - kept) * max(ambient_scale, artificial_scale) * reflection_scale;

    // The local lights, lit as the sun is, after their falloff; and GTA V's LOD lights in a world.
    float3 local = gta_local_lights(albedo, kept, spec, exponent, fresnel_value, normal, view) + gta_lod_lights(albedo, kept, normal);
    return sun + ambient + reflection + local;
}

// What the water reflects in a direction: where that direction meets the water reflection, drawn from the mirrored view,
// projected as the game projects it (with no position, w nought).
float3 water_reflected(float3 direction)
{
    float4 clip = mul(float4(direction, 0.0), gta_water_reflection());
    float2 uv = clip.xy / max(clip.w, 1e-6) * float2(0.5, -0.5) + 0.5;
    return water_reflection_map.SampleLevel(reflection_sampler, uv, 0.0).rgb;
}
