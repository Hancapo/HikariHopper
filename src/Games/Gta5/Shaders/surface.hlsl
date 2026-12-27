// Drawables, shaded as GTA V shades them. Three families of the game's deferred pixel shaders are rebuilt here, each
// writing what the game writes to its G-buffer (albedo, normal, specular intensity, power and fresnel, ambient scales):
//   - PS_DeferredTextured: default, normal, spec, normal_spec, emissive, decal, _tnt, _detail and the rest;
//   - PS_DeferredVehicleTextured: vehicle paint, mesh, shuts, tyres, interiors and the rest;
//   - PS_DeferredPedTextured: the peds' skin and clothes (ped, _wrinkle, _emissiveÃ¢â‚¬Â¦), their diffuse-only parts
//     (ped_defaultÃ¢â‚¬Â¦) and their hair (ped_hair_spiked, ped_hair_cutout_alphaÃ¢â‚¬Â¦), at rest: dry, undamaged, unwrinkled.
// That is then lit with the game's directional pass (PS_directional_just_dir) and the core of its ambient one
// (PS_directional_ambient). The game lights the G-buffer later; here both happen in one pass, with the same
// arithmetic. The light is the game's own, from its timecycle (Scene/light.hlsl): the directional light with its shadow, the
// natural ambient hemisphere and the directional ambient. The result is linear HDR with coverage, for Post/tonemap.hlsl.
// A vehicle's glass is no deferred shader: the game draws it forward, blended, lit as it is drawn (PS_VehicleTextured,
// in vehicle_vehglass and its _crack and _inner), and so does glass() here.
// The trees' (the game's tree shaders, checked against Enhanced's) are their own: shade_tree, with the game's foliage
// light pass (PS_directional_scatter) for all but trees_lod2's billboards, which the game lights as any other surface.
// Scene comes from Scene/scene.hlsl, the light from Scene/light.hlsl, the trees' vertex work from Gta5/trees.hlsl.

struct Material {
    // specularFresnel, specularFalloffMult, specularIntensityMult, bumpiness.
    float4 specular;
    // specMapIntMask, emissiveMultiplier.
    float4 mask;
    // Has a normal map, reads a specular map, alpha mode (0 opaque, 1 mask, 2 blend), is emissive.
    float4 options;
    // The cut-outs' alpha reference, has a tint palette, tintPaletteSelector, family (0 textured, 1 vehicle).
    float4 extra;
    // Vehicles: matDiffuseColor, matDiffuseSpecularRampEnabled.
    float4 paint;
    // Vehicles: dirtLevelMod (how dirty, how much of the dirt's colour, wet or ramp blend, second lobe strength).
    float4 dirt_level;
    // Vehicles: dirtColor, has a dirt map.
    float4 dirt_colour;
    // Vehicles: specular2Color_DirLerp, the second lobe's colour and how far its light swings overhead.
    float4 specular2;
    // Vehicles: is a paint, has the second lobe, has a diffuse ramp.
    float4 vehicle;
    // Vehicles: how the shader's program writes its specular (Gta5/materials.json's vehicle_specular): the specular map's
    // part in the intensity (0 none, 1 masked, 2 red squared), the roughness (0 none, 1 the dirt map's, 2
    // dirtLevelMod.z), the map's part in the power (0 none, 1 alpha, 2 green squared), and whether fresnel is one
    // less the map's blue.
    float4 spec_model;
    // The UV set the specular map is read on and its tiling; has a second diffuse layer (a vehicle's), or the decal a
    // textured shader lays over itself (1 by its alpha, _texdecal; 2 by one less the vertex alpha, _vertdecal); the UV
    // set it is read on.
    float4 spec_place;
    // The second diffuse layer's colour and strength (matDiffuseColor2).
    float4 layer;
    // The _detail shaders: detailSettings (how much the detail darkens, how much it bumps, its tiling in U and V).
    float4 detail;
    // Has a detail map, what masks it (0 nothing, 1 the specular map's alpha, 2 the diffuse map's).
    float4 detail_options;
    // Where the specular comes from besides the constants and a specular map: 0 nowhere else, 1 the diffuse map's
    // luminance (emissive_speclum), 2 an overlay of the diffuse map's colour (diffspec).
    float4 spec_source;
    // The diffspec shaders' SpecDesaturateIntensity and SpecDesaturateExponent: weights for the diffuse colour, then
    // the overlay's strength.
    float4 desaturate_intensity;
    float4 desaturate_exponent;
    // The _pxm shaders: has parallax, heightScale, heightBias, parallaxSelfShadowAmount.
    float4 parallax;
    // globalHeightScale; whether it is a decal, whose alpha is the diffuse map's times the vertex colour's; a cut-out's
    // HardAlphaBlend, how hard its sub-sampled alpha is.
    float4 parallax_global;
    // Peds: which of PS_DeferredPedTextured's programs (0 not a ped, 1 skin and clothes, 2 diffuse only, 3 hair),
    // whether it has the rim light and the bend towards the view (all but the forward ped_alpha), whether the diffuse
    // alpha is a palette index (_palette), whether hair has a diffuse mask (_mask).
    float4 ped;
    // Hair: anisotropicSpecularIntensity and anisotropicSpecularExponent, the two highlights' strengths and exponents.
    float4 hair;
    // Hair: anisotropicSpecularColour, and AnisotropicAlphaBias.
    float4 hair_colour;
    // Hair: specularNoiseMapUVScaleFactor, the noise map's tiling for each highlight.
    float4 hair_noise;
    // Glass: which of PS_VehicleTextured's programs (0 not glass, 1 vehicle_vehglass, 2 _crack, 3 _inner).
    float4 glass;
    // Glass: matDiffuseColorTint, which the vertex alpha blends the diffuse towards, and whose alpha it adds.
    float4 glass_tint;
    // The _reflect shaders' environment (0 none, 1 a sphere map, 2 a cube) and reflectivePower; whether the emissive
    // (and a decal's alpha) is night-only (the emissivenight shaders), whether the geometry is (_geomnightonly).
    float4 environment;
    // Trees (Gta5/trees.hlsl's TreeSettings): program (0 not a tree, 1 foliage, 2 lod, 3 billboard), alignment, AlphaScale,
    // AlphaTest; UseTreeNormals, SelfShadowing, ShadowFalloff; treeLod2Params.xy, ShadowFacingOffset, whether the
    // billboards are trees_lod2d's; treeLod2Normal.
    float4 tree;
    float4 tree_shade;
    float4 tree_size;
    float4 tree_normal;
    // The decals the game writes only part of its G-buffer for (SurfaceMaterial.DecalKind): 1 decal_normal_only, 2
    // distance_map, 3 decal_dirt; with distance_map's fillColor, or decal_dirt's DirtDecalMask.
    float4 decal;
};

#ifdef HH_INDIRECT
ConstantBuffer<Material> materialHeap[] : register(b0, space110);
#define material materialHeap[materialBase + 1]
#else
ConstantBuffer<Material> material : register(b0, space2);
#endif
static const SamplerState surface_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(diffuse_map, 2);
MATERIAL_TEXTURE(normal_map, 3);
MATERIAL_TEXTURE(specular_map, 4);
MATERIAL_TEXTURE(tint_palette, 5);
static const SamplerState palette_sampler = samplers[samplerIndices1[6]];
MATERIAL_TEXTURE(dirt_map, 7);
MATERIAL_TEXTURE(diffuse_ramp, 8);
MATERIAL_TEXTURE(diffuse_layer, 9);
MATERIAL_TEXTURE(detail_map, 10);
MATERIAL_TEXTURE(height_map, 11);
// Hair: the noise map that breaks up its highlights and its alpha, and the _mask shaders' mask, on the second UV set.
MATERIAL_TEXTURE(hair_noise_map, 12);
MATERIAL_TEXTURE(diffuse_mask, 13);
// The _reflect shaders' environment: a sphere map, or a cube for the _cubemap_reflect ones.
MATERIAL_TEXTURE(environment_map, 14);
MATERIAL_CUBE(environment_cube, 15);

struct SurfaceInput {
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float2 uv1 : LOC4;
    float4 colour0 : LOC5;
    float4 colour1 : LOC6;
    float2 uv2 : LOC7;
};

struct SurfaceOutput {
    float4 position : SV_Position;
    // Relative to the scene's origin.
    float3 place : LOC0;
    float3 normal : LOC1;
    float3 tangent : LOC2;
    float3 binormal : LOC3;
    float2 uv0 : LOC4;
    float4 colour0 : LOC5;
    // The tint palette's colour, white for untinted shaders.
    float3 tint : LOC6;
    // The second UV set: a vehicle's dirt is tiled over it.
    float2 uv1 : LOC7;
    // Drawn into the reflection map: how far into the hemisphere being drawn the point is; behind it below zero.
    float hemisphere : LOC8;
    // The _pxm shaders' parallax controls: how much of the height to drop (x), and how flat a view may go before the
    // parallax stops growing (one less y).
    float2 controls : LOC9;
    // The interior room it's in (Gta5/lighting.hlsl's use_room): nought outside, and in the viewer.
    nointerpolation float4 room : LOC10;
    // Its placement's level of detail fade (Scene/light.hlsl's lod_fade_keeps): none in the viewer.
    nointerpolation float2 lod_fade : LOC11;
    // The tint palette's alpha, which the trees' alpha takes.
    float tint_alpha : LOC12;
    // How much of its natural and artificial ambient scales its placement takes away (one less the game's per-entity
    // scales, World/world_instances.hlsl's instance_ambient_scales): nought in the viewer.
    nointerpolation float2 ambient_cut : LOC13;
};

// The camera's reflection map being drawn (ViewportRenderer.Reflections.cs): the eye relative to the scene's origin,
// with the depth range in w, and the hemisphere, +1 upper or -1 lower, in x.
struct ReflectionView {
    float4 eye;
    float4 side;
};

ConstantBuffer<ReflectionView> reflection_view : register(b0, space4);

static const float3x3 TREE_UNPLACED = float3x3(float3(1.0, 0.0, 0.0), float3(0.0, 1.0, 0.0), float3(0.0, 0.0, 1.0));

TreeSettings tree_settings()
{
    return MakeTreeSettings(material.tree, material.tree_shade, material.tree_size, material.tree_normal);
}

// The camera's axes, as the trees turn to them.
TreeView tree_view()
{
    return MakeTreeView(scene.right.xyz, scene.up.xyz, -scene.forward.xyz);
}

// A tree's vertex as its vertex shader moves it, in its model's space; axes are its placement's rotation.
SurfaceInput tree_input(SurfaceInput input, float3x3 axes)
{
    if (material.tree.x < 0.5) {
        return input;
    }
    TreeVertex moved = tree_vertex(tree_settings(), input.position, input.normal, input.tangent, input.uv0, input.uv1, input.uv2, axes, tree_view());
    SurfaceInput output = input;
    output.position = moved.position;
    output.normal = moved.normal;
    output.uv0 = moved.uv;
    return output;
}

// The tint palette's column: the vertex colour's blue, the second's for the trees.
float tint_column(SurfaceInput input)
{
    return (material.tree.x > 0.5 ? input.colour1.b : input.colour0.b);
}

float day_night_vertex_scale();
SurfaceOutput surface_vertex(SurfaceInput input);

SurfaceOutput vs_surface(SurfaceInput original)
{
    SurfaceInput input = tree_input(original, TREE_UNPLACED);
    SurfaceOutput output = surface_vertex(input);
    output.position = mul(float4(input.position, 1.0), scene.view_projection) * day_night_vertex_scale();
    return output;
}

// A _geomnightonly shader's vertices all go to nought by day, as its vertex programs scale them (one while the day/night
// balance, globalScalars2.y, is above nought, else nought), so it draws nothing; any other's stay where they are.
float day_night_vertex_scale()
{
    return (material.environment.w > 0.5 ? (light.reflection.y > 0.0 ? 1.0 : 0.0) : 1.0);
}

// A drawable into the reflection map, as GTA draws its world into its own: a paraboloid projection of the
// hemisphere around the eye, into that hemisphere's half of the map (Scene/light.hlsl's paraboloid_uv, within the half's
// viewport), with the distance as depth.
SurfaceOutput vs_surface_paraboloid(SurfaceInput original)
{
    SurfaceInput input = tree_input(original, TREE_UNPLACED);
    SurfaceOutput output = surface_vertex(input);
    float3 offset = input.position - reflection_view.eye.xyz;
    float distance = max(length(offset), 1e-5);
    float3 d = offset / distance;
    float side = reflection_view.side.x;
    float z = d.z * side;
    float2 p = d.xy / max(1.0 + z, 1e-3);
    output.position = float4(p.x * side, p.y, saturate(distance / reflection_view.eye.w), 1.0) * day_night_vertex_scale();
    output.hemisphere = z;
    return output;
}

SurfaceOutput surface_vertex(SurfaceInput input)
{
    SurfaceOutput output = (SurfaceOutput)0;
    output.hemisphere = 1.0;
    output.room = (float4)0.0;
    output.place = input.position;
    // As VS_Transform: the normal normalised, the tangent as it is, the binormal cross(T, N) by the handedness.
    output.normal = normalize(input.normal);
    output.tangent = input.tangent.xyz;
    output.binormal = cross(input.tangent.xyz, output.normal) * input.tangent.w;
    output.uv0 = input.uv0;
    output.uv1 = input.uv1;
    output.controls = input.uv2;
    output.colour0 = input.colour0;
    // As VS_TransformD in the _tnt shaders: the palette read at the vertex blue's column, the selector's row.
    output.tint = (float3)1.0;
    output.tint_alpha = 1.0;
    if (material.extra.y > 0.5) {
        float4 tint = tint_palette.SampleLevel(palette_sampler, float2(tint_column(input), material.extra.z), 0.0);
        output.tint = tint.rgb;
        output.tint_alpha = tint.a;
    }
    return output;
}

// What a family's deferred pixel shader writes, before lighting: albedo as stored (gamma 2), normal, specular
// intensity, power and fresnel, the natural ambient scale as stored (the lighting squares it), the reflection's
// scale, and alpha.
struct Surface {
    float3 base;
    float3 normal;
    float intensity;
    float power;
    float fresnel;
    float ambient;
    float artificial;
    float reflection;
    float alpha;
};

// What the HDR pass's surfaces write: the colour, and the sub-sampled alpha the game's G-buffer keeps in its first
// target's alpha, which its combine reads (Gta5/subsample_alpha.hlsl): nought but on a cut-out's sub-sampled pixels.
struct SurfaceTargets {
    float4 colour : SV_Target0;
    float sub_sampled : SV_Target1;
    // And what the world's ambient occlusion takes back out (Scene/light.hlsl's occludable).
    float4 ambient : SV_Target2;
    float4 normal : SV_Target3;
};

SurfaceTargets MakeSurfaceTargets(float4 colour, float sub_sampled, float4 ambient, float4 normal)
{
    SurfaceTargets value = { colour, sub_sampled, ambient, normal };
    return value;
}

// The sub-sampled alpha a cut-out leaves (shade_surface), nought for everything else.
static float sub_sampled_alpha = 0.0;

float4 shade_surface(SurfaceOutput original, bool front, bool in_view);

SurfaceTargets fs_surface(SurfaceOutput input, bool front : SV_IsFrontFace)
{
    use_local_lights(input.position.xy, input.place);
    use_room(input.room);
    // Left out after shading, which needs uniform control flow.
    float4 colour = shade_surface(input, front, true);
    if (!lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    return MakeSurfaceTargets(colour, sub_sampled_alpha, occludable_ambient, occludable_normal);
}

// Into the reflection map: the paraboloid mirrors the winding, and what is behind the hemisphere is left out (after
// shading, which needs uniform control flow).
float4 fs_surface_reflected(SurfaceOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    float4 colour = shade_surface(input, !front, false);
    if (input.hemisphere < 0.0) {
        discard;
    }
    return colour;
}

float4 normal_only_decal(SurfaceOutput input, bool front, float3 bent, float normal_alpha, float3 to_light);
float4 dirt_decal(SurfaceOutput input, float4 map);
float4 distance_map_decal(SurfaceOutput input, bool front, float2 uv_dx, float2 uv_dy, float3 view, float3 to_light);
float sub_sample(float2 pixel, float alpha);
float4 glass(SurfaceOutput input, float4 diffuse, float4 specular_sample, float4 dirt);
float4 map_glass(SurfaceOutput input, float4 diffuse, float4 bump, float4 specular_sample);
Surface textured_surface(SurfaceOutput input, float4 diffuse, float4 specular_sample, float3 normal);
float3 environment_reflection(float3 normal, float3 view);
float2 surface_parallax(SurfaceOutput input, float2 uv_dx, float2 uv_dy);
float parallax_self_shadow(SurfaceOutput input);
Surface vehicle_surface(SurfaceOutput input, float4 diffuse, float4 specular_sample, float4 dirt, float4 layer, float3 normal, float3 view, float3 to_light);
float ped_alpha(SurfaceOutput input, float4 diffuse, float4 noise, float4 mask);
Surface ped_surface(SurfaceOutput input, uint ped, float4 diffuse, float4 specular_sample, float4 noise1, float4 noise2, float3 bumped, float3 view);
float3 lit(SurfaceOutput input, Surface surface, float4 diffuse, float3 view, float3 to_light, float shadow);
float4 shade_tree(SurfaceOutput input, float4 diffuse, float4 bump, float4 specular_sample);

// In the view, where the cut-outs are sub-sampled, as the game's cut-out pass draws them on PC; elsewhere
// (the reflection map) they're clipped at their alpha reference, as its alpha-clip programs do.
float4 shade_surface(SurfaceOutput original, bool front, bool in_view)
{
    // The _pxm shaders read their maps where the view meets the height map; the rest where the first UV set says.
    SurfaceOutput input = original;
    float2 uv_dx = ddx(original.uv0);
    float2 uv_dy = ddy(original.uv0);
    input.uv0 = original.uv0 + surface_parallax(original, uv_dx, uv_dy);
    float self_shadow = 1.0;
    if (material.parallax.x > 0.5 && material.parallax.w > 0.0) {
        self_shadow = parallax_self_shadow(input);
    }

    // Every map is sampled before anything is decided, as derivatives need uniform control flow.
    float4 diffuse = diffuse_map.Sample(surface_sampler, input.uv0);
    float4 bump = normal_map.Sample(surface_sampler, input.uv0);
    float4 specular_sample = specular_map.Sample(surface_sampler, (material.spec_place.x > 0.5 ? input.uv1 : input.uv0) * material.spec_place.y);
    // A vehicle's dirt tiles closer as dirtLevelMod.z goes down.
    float4 dirt = dirt_map.Sample(surface_sampler, input.uv1 * (2.0 - material.dirt_level.z));
    float4 layer = diffuse_layer.Sample(surface_sampler, (material.spec_place.w > 0.5 ? input.uv1 : input.uv0));
    // The detail map, read at its tiling and at 3.17 times that.
    float4 fine = detail_map.Sample(surface_sampler, input.uv0 * material.detail.zw);
    float4 finer = detail_map.Sample(surface_sampler, input.uv0 * 3.17 * material.detail.zw);
    // Hair's noise, at each highlight's tiling, and its mask.
    float4 noise1 = hair_noise_map.Sample(surface_sampler, input.uv0 * 0.5 * material.hair_noise.xy);
    float4 noise2 = hair_noise_map.Sample(surface_sampler, input.uv0 * 0.5 * material.hair_noise.zw);
    float4 hair_mask = diffuse_mask.Sample(surface_sampler, input.uv1);

    if (material.tree.x > 0.5) {
        return shade_tree(input, diffuse, bump, specular_sample);
    }

    uint ped = uint(material.ped.x + 0.5);
    uint mode = uint(material.options.z + 0.5);
    float alpha = (ped != 0u ? ped_alpha(input, diffuse, noise1, hair_mask) : diffuse.a);
    if (mode == 1u) {
        if (ped != 0u) {
            // The ped programs' cut, at their own reference.
            if (alpha < material.extra.x) {
                discard;
            }
        } else if (in_view && material.extra.w < 0.5) {
            sub_sampled_alpha = sub_sample(input.position.xy, alpha);
        } else if (alpha <= material.extra.x) {
            // PS_DeferredVehicleTextured_SubSampleAlpha clips at the vehicles' reference and keeps no sub-sampled alpha;
            // the alpha-clip programs at the global one.
            discard;
        }
    }
    if (material.glass.x > 3.5) {
        return map_glass(input, diffuse, bump, specular_sample);
    }
    if (material.glass.x > 0.5) {
        return glass(input, diffuse, specular_sample, dirt);
    }

    // PS_DeferredTextured's detail: the two reads' red and green, centred and summed; by detailSettings and the mask,
    // red darkens the diffuse and the specular, and both nudge the bump map before it is unpacked.
    float detail_scale = 1.0;
    float2 detail_bump = (float2)0.0;
    if (material.detail_options.x > 0.5) {
        float2 detail = fine.xy - 1.0 + finer.xy;
        uint mask_source = uint(material.detail_options.y + 0.5);
        float mask = 1.0;
        if (mask_source == 1u) {
            mask = specular_sample.a;
        } else if (mask_source == 2u) {
            mask = diffuse.a;
        }
        detail_scale = 1.0 - material.detail.x * mask * detail.x;
        detail_bump = material.detail.y * mask * detail;
    }

    // The surface normal: the bump map's XY scaled by bumpiness (at least 0.001) in the tangent frame, Z rebuilt.
    float3 normal = normalize(input.normal);
    if (material.options.x > 0.5) {
        float2 xy = (bump.xy + detail_bump) * 2.0 - 1.0;
        float z = sqrt(abs(1.0 - dot(xy, xy)));
        float scale = max(0.001, material.specular.w);
        normal = normalize(scale * xy.x * input.tangent + scale * xy.y * input.binormal + z * input.normal);
    }
    // The back of a surface drawn from both sides faces the other way.
    normal = (front ? normal : -normal);

    float3 view = normalize(scene.eye.xyz - (input.place + scene.origin.xyz));
    float3 to_light = normalize(light.sun_direction.xyz);
    uint decal_kind = uint(material.decal.x + 0.5);
    if (decal_kind == 1u) {
        return normal_only_decal(input, front, normal, bump.a, to_light);
    }
    if (decal_kind == 3u) {
        return dirt_decal(input, diffuse);
    }
    if (decal_kind == 2u) {
        return distance_map_decal(input, front, uv_dx, uv_dy, view, to_light);
    }
    Surface surface = (Surface)0;
    if (ped != 0u) {
        surface = ped_surface(input, ped, diffuse, specular_sample, noise1, noise2, normal, view);
        surface.alpha = alpha;
    } else if (material.extra.w > 0.5) {
        surface = vehicle_surface(input, diffuse, specular_sample, dirt, layer, normal, view, to_light);
    } else {
        surface = textured_surface(input, diffuse, specular_sample, normal);
        surface.base *= detail_scale;
        // The _texdecal and _vertdecal shaders' decal over the tinted, detailed diffuse, itself untinted, as Enhanced's
        // PS_DeferredTextured has it: by the decal's own alpha, or by one less the vertex colour's.
        uint decal = uint(material.spec_place.z + 0.5);
        if (decal != 0u) {
            float weight = (decal == 2u ? 1.0 - input.colour0.a : layer.a);
            surface.base = surface.base * (1.0 - weight) + layer.rgb * weight;
        }
        surface.intensity *= detail_scale;
        // The _reflect shaders' environment, added to the diffuse the G-buffer stores (and so kept within one).
        if (material.environment.x > 0.5) {
            surface.base = saturate(surface.base + environment_reflection(normal, view));
        }
    }
    surface.alpha = (mode == 2u ? surface.alpha : 1.0);
    // With the parallax self-shadow, which the game's directional pass multiplies the sun by.
    float shadow = sun_shadow(input.place, (front ? 1.0 : -1.0) * normalize(input.normal)) * self_shadow;
    return float4(lit(input, surface, diffuse, view, to_light, shadow), surface.alpha);
}

float3 decal_light(float3 normal, float shadow, float3 to_light);

// decal_normal_only: the game blends its normal map's normal into the G-buffer by the map's alpha times the vertex alpha,
// leaving the colour, the specular and the ambient of what it lies on, which its lights then light. Drawn forward, it
// is multiplied over the frame (SurfaceMaterial.Modulates): by how much more or less light the sun and the ambient give
// the bent normal than the surface's own, as far as it covers. The light a surface's specular and local lights give
// it isn't bent.
float4 normal_only_decal(SurfaceOutput input, bool front, float3 bent, float normal_alpha, float3 to_light)
{
    float3 own = (front ? 1.0 : -1.0) * normalize(input.normal);
    float shadow = sun_shadow(input.place, own);
    float coverage = saturate(normal_alpha * input.colour0.a);
    float3 ratio = decal_light(bent, shadow, to_light) / max(decal_light(own, shadow, to_light), (float3)(1e-4));
    return float4(lerp((float3)1.0, clamp(ratio, (float3)0.0, (float3)4.0), coverage), 1.0);
}

// decal_dirt: dirt and baked shadows. The map isn't a colour but how much there is, by the channels DirtDecalMask takes;
// the colour is the vertices'. The game blends it into the G-buffer's stored colour, leaving the normal and the
// ambient of what it lies on, which its lights then light. Drawn forward, it's multiplied over the frame, as if on
// middle grey: exact for black, which most are, and near it for the dark rest.
float4 dirt_decal(SurfaceOutput input, float4 map)
{
    float coverage = saturate(dot(map.rgb, material.decal.yzw) * input.colour0.a);
    float3 kept = lerp((float3)1.0, input.colour0.rgb * 2.0, coverage);
    return float4(kept * kept, 1.0);
}

// The light a surface's normal is given by the sun and the ambient, for normal_only_decal.
float3 decal_light(float3 normal, float shadow, float3 to_light)
{
    return light.sun_colour.rgb * shadow * saturate(dot(normal, to_light)) + timecycle_ambient(normal) + gta_artificial_ambient(normal);
}

float occluded(float occlusion, float multiplier);

// distance_map (PS_Textured_deferred, checked against the game's): fillColor, lit as it lies, unbumped and with no
// specular (the game leaves the normal and specular of what's beneath), its ambient by the vertex red and green; its
// alpha the distance field's red at its top level, stepped smoothly across half, over ten times the farthest the UVs
// move to the next pixel.
float4 distance_map_decal(SurfaceOutput input, bool front, float2 uv_dx, float2 uv_dy, float3 view, float3 to_light)
{
    float distance = diffuse_map.SampleLevel(surface_sampler, input.uv0, 0.0).r;
    float2 spread = max(abs(uv_dx), abs(uv_dy));
    float epsilon = max(max(spread.x, spread.y) * 10.0, 1e-5);
    float coverage = smoothstep(0.5 - epsilon, 0.5 + epsilon, distance);
    float3 normal = (front ? 1.0 : -1.0) * normalize(input.normal);
    Surface surface = (Surface)0;
    surface.base = material.decal.yzw;
    surface.normal = normal;
    surface.intensity = 0.0;
    surface.power = 0.0;
    surface.fresnel = material.specular.x;
    surface.ambient = occluded(input.colour0.r, gta_occlusion().x);
    surface.artificial = input.colour0.g;
    surface.reflection = 1.0;
    surface.alpha = coverage;
    float shadow = sun_shadow(input.place, normal);
    return float4(lit(input, surface, float4(material.decal.yzw, 1.0), view, to_light, shadow), coverage);
}

bool ssa_opaque_pixel(float2 pixel);

// PS_DeferredTextured_SubSampleAlpha's cut, checked against Enhanced's: the alpha hardened by HardAlphaBlend towards a
// ramp a tenth of the way from the reference to whole; on the checkerboard's "opaque" pixels only what is whole is
// kept, on the others all but nought. What it returns is what the game writes to its G-buffer's alpha for the combine:
// the alpha in sevenths, flagged as sub-sampled.
float sub_sample(float2 pixel, float alpha)
{
    float reference = material.extra.x;
    float hard = (alpha - reference) / ((1.0 - reference) * 0.1);
    float blended = lerp(alpha, hard, material.parallax_global.z);
    if ((ssa_opaque_pixel(pixel) && blended < 1.0) || blended <= 1.0 / 255.0) {
        discard;
    }
    return float(uint(saturate(blended) * 7.0) | 8u) / 255.0;
}

// The game's SSAIsOpaquePixelFrac: the half of a checkerboard over the frame's pixels that a sub-sampled cut-out
// leaves to what is behind, unless it's whole.
bool ssa_opaque_pixel(float2 pixel)
{
    return frac(dot(pixel, (float2)0.5)) < 0.5;
}

// PS_VehicleTextured, as vehicle_vehglass compiles it (in its program without forward lights, PS_VehicleTextured_Zero):
// glass, lit as it is drawn and blended over what is behind it by its alpha.
//   - Colour: the diffuse map tinted towards matDiffuseColorTint by the vertex alpha, by matDiffuseColor and the vertex
//     red, squared into linear; the tint's alpha, by the vertex alpha, adds to the map's alpha.
//   - Dirt: the dirt map's red, by dirtLevelMod.x, towards dirtColor, and the vertex blue towards the map's blue; it
//     makes the glass more opaque and its green less shiny. The viewer shows a vehicle clean, dirtLevelMod.x nought.
//   - Specular: the specular map's R and G squared and B as it is, by specMapIntMask and the vertex red; its alpha the
//     power (times 510), turned into the exponent as the deferred passes do. Its fresnel is fixed at 0.96.
//   - The sun: the directional light with its shadow, by n.l on the side facing it, and through the glass, by as much as
//     it lets through, on the other; normalised Blinn-Phong for the highlight.
//   - Ambient and reflection: the natural and directional ambient on what the fresnel leaves, and the reflection map in
//     the mirrored view at a blur set by the exponent, by what the fresnel takes: as gta_lit's, by the vertex red squared.
// _crack is undamaged (its crack map unread) and turns its normal to face the camera. _inner reflects a twentieth as
// much (power times 512), its fresnel without the 0.04 floor, and it turns opaque at grazing angles.
float4 glass(SurfaceOutput input, float4 diffuse, float4 specular_sample, float4 dirt)
{
    uint program = uint(material.glass.x + 0.5);
    float3 view = normalize(scene.eye.xyz - (input.place + scene.origin.xyz));
    // The vertex normal as it is: the game culls the glass's back. _crack turns it to the camera.
    float3 normal = normalize(input.normal);
    if (program == 2u) {
        normal = (dot(normal, view) >= 0.0 ? normal : -normal);
    }
    float ao = input.colour0.r;

    float4 tint = material.glass_tint;
    float3 albedo = diffuse.rgb * (1.0 + input.colour0.a * (tint.rgb - 1.0)) * material.paint.rgb * ao;
    float alpha = saturate(tint.w * input.colour0.a + diffuse.a);
    albedo = albedo * albedo;

    // Dirt, dry: its amount the map's red (wet, it leans to the blue).
    float4 level = material.dirt_level;
    float clean = 1.0 - level.z;
    float spread = clean * (input.colour0.b * clean - 1.0) + 1.0;
    float amount = dirt.r * level.x;
    albedo = lerp(albedo, material.dirt_colour.rgb * level.y, amount * spread);
    albedo = lerp(albedo, (float3)dirt.b, clean * input.colour0.b * level.x);
    alpha += amount * spread;

    float2 squared = specular_sample.rg * specular_sample.rg;
    float intensity = dot(float3(squared, specular_sample.b), material.mask.xyz) * ao;
    float power = specular_sample.a * 510.0;
    if (program == 3u) {
        intensity *= 0.05;
        power = specular_sample.a * 512.0;
    }
    intensity = saturate(intensity * (1.0 - dirt.g * level.x * spread));
    float exponent = 3.0 * min(power, 500.0) + 558.0 * max(0.0, power - 500.0);

    float3 to_light = normalize(light.sun_direction.xyz);
    float n_dot_l = dot(normal, to_light);
    // Lit through from behind by as much as it lets through.
    float facing = abs(n_dot_l) + alpha * (saturate(n_dot_l) - abs(n_dot_l));
    float3 half_vector = normalize(view + to_light);
    float grazing = pow(1.0 - saturate(dot(normal, view)), 5.0);
    float grazing_half = pow(1.0 - saturate(dot(half_vector, to_light)), 5.0);
    float reflected = 0.04 + 0.96 * grazing;
    float highlight_fresnel = 0.04 + 0.96 * grazing_half;
    float shown = alpha;
    if (program == 3u) {
        shown = max(alpha, grazing);
        reflected = 1.0 - shown * (1.0 - grazing);
        highlight_fresnel = grazing_half;
    }
    float kept = 1.0 - intensity * reflected;
    float highlight = (exponent + 2.0) / 8.0 * pow(saturate(dot(normal, half_vector)), exponent) * highlight_fresnel * intensity;
    // Shadowed as a face turned to the sun, so light let through from behind isn't cut off at the terminator.
    float shadow = sun_shadow(input.place, (n_dot_l >= 0.0 ? normal : -normal));
    // The alpha pass's sun: what it keeps of the directional light, as forward surfaces have no cloud shadow.
    float3 sun = light.sun_colour.rgb * gta_artificial_up().w * shadow * facing * (albedo * kept + (float3)highlight);

    float ambient_scale = ao * ao;
    float3 ambient = albedo * kept * timecycle_ambient(normal) * ambient_scale;
    float3 reflection = gta_reflection(normal, view, exponent, 1.0 - kept) * ambient_scale;
    return float4(sun + ambient + reflection, saturate(shown));
}

// The map's glass, as its forward programs draw it (checked against Enhanced's): the megashader's PS_Textured as glass,
// glass_spec, glass_reflect, glass_env, glass_normal_spec_reflect, glass_emissive(night) and glass_displacement compile
// it (program 4), and glass_breakable's PS_BreakableGlassNoCrack (program 5), lit as it is drawn and blended over what is
// behind it, not premultiplied.
//   - Colour and alpha: the diffuse map squared into linear, its alpha by the vertex alpha. The breakable glass reads no
//     vertex colour; glass_displacement is lit white, by the vertex alpha (its diffuse map is the refraction's offset,
//     which isn't read: what's behind it is seen straight through).
//   - Normal: the bump map's in the tangent frame, as the deferred surfaces'; the breakable glass's vertex normal is turned
//     to the camera first.
//   - Ambient scales: the vertex red and green (natural and artificial), squared, after the vertex shader's bake adjust:
//     by light_ambient_bake_ramp, the natural far from the camera, the artificial near it, outside interiors. The
//     breakable glass's are one.
//   - Specular: specularIntensityMult (by the specular map's red and green squared and blue, by specMapIntMask), the
//     power specularFalloffMult (by the map's alpha) turned into the exponent as the deferred passes do, unclamped;
//     specularFresnel.
//   - Light: the sun (what the alpha pass keeps of it) with its shadow, the ambient, the local lights (their diffuse by
//     what the fresnel leaves once, their specular by the intensity squared), and the reflection by the share the fresnel
//     takes. glass_env and the breakable glass (USE_GLASS_LIGHTING, USE_ALPHA_FRESNEL_ADJUST) are lit from either side by
//     how clear they are (each cosine from |N.L| towards N.L by the alpha) and turn opaque where they reflect most: the
//     alpha is the greater of itself and the fresnel, and the diffuse keeps 1 - s lerp(1, F, alpha).
//   - Reflection: the sphere map by reflectivePower (no ambient scale on it, as Enhanced's programs have it), or the
//     reflection map (glass_env, the breakable glass) by the greater ambient scale, each by the energy term.
//   - Emissive (glass_emissive, glass_emissivenight by the day/night balance): emissiveMultiplier by the diffuse alpha
//     and the vertex blue, by the albedo and N.V.
float4 map_glass(SurfaceOutput input, float4 diffuse, float4 bump, float4 specular_sample)
{
    bool breakable = uint(material.glass.x + 0.5) == 5u;
    bool glass_lit = material.glass.y > 0.5;
    bool displacement = material.glass.z > 0.5;
    float3 eye_offset = scene.eye.xyz - (input.place + scene.origin.xyz);
    float3 view = normalize(eye_offset);

    // The normal, the breakable glass's turned to the camera with its tangent frame.
    float3 vertex_normal = normalize(input.normal);
    float3 binormal = input.binormal;
    if (breakable && dot(vertex_normal, view) < 0.0) {
        vertex_normal = -vertex_normal;
        binormal = -binormal;
    }
    float3 normal = vertex_normal;
    if (material.options.x > 0.5) {
        float2 xy = bump.xy * 2.0 - 1.0;
        float z = sqrt(abs(1.0 - dot(xy, xy)));
        float scale = max(0.001, material.specular.w);
        normal = normalize(scale * xy.x * input.tangent + scale * xy.y * binormal + z * vertex_normal);
    }

    // Colour and alpha.
    float3 albedo = diffuse.rgb * diffuse.rgb;
    float alpha = diffuse.a * input.colour0.a;
    if (displacement) {
        albedo = (float3)1.0;
        alpha = input.colour0.a;
    }
    if (breakable) {
        alpha = diffuse.a;
    }

    // The ambient scales, after the bake adjust.
    float natural = 1.0;
    float artificial = 1.0;
    if (!breakable) {
        float blend = saturate(dot(eye_offset, eye_offset) / (500.0 * 500.0));
        float inside = (shaded_room.w > 0.5 ? 1.0 : 0.0);
        float ramp = gta_artificial_down().w;
        float r = saturate(input.colour0.r * lerp(1.0, ramp, saturate(blend - inside)));
        float g = saturate(input.colour0.g * lerp(1.0, ramp, saturate(1.0 - blend - inside)));
        natural = r * r;
        artificial = g * g;
    }
    natural *= room_scales().x * room_scales().x;
    artificial *= room_scales().y * room_scales().y;

    // Specular.
    float spec = saturate(material.specular.z);
    float power = material.specular.y;
    if (material.options.y > 0.5) {
        float3 weighed = float3(specular_sample.r * specular_sample.r, specular_sample.g * specular_sample.g, specular_sample.b);
        spec = saturate(material.specular.z * dot(weighed, material.mask.xyz));
        power = material.specular.y * specular_sample.a;
    }
    float over = max(0.0, power - 500.0);
    float exponent = 3.0 * (power - over) + 558.0 * over;
    float fresnel_value = material.specular.x;

    // The sun, and how much the fresnel leaves.
    float3 to_light = normalize(light.sun_direction.xyz);
    float n_dot_l = dot(normal, to_light);
    float cosine = saturate(n_dot_l);
    if (glass_lit) {
        cosine = abs(n_dot_l) + alpha * (saturate(n_dot_l) - abs(n_dot_l));
    }
    float3 half_vector = normalize(view + to_light);
    float reflected = fresnel(fresnel_value, saturate(dot(normal, view)));
    float shown = alpha;
    float kept = 1.0 - spec * reflected;
    if (glass_lit) {
        shown = max(alpha, reflected);
        kept = 1.0 - spec * lerp(1.0, reflected, shown);
    }
    float highlight = spec * cosine * (exponent + 2.0) / 8.0 * pow(saturate(dot(normal, half_vector) + 1e-8), exponent + 1e-8)
        * fresnel(fresnel_value, saturate(dot(half_vector, to_light)));
    // Shadowed as a face turned to the sun, so light let through from behind isn't cut off at the terminator.
    float shadow = sun_shadow(input.place, (dot(vertex_normal, to_light) >= 0.0 ? vertex_normal : -vertex_normal));
    float3 sun = light.sun_colour.rgb * gta_artificial_up().w * shadow * (albedo * kept * cosine + (float3)highlight);

    float3 ambient = albedo * kept * (timecycle_ambient(normal) * natural + gta_artificial_ambient(normal) * artificial);
    float3 local = (float3)0;
    if (glass_lit) {
        local = gta_local_lights_glass(albedo, kept, spec * spec, exponent, fresnel_value, normal, view, alpha);
    } else {
        local = gta_local_lights(albedo, kept, spec * spec, exponent, fresnel_value, normal, view);
    }

    // The reflection.
    float share = 1.0 - kept;
    float3 reflection = (float3)0.0;
    uint kind = uint(material.environment.x + 0.5);
    if (kind == 1u) {
        reflection = environment_reflection(normal, view) * share * (0.31830987 + 0.6816901 * saturate(exponent / 563.0));
    } else if (kind == 3u) {
        reflection = gta_reflection(normal, view, exponent, share) * max(natural, artificial);
    }

    // The emissive.
    float3 glow = (float3)0.0;
    if (material.options.w > 0.5) {
        float night = (material.environment.z > 0.5 ? light.reflection.y : 1.0);
        glow = albedo * material.mask.w * diffuse.a * input.colour0.b * night * saturate(dot(normal, view));
    }
    return float4(sun + local + ambient + reflection + glow, saturate(shown));
}

float overlay(float value, float strength);

// PS_DeferredTextured. Specular intensity, power and fresnel as written to the G-buffer: a specular map's R and G
// squared and B as it is, weighed by specMapIntMask, and its alpha scaling the falloff.
Surface textured_surface(SurfaceOutput input, float4 diffuse, float4 specular_sample, float3 normal)
{
    Surface surface = (Surface)0;
    surface.normal = normal;
    surface.intensity = material.specular.z;
    surface.power = material.specular.y;
    if (material.options.y > 0.5) {
        float3 weighed = float3(specular_sample.r * specular_sample.r, specular_sample.g * specular_sample.g, specular_sample.b);
        surface.intensity = material.specular.z * dot(weighed, material.mask.xyz);
        surface.power = material.specular.y * specular_sample.a;
    }
    uint source = uint(material.spec_source.x + 0.5);
    if (source == 1u) {
        // emissive_speclum: the darker the diffuse map, the stronger and tighter the specular.
        float dark = 1.0 - dot(diffuse.rgb, float3(0.2125, 0.7154, 0.0721));
        surface.intensity = material.specular.z * dark;
        surface.power = material.specular.y * dark;
    } else if (source == 2u) {
        // diffspec: the diffuse colour's weighted sums, each overlaid by a strength, masked by specMapIntMask; these
        // shaders write no power (only the game's wetness adds some).
        float a = overlay(dot(diffuse.rgb, material.desaturate_intensity.xyz), material.desaturate_intensity.w);
        float b = overlay(dot(diffuse.rgb, material.desaturate_exponent.xyz), material.desaturate_exponent.w);
        surface.intensity = material.specular.z * dot(float3(a, b, 0.0), material.mask.xyz);
        surface.power = 0.0;
    }
    surface.fresnel = material.specular.x;
    // Tinted shaders multiply the diffuse map by the palette's colour.
    surface.base = diffuse.rgb * input.tint;
    // The vertex colour's red is the natural ambient (its green the artificial, which the viewer leaves out), each by
    // its placement's scale, as the game's globalScalars carry them.
    float2 scales = (float2)1.0 - input.ambient_cut;
    surface.ambient = occluded(input.colour0.r * scales.x, gta_occlusion().x);
    surface.artificial = input.colour0.g * scales.y;
    surface.reflection = 1.0;
    surface.alpha = diffuse.a * (material.parallax_global.y > 0.5 ? input.colour0.a : 1.0);
    // A night-only emissive decal fades with its emissive.
    if (material.parallax_global.y > 0.5 && material.environment.z > 0.5) {
        surface.alpha *= light.reflection.y;
    }
    return surface;
}

// The _reflect shaders' environment, as their programs compute it: the view mirrored about the surface normal, read
// from a sphere map at its X and Z, each one more and halved the other way (the sampler wraps them), or from a cube
// along it with Y and Z swapped; by reflectivePower.
float3 environment_reflection(float3 normal, float3 view)
{
    float3 r = normalize(reflect(-view, normal));
    float3 colour = (float3)0;
    if (material.environment.x > 1.5) {
        colour = environment_cube.Sample(surface_sampler, r.xzy).rgb;
    } else {
        colour = environment_map.Sample(surface_sampler, (r.xz + 1.0) * -0.5).rgb;
    }
    return colour * material.environment.y;
}

// PS_DeferredTextured's parallax occlusion mapping, as the _pxm programs compile it: the height map marched along
// the view in tangent space, in 27 - 24|N.V| steps (more the flatter the view), with the first UV set's gradients;
// the march stops at the first step under the heights and meets them between that step and the last. Returns the
// offset to the first UV set.
float2 surface_parallax(SurfaceOutput input, float2 uv_dx, float2 uv_dy)
{
    if (material.parallax.x < 0.5) {
        return (float2)0.0;
    }
    float flattest = clamp(1.0 - input.controls.y, 0.1, 1.0);
    float keep = 1.0 - saturate(input.controls.x);
    float3 v = scene.eye.xyz - (input.place + scene.origin.xyz);
    float3 tangent_view = normalize(float3(dot(input.tangent, v), dot(input.binormal, v), dot(input.normal, v)));
    float lean = max(flattest, tangent_view.z);
    float n_dot_v = abs(dot(normalize(v), normalize(input.normal)));
    float amount = material.parallax_global.x * keep * saturate(26.0 - 24.0 * n_dot_v) * saturate(n_dot_v * 4.0);
    float2 reach = -tangent_view.xy / lean * amount * material.parallax.y;
    float2 start = tangent_view.xy / lean * amount * material.parallax.z;
    int steps = int(27.0 - 24.0 * n_dot_v);
    float t = 0.0;
    if (steps != 0) {
        float step = 1.0 / float(steps);
        float2 advance = reach * step;
        float h0 = height_map.SampleGrad(surface_sampler, input.uv0, uv_dx, uv_dy).x + 1e-6;
        float layer = 1.0;
        float previous_layer = 1.0;
        float2 offset = start;
        float h = h0;
        float previous_h = h0;
        for (int i = 0; i < steps; i++) {
            if (h >= layer) {
                break;
            }
            previous_layer = layer;
            previous_h = h;
            layer -= step;
            offset += advance;
            h = height_map.SampleGrad(surface_sampler, input.uv0 + offset, uv_dx, uv_dy).x;
        }
        float after = layer - h;
        float before = previous_layer - previous_h;
        t = h;
        if (before - after > 0.0) {
            t = (before * layer - after * previous_layer) / (before - after);
        }
        t = clamp(t, 0.0, 1.0);
    }
    return (1.0 - t) * reach + start;
}

// The _pxm programs' self-shadow: the height map read towards the sun in tangent space at seven steps, each step's
// rise over the line to the sun weighed more the further it is; the highest kept, by parallaxSelfShadowAmount.
float parallax_self_shadow(SurfaceOutput input)
{
    float3 travel = -light.sun_direction.xyz;
    float3 towards = float3(dot(input.tangent, travel), dot(input.binormal, travel), dot(input.normal, travel));
    float2 along = towards.xy * (1.0 - input.controls.x) * material.parallax.y * material.parallax_global.x / towards.z;
    float h0 = height_map.Sample(surface_sampler, input.uv0).x;
    float steps[7] = { 0.88, 0.77, 0.66, 0.55, 0.44, 0.33, 0.22 };
    float weights[7] = { 1.0, 2.0, 4.0, 6.0, 8.0, 10.0, 12.0 };
    float highest = -1e9;
    for (int k = 0; k < 7; k++) {
        float h = height_map.Sample(surface_sampler, input.uv0 + along * steps[k]).x;
        highest = max(highest, (h - h0 - steps[k]) * weights[k]);
    }
    return 1.0 - material.parallax.w * saturate(highest);
}

// The overlay blend of a value by a strength, as the diffspec shaders write it.
float overlay(float value, float strength)
{
    return (value < 0.5 ? 2.0 * value * strength : 1.0 - 2.0 * (1.0 - value) * (1.0 - strength));
}

// PS_DeferredVehicleTextured, as vehicle_paint1 and vehicle_mesh compile it; the rest of the family is one of the two
// with fewer inputs. The vertex colour's red is ambient occlusion, for every term; its blue sets where the dirt level
// applies (the pixel shader's dirt and ramp terms); its green scales the damage deformation in the vertex shader
// (VS_VehicleTransformD), which an undamaged vehicle doesn't have.
Surface vehicle_surface(SurfaceOutput input, float4 diffuse, float4 specular_sample, float4 dirt, float4 layer, float3 normal, float3 view, float3 to_light)
{
    Surface surface = (Surface)0;
    surface.normal = normal;
    float occlusion = input.colour0.r;
    float4 level = material.dirt_level;
    float n_dot_v = saturate(dot(normal, view));

    // The paint: its colour, or with a ramp the colour at this viewing angle, pulled towards the ramp's end by the dirt
    // level where the vertex blue lets it.
    float3 paint = material.paint.rgb;
    if (material.vehicle.z > 0.5 && material.paint.w > 0.0) {
        paint = diffuse_ramp.SampleLevel(surface_sampler, float2(clamp(n_dot_v, 0.002, 0.998), 0.0), 0.0).rgb;
        if (1.0 - level.z > 0.0) {
            float end = diffuse_ramp.SampleLevel(surface_sampler, float2(0.998, 0.0), 0.0).x;
            paint = lerp(paint, (float3)end, level.x * input.colour0.b * (1.0 - level.z));
        }
    }
    // The diffuse map in the paint's colour, then the second layer (a livery or decals) over it, by its alpha and
    // matDiffuseColor2's strength, in matDiffuseColor2's colour; the vertex AO over both.
    float3 base = diffuse.rgb * paint;
    if (material.spec_place.z > 0.5) {
        base = lerp(base, material.layer.rgb * layer.rgb, material.layer.w * layer.a);
    }
    base *= occlusion;

    // Dirt: how much of it shows, by the dirt map, the level and the vertex blue; its colour over the paint, and the
    // map's own over that where it is dirtiest. Its green roughens the surface, taking the specular away.
    float roughness = 0.0;
    if (material.dirt_colour.w > 0.5) {
        float masked = (1.0 - level.z) * input.colour0.b;
        float spread = (1.0 - level.z) * (masked - 1.0) + 1.0;
        float amount = dirt.x * level.x * spread;
        roughness = dirt.y * level.x * spread;
        base = lerp(base, level.y * material.dirt_colour.rgb, amount);
        base = lerp(base, (float3)dirt.z, masked * level.x);
    }

    // Specular, as the shader's own program writes it: the vertex AO times a scale, the specular map's part and the
    // roughness; the power from a scale and the map; fresnel a constant or the map's.
    float rr = specular_sample.r * specular_sample.r;
    float gg = specular_sample.g * specular_sample.g;
    float weighed = dot(float3(rr, gg, specular_sample.b), material.mask.xyz);
    uint4 model = (uint4)(material.spec_model + 0.5);
    float map = 1.0;
    if (model.x == 1u) {
        map = weighed;
    } else if (model.x == 2u) {
        map = rr;
    }
    float rough = 1.0;
    if (model.y == 1u) {
        rough = 1.0 - roughness;
    } else if (model.y == 2u) {
        rough = level.z;
    }
    surface.intensity = occlusion * material.specular.z * map * rough;
    float power = 1.0;
    if (model.z == 1u) {
        power = specular_sample.a;
    } else if (model.z == 2u) {
        power = gg;
    }
    surface.power = material.specular.y * power;
    surface.fresnel = (model.w == 1u ? 1.0 - specular_sample.b : material.specular.x);
    // The second lobe: paints weigh it by the masked map and take its exponent from the map's alpha; the others from
    // red and green.
    float lobe_strength = (float)0;
    float lobe_exponent = (float)0;
    if (material.vehicle.x > 0.5) {
        lobe_strength = occlusion * 0.75 * level.w * weighed;
        lobe_exponent = specular_sample.a * 15.0;
    } else {
        lobe_strength = 0.6 * occlusion * rr * level.w;
        lobe_exponent = gg * 20.0;
    }

    // The second lobe, a paint's sheen: lit from the sun swung towards overhead by DirLerp, and kept in the albedo.
    if (material.vehicle.y > 0.5) {
        float3 towards = normalize(lerp(to_light, float3(0.0, 0.0, 1.0), material.specular2.w));
        float3 half_vector = normalize(view + towards);
        float sheen = pow(saturate(dot(normal, half_vector) + 1e-8), lobe_exponent + 1e-8);
        base = min(base + material.specular2.rgb * lobe_strength * sheen, (float3)240.0);
    }

    surface.base = base;
    surface.ambient = occluded(occlusion, gta_occlusion().y);
    surface.reflection = 1.0;
    surface.alpha = diffuse.a * input.colour0.a;
    return surface;
}

// The natural ambient scale a deferred shader stores, gLightArtificialIntAmbient0.w plus globalScalars.z times the
// vertex's occlusion: taken as one less the timecycle's occlusion multiplier for the kind of thing it is, plus the
// multiplier times the occlusion, so the multiplier is the occlusion's share.
float occluded(float occlusion, float multiplier)
{
    return 1.0 - multiplier * (1.0 - saturate(occlusion));
}

// PS_DeferredPedTextured's alpha: the diffuse map's; the diffuse-only programs' by the vertex alpha; hair's by its
// noise and AnisotropicAlphaBias, and the _mask shaders' mask. The _palette shaders' alpha is the palette index, and
// solid where it is one.
float ped_alpha(SurfaceOutput input, float4 diffuse, float4 noise, float4 mask)
{
    uint ped = uint(material.ped.x + 0.5);
    float alpha = diffuse.a;
    if (ped == 2u) {
        alpha *= input.colour0.a;
    } else if (ped == 3u) {
        alpha *= saturate(material.hair_colour.w + 2.0 * noise.w);
        if (material.ped.w > 0.5) {
            alpha *= mask.x;
        }
    }
    if (material.ped.z > 0.5) {
        float index = floor(diffuse.a * 255.01);
        if (index >= 32.0 && index <= 160.0) {
            alpha = 1.0;
        }
    }
    return alpha;
}

float kajiya(float3 towards, float3 view, float3 strand);

// PS_DeferredPedTextured at rest, as the ped programs compile it, without what the game sets as a ped lives: no
// damage, blood or tattoos, dry, its wrinkles relaxed, no snow, fat or sweat, its colour scales at one, the dynamic
// bake at the timecycle's default (0.5, 1). The vertex colour's red is ambient occlusion; its green weighs the rim
// light, bends the normal towards the view where it is darkest, and sets the reflection's scale.
Surface ped_surface(SurfaceOutput input, uint ped, float4 diffuse, float4 specular_sample, float4 noise1, float4 noise2, float3 bumped, float3 view)
{
    Surface surface = (Surface)0;
    float green = input.colour0.g;
    // The diffuse-only programs read neither the bump map nor the specular map: the vertex normal, on the side seen.
    float side = (dot(bumped, input.normal) >= 0.0 ? 1.0 : -1.0);
    float3 normal = (ped == 2u ? normalize(input.normal) * side : bumped);
    float n_dot_v = saturate(dot(view, normal));

    // The rim light: light_ped_rim_mult times the vertex green above 10, towards the silhouette and away from the
    // ground; hair's is broader. The diffuse-only programs and the forward ped_alpha have none.
    bool rims = material.ped.y > 0.5 && ped != 2u;
    float rim_weight = (rims ? saturate((green - 10.0 / 255.0) * (245.0 / 255.0) * gta_occlusion().w) : 0.0);
    float upward = saturate(0.5 * normal.z + 0.2) / 0.7;
    float t = saturate(2.5 * (0.5 - n_dot_v));
    float rim = t * t * (3.0 - 2.0 * t) * upward * rim_weight;
    if (ped == 3u) {
        rim = (0.5 + 0.4 * (1.0 - n_dot_v)) * upward * rim_weight;
    }
    surface.base = diffuse.rgb * (1.0 + rim);

    // Specular: the map's red squared by specularIntensityMult, its green squared by specularFalloffMult, and
    // specularFresnel; the diffuse-only programs write none, and a fresnel of 0.98.
    surface.intensity = specular_sample.r * specular_sample.r * material.specular.z;
    surface.power = specular_sample.g * specular_sample.g * material.specular.y;
    surface.fresnel = material.specular.x;
    if (ped == 2u) {
        surface.intensity = 0.0;
        surface.power = 0.0;
        surface.fresnel = 0.98;
    }

    // Skin and clothes: the normal bent towards the view by one less 25.5 times the vertex green, so only the darkest
    // greens bend it.
    surface.normal = normal;
    if (rims && ped == 1u) {
        surface.normal = normalize(lerp(normal, view, saturate(1.0 - 25.5 * green)));
    }

    // Hair: two highlights along the strands (the binormal), each nudged off it by the noise, lit from the camera's
    // axis rather than the sun. Where the specular map's blue marks hair they scale the specular intensity, and the
    // second tints the albedo in anisotropicSpecularColour.
    if (ped == 3u) {
        float3 strand = normalize(input.binormal);
        float3 across = normalize(input.normal);
        float3 axis = -scene.forward.xyz;
        float s1 = kajiya(axis, view, normalize(strand + (0.2 * noise2.x - 0.1) * across));
        float s2 = kajiya(axis, view, normalize(strand + (0.2 * noise2.y - 0.1) * across));
        float second = pow(s2, material.hair.w + 16.0);
        float aniso = material.hair.x * pow(s1, material.hair.z + 8.0) + material.hair.y * second;
        if (specular_sample.b < 1.0 / 32.0) {
            surface.base += 0.5 * second * material.hair_colour.rgb;
            surface.intensity *= aniso * noise1.x;
        }
    }

    // The natural ambient: the ped occlusion multiplier's share of the vertex occlusion, times the dynamic bake, which
    // lights what faces up more (one and a half straight up, a half straight down).
    float bake = 0.5 + (0.5 * normal.z + 0.5);
    surface.ambient = 1.0 - gta_occlusion().z + gta_occlusion().z * saturate(input.colour0.r) * bake;

    // The reflection's scale: the vertex green plus 135, cubed, stored with the specular map's blue marking skin
    // (13 to 15 sixteenths) in the G-buffer's last channel, which the lighting decodes and squares.
    float scale = 1.0;
    if (ped == 1u) {
        float x = saturate(pow(green + 135.0 / 255.0, 3.0));
        bool skin = abs(16.0 * specular_sample.b - 14.0) <= 1.0;
        scale = (skin ? saturate(2.0 * x * 127.0 / 255.0) : saturate(2.0 * ((x + 260.0 / 255.0) * 127.0 / 255.0 - 0.5)));
    }
    surface.reflection = scale * scale;
    return surface;
}

// The hair programs' highlight for a strand's direction: the sine between the strand and the light times that between
// the strand and the view, less the cosines' product.
float kajiya(float3 towards, float3 view, float3 strand)
{
    float l = dot(towards, strand);
    float v = dot(view, strand);
    return abs(sqrt(saturate(1.0 - l * l)) * sqrt(saturate(1.0 - v * v)) - l * v);
}

// The game's lighting passes (Gta5/lighting.hlsl's gta_lit) over what a family wrote, with the ambient scale the family's
// deferred shader stores, which the ambient pass squares (the G-buffer holds up to two). Then emissive, which the game
// adds in its ambient pass.
float3 lit(SurfaceOutput input, Surface surface, float4 diffuse, float3 view, float3 to_light, float shadow)
{
    float scale = clamp(surface.ambient, 0.0, 2.0);
    float artificial = clamp(surface.artificial, 0.0, 2.0);
    float3 colour = gta_lit(surface.base, surface.normal, view, surface.intensity, surface.power, surface.fresnel, scale * scale, shadow,
        surface.reflection, artificial * artificial);

    // Emissive: the vertex colour's blue by the diffuse alpha and emissiveMultiplier, and the night-only shaders' by
    // the day/night balance, stored as a sixteenth and brought back, facing the camera.
    float3 glow = (float3)0.0;
    if (material.options.w > 0.5) {
        float3 albedo = surface.base * surface.base;
        float night = (material.environment.z > 0.5 ? light.reflection.y : 1.0);
        float stored = saturate(input.colour0.b / 16.0 * diffuse.a * material.mask.w * night);
        glow = albedo * stored * 16.0 * saturate(dot(surface.normal, view));
    }
    return colour + glow;
}

float3 tree_foliage_light(float3 place, float3 stored, float3 original, float3 view, float intensity, float power, float fresnel_value, float ambient_scale, float artificial_scale, float falloff);

// The game's tree shaders' pixel programs, then their light. The game draws its cut-outs with sub-sampled alpha (its
// default on PC, with no MSAA): the _SubSampleAlpha programs, checked against Enhanced's. What they write to the G-buffer:
//   - Coverage: the diffuse map's alpha ramped from nought at 0.1 to whole at 0.75, a pixel kept where it is above the
//     game's 3x3 dither (tree_dither), which its TAA then averages. So a far billboard, whose atlas's small mips have
//     blurred every cell's alpha to a little above nought, keeps only the few pixels its blur leaves above 0.1.
//   - Colour and alpha: the diffuse map, tinted by the palette (the foliage's tint takes the palette's alpha too); the
//     alpha (the foliage's ramped as above) AlphaScale times the map's (times the tint's), doubled, and cut out where it
//     is no more than AlphaTest.
//   - The normal: the normal map's in the vertex frame (the foliage's with one), else the vertex's, pulled up towards Z
//     by one less UseTreeNormals; the billboards' as their vertex shader left it.
//   - Specular: the specular map's mask by specularIntensityMult and its alpha by specularFalloffMult, the intensity
//     stored four times over (so only a quarter of it fits) and read back squared; specularFresnel. The _lod shaders write
//     none, the billboards an exponent of 512 and a fresnel of 0.4999.
//   - SelfShadowing (one for the billboards), which the light multiplies the shadow by; the ambient scales, the foliage's
//     from the vertex alpha (how deep in the tree), the others' from the vertex red and green; ShadowFalloff.
// The billboards are lit as any other surface. The rest are lit by the game's foliage pass, PS_directional_scatter: the
// normal turned to face the sun; with ShadowFalloff above nought, the specular, its exponent and the reflection scaled
// by the shadow, and the light through the leaves added (the scatter): the shadow map's depth under the first caster by
// ShadowFalloff and 100 squared, s; then max(0.49 - N.L, 0) times the ambient by 0.14 plus exp(-s^2), in the sun's colour,
// on the albedo. Without it (PS_directional_backlit), what faces away is lit in the sun's colour tinted a quarter of the
// way to white from the albedo (trees store a skin blend of one), the ambient and reflection by the normal as it was.
float4 shade_tree(SurfaceOutput input, float4 diffuse, float4 bump, float4 specular_sample)
{
    uint program = uint(material.tree.x + 0.5);
    if (tree_dither(input.position.xy) > saturate((diffuse.a - 0.1) / 0.65)) {
        discard;
    }
    float4 colour = diffuse;
    // The foliage's alpha test takes the ramped alpha, a 255th over.
    if (program == 1u) {
        colour.a = saturate((diffuse.a - 0.1) / 0.65 + 1.0 / 255.0);
    }
    float alpha_tint = 1.0;
    if (material.extra.y > 0.5 && program != 3u) {
        alpha_tint = input.tint_alpha;
        if (program == 1u) {
            colour *= float4(input.tint, input.tint_alpha);
        } else {
            colour = float4(colour.rgb * input.tint, colour.a);
        }
    }
    float alpha = 2.0 * material.tree.z * colour.a * alpha_tint;
    if (alpha <= material.tree.w) {
        discard;
    }

    float3 up = float3(0.0, 0.0, 1.0);
    float3 normal = input.normal;
    if (program == 1u && material.options.x > 0.5) {
        float2 xy = bump.xy * 2.0 - 1.0;
        float z = sqrt(abs(1.0 - dot(xy, xy)));
        float scale = max(0.001, material.specular.w);
        normal = normalize(scale * xy.x * input.tangent + scale * xy.y * input.binormal + z * input.normal);
    }
    if (program != 3u) {
        normal = lerp(up, normal, material.tree_shade.x);
    }
    normal = normalize(normal);

    float level = material.specular.z;
    float power = material.specular.y;
    if (material.options.y > 0.5) {
        level *= dot(specular_sample.rgb, material.mask.xyz);
        power *= specular_sample.a;
    }
    float stored = saturate(4.0 * level);
    float intensity = stored * stored;
    power = min(power, 512.0);
    float fresnel_value = material.specular.x;

    float natural = input.colour0.r;
    float artificial = input.colour0.g;
    if (program == 1u) {
        natural = input.colour0.a;
        artificial = input.colour0.a;
    }
    // Each by its placement's scale.
    natural *= 1.0 - input.ambient_cut.x;
    artificial *= 1.0 - input.ambient_cut.y;
    float ambient = clamp(occluded(natural, gta_occlusion().x), 0.0, 2.0);
    float artificial_scale = clamp(artificial, 0.0, 2.0);
    float3 view = normalize(scene.eye.xyz - (input.place + scene.origin.xyz));
    // ShadowFalloff as the G-buffer holds it, beside a skin blend of nought.
    float falloff = material.tree_shade.z * (1.0 - 2.0 / 255.0);
    if (program == 3u) {
        float shadow = sun_shadow(input.place, normal) * material.tree_shade.y;
        return float4(gta_lit(colour.rgb, normal, view, intensity, power, fresnel_value, ambient * ambient, shadow, falloff,
            artificial_scale * artificial_scale), 1.0);
    }
    return float4(tree_foliage_light(input.place, colour.rgb, normal, view, intensity, power, fresnel_value, ambient * ambient,
        artificial_scale * artificial_scale, falloff), 1.0);
}

// The game's foliage light (PS_directional_scatter, or PS_directional_backlit without a falloff) over a tree's G-buffer:
// gta_lit's directional and ambient arithmetic with the normal turned to the sun, as above.
float3 tree_foliage_light(float3 place, float3 stored, float3 original, float3 view, float intensity, float power, float fresnel_value, float ambient_scale, float artificial_scale, float falloff)
{
    float3 to_light = normalize(light.sun_direction.xyz);
    bool behind = dot(original, to_light) < 0.0;
    float3 normal = (behind ? -original : original);
    bool scatter = falloff > 0.0;
    float shadow = sun_shadow(place, normal) * material.tree_shade.y;
    float3 albedo = stored * stored;
    float spec = saturate(intensity);
    float p = clamp(power, 0.0, 512.0);
    float reflection_scale = falloff;
    float3 sun_colour = light.sun_colour.rgb;
    // The ambient and reflection's normal: the turned one when scattering, the original when back-lit.
    float3 around = normal;
    if (scatter) {
        spec *= shadow;
        p *= shadow;
        reflection_scale *= shadow;
    } else {
        if (behind) {
            sun_colour *= lerp(albedo, (float3)1.0, 0.25);
        }
        around = original;
    }
    float exponent = 3.0 * min(p, 500.0) + 558.0 * max(0.0, p - 500.0);
    float3 half_vector = normalize(to_light + view);
    float n_dot_l = saturate(dot(normal, to_light));
    float h_dot_l = saturate(dot(half_vector, to_light));
    float n_dot_h = saturate(dot(normal, half_vector) + 1e-8);
    float kept = 1.0 - fresnel(fresnel_value, saturate(dot(normal, view))) * spec;
    float highlight = (exponent + 2.0) / 8.0 * pow(n_dot_h, exponent + 1e-8) * fresnel(fresnel_value, h_dot_l);
    float3 sun = sun_colour * shadow * (albedo * kept * n_dot_l + (float3)(n_dot_l * spec * highlight));
    float3 ambient = albedo * kept * (timecycle_ambient(around) * ambient_scale + gta_artificial_ambient(around) * artificial_scale);
    occludable(ambient, 1.0, around, albedo);
    float3 reflection = gta_reflection(around, view, exponent, 1.0 - kept) * max(ambient_scale, artificial_scale) * reflection_scale;
    float3 local = gta_local_lights(albedo, kept, spec, exponent, fresnel_value, normal, view) + gta_lod_lights(albedo, kept, normal);
    float3 through = (float3)0.0;
    if (scatter) {
        float s = falloff * 10000.0 * tree_scatter_depth(place, normal);
        float amount = max(0.49 - dot(normal, to_light), 0.0);
        through = amount * (ambient * 0.14 + (float3)(exp(-s * s))) * light.sun_colour.rgb * albedo;
    }
    return sun + ambient + reflection + local + through;
}
