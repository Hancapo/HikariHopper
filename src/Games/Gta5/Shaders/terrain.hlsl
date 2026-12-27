// GTA V's terrain, as its terrain_cb_* shaders draw it: PS_TexturedDeferred over four layers, each a diffuse map and
// a bump map, mixed by three weights. The terrain writes what the game writes to its G-buffer, for dry weather, and is
// lit with the game's lighting passes (Gta5/lighting.hlsl's gta_lit), as Gta5/surface.hlsl's families are.
// Scene comes from Scene/scene.hlsl, the light from Scene/light.hlsl.
//
// The weights (x, y, z) come from the vertex's second colour (the cb shaders), from a lookup map on the second UV set
// (_cm), or from the lookup map pulled towards the second colour by the first colour's alpha (_2tex_blend). They mix
// the layers as
//   layer 0 (1-x)(1-y)(1-z), layer 1 (1-x)(1-y)z, layer 2 (1-x)y(1-z), layer 3 (1-x)yz,
// the diffuse maps by the weights saturated, the bump maps by them as they are. The layers are on the first UV set,
// but for _2tex, which reads layers 1 to 3 on the second.
//
// The _pxm shaders add parallax occlusion mapping: each layer's height map (weighted as its bump map) is marched along
// the view in tangent space, near the camera only, and the layers are read where the view meets the heights. Their
// vertices carry the parallax controls in the set after their UVs. The _spm ones read a specular map from the height
// maps' green.
//
// What the game writes to the G-buffer's self-shadow (gBuffer2.w), which its directional pass multiplies the sun by,
// is a bump self-shadow from the vertex's angle to the sun and the albedo's brightness, and near the camera the
// parallax's own.

struct Terrain {
    // specularIntensityMult, specularFalloffMult, bumpiness, fresnel (the program's 0.98).
    float4 specular;
    // Where the weights come from (0 the vertex, 1 the lookup map blended with the vertex, 2 the lookup map), has bump
    // maps (the _lod shaders don't), has a tint palette, tintPaletteSelector.
    float4 options;
    // Layers 1 to 3 on the second UV set (_2tex), bumpSelfShadowAmount, has parallax (_pxm), parallaxSelfShadowAmount.
    float4 layers;
    // heightScale0 to 3, then heightBias0 to 3.
    float4 height_scale;
    float4 height_bias;
    // Has a specular map (_spm), specularIntensityMultSpecMap, specIntensityAdjust, specularFalloffMultSpecMap.
    float4 spec_map;
    // specFalloffAdjust, globalHeightScale.
    float4 spec_map2;
};

#ifdef HH_INDIRECT
ConstantBuffer<Terrain> terrainHeap[] : register(b0, space110);
#define terrain terrainHeap[materialBase + 1]
#else
ConstantBuffer<Terrain> terrain : register(b0, space2);
#endif
static const SamplerState terrain_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(diffuse0, 2);
MATERIAL_TEXTURE(diffuse1, 3);
MATERIAL_TEXTURE(diffuse2, 4);
MATERIAL_TEXTURE(diffuse3, 5);
MATERIAL_TEXTURE(bump0, 6);
MATERIAL_TEXTURE(bump1, 7);
MATERIAL_TEXTURE(bump2, 8);
MATERIAL_TEXTURE(bump3, 9);
MATERIAL_TEXTURE(lookup_map, 10);
MATERIAL_TEXTURE(tint_palette, 11);
static const SamplerState palette_sampler = samplers[samplerIndices1[12]];
MATERIAL_TEXTURE(height0, 13);
MATERIAL_TEXTURE(height1, 14);
MATERIAL_TEXTURE(height2, 15);
MATERIAL_TEXTURE(height3, 16);

struct TerrainInput {
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float2 uv1 : LOC4;
    float4 colour0 : LOC5;
    float4 colour1 : LOC6;
    float2 uv2 : LOC7;
};

struct TerrainOutput {
    float4 position : SV_Position;
    // Relative to the scene's origin.
    float3 place : LOC0;
    float3 normal : LOC1;
    float3 tangent : LOC2;
    float3 binormal : LOC3;
    // The first UV set, then the second.
    float4 uv : LOC4;
    // Natural and artificial ambient (red and green), and the _2tex_blend shaders' blend in alpha.
    float4 colour0 : LOC5;
    // The layer weights.
    float4 colour1 : LOC6;
    // The tint palette's colour, white for untinted shaders.
    float3 tint : LOC7;
    // Drawn into the reflection map: how far into the hemisphere being drawn the point is; behind it below zero.
    float hemisphere : LOC8;
    // The _pxm shaders' parallax controls: how much of the height to keep (one less x), and how flat a view may go
    // before the parallax stops growing (one less y).
    float2 controls : LOC9;
    // How far the point is from 8 m ahead of the camera, which sets how much parallax there is.
    float distance : LOC10;
    // The vertex's angle to the sun less bumpSelfShadowAmount, times nine: the bump self-shadow's start.
    float bump_shadow : LOC11;
    // The interior room it's in (Gta5/lighting.hlsl's use_room): nought outside, and in the viewer.
    nointerpolation float4 room : LOC12;
    // Its placement's level of detail fade (Scene/light.hlsl's lod_fade_keeps): none in the viewer.
    nointerpolation float2 lod_fade : LOC13;
};

// The camera's reflection map being drawn, as Gta5/surface.hlsl reads it.
struct ReflectionView {
    float4 eye;
    float4 side;
};

ConstantBuffer<ReflectionView> reflection_view : register(b0, space4);

TerrainOutput terrain_vertex(TerrainInput input);

TerrainOutput vs_terrain(TerrainInput input)
{
    TerrainOutput output = terrain_vertex(input);
    output.position = mul(float4(input.position, 1.0), scene.view_projection);
    return output;
}

// Into the reflection map, as Gta5/surface.hlsl's vs_surface_paraboloid.
TerrainOutput vs_terrain_paraboloid(TerrainInput input)
{
    TerrainOutput output = terrain_vertex(input);
    float3 offset = input.position - reflection_view.eye.xyz;
    float distance = max(length(offset), 1e-5);
    float3 d = offset / distance;
    float side = reflection_view.side.x;
    float z = d.z * side;
    float2 p = d.xy / max(1.0 + z, 1e-3);
    output.position = float4(p.x * side, p.y, saturate(distance / reflection_view.eye.w), 1.0);
    output.hemisphere = z;
    return output;
}

TerrainOutput terrain_vertex(TerrainInput input)
{
    TerrainOutput output = (TerrainOutput)0;
    output.hemisphere = 1.0;
    output.room = (float4)0.0;
    output.place = input.position;
    output.normal = normalize(input.normal);
    output.tangent = input.tangent.xyz;
    output.binormal = cross(input.tangent.xyz, output.normal) * input.tangent.w;
    output.uv = float4(input.uv0, input.uv1);
    output.colour0 = input.colour0;
    output.colour1 = input.colour1;
    output.controls = input.uv2;
    // As VS_TransformDeferred: the distance to a point 8 m ahead of the camera, and the bump self-shadow's start.
    output.distance = length(scene.eye.xyz + 8.0 * scene.forward.xyz - (input.position + scene.origin.xyz));
    output.bump_shadow = (saturate(dot(output.normal, light.sun_direction.xyz)) - terrain.layers.y) * 9.0;
    // The _tnt shaders: the palette read at the vertex blue's column, the selector's row.
    output.tint = (float3)1.0;
    if (terrain.options.z > 0.5) {
        output.tint = tint_palette.SampleLevel(palette_sampler, float2(input.colour0.b, terrain.options.w), 0.0).rgb;
    }
    return output;
}

// The HDR pass's targets: the colour, and no sub-sampled alpha (the terrain is never cut out), so none is left under
// it by a cut-out it hides.
struct TerrainTargets {
    float4 colour : SV_Target0;
    float sub_sampled : SV_Target1;
    // And what the world's ambient occlusion takes back out (Scene/light.hlsl's occludable).
    float4 ambient : SV_Target2;
    float4 normal : SV_Target3;
};

TerrainTargets MakeTerrainTargets(float4 colour, float sub_sampled, float4 ambient, float4 normal)
{
    TerrainTargets value = { colour, sub_sampled, ambient, normal };
    return value;
}

float4 shade_terrain(TerrainOutput input);

TerrainTargets fs_terrain(TerrainOutput input)
{
    use_local_lights(input.position.xy, input.place);
    use_room(input.room);
    // Left out after shading, which needs uniform control flow.
    float4 colour = shade_terrain(input);
    if (!lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    return MakeTerrainTargets(colour, 0.0, occludable_ambient, occludable_normal);
}

// Into the reflection map: what is behind the hemisphere is left out, after shading.
float4 fs_terrain_reflected(TerrainOutput input) : SV_Target0
{
    float4 colour = shade_terrain(input);
    if (input.hemisphere < 0.0) {
        discard;
    }
    return colour;
}

// The four layers' shares for weights (x, y, z).
float4 shares(float3 w)
{
    float a = (1.0 - w.x) * (1.0 - w.y);
    float b = (1.0 - w.x) * w.y;
    return float4(a * (1.0 - w.z), a * w.z, b * (1.0 - w.z), b * w.z);
}

// The layers' heights, weighted, with the parallax offset added to each layer's UV set.
float height_at(float4 uv, float2 offset, float4 s)
{
    float2 first = uv.xy + offset;
    float2 rest = (terrain.layers.x > 0.5 ? uv.zw : uv.xy) + offset;
    return height0.SampleLevel(terrain_sampler, first, 0.0).x * s.x
        + height1.SampleLevel(terrain_sampler, rest, 0.0).x * s.y
        + height2.SampleLevel(terrain_sampler, rest, 0.0).x * s.z
        + height3.SampleLevel(terrain_sampler, rest, 0.0).x * s.w;
}

struct Parallax {
    float2 offset;
    float shadow;
};

// PS_TexturedDeferred's parallax occlusion mapping, as the _pxm programs compile it: none past 20 m from the point
// ahead of the camera, fewer steps further off and the more the view faces the surface (from pomWeights), and the
// height fading out from 13 m to 20 m. The march stops at the first step under the heights and meets them between
// that step and the last; a self-shadow is then marched towards the light, when its tangent-space direction leans
// along the normal, as the program tests it.
Parallax parallax(TerrainOutput input, float3 weights)
{
    Parallax result = (Parallax)0;
    result.offset = (float2)0.0;
    result.shadow = 1.0;
    if (terrain.layers.z < 0.5) {
        return result;
    }
    float3 n = input.normal;
    float3 v = scene.eye.xyz - (input.place + scene.origin.xyz);
    float n_dot_v = saturate(dot(normalize(v), normalize(n)));
    float3 view = float3(dot(input.tangent, v), dot(input.binormal, v), dot(n, v));
    float keep = 1.0 - saturate(input.controls.x);
    float flattest = 1.0 - clamp(input.controls.y, 0.1, 1.0);
    float near = saturate(input.distance * 0.05);
    float fade = saturate((input.distance - 13.0) / 7.0);

    float pom_weights[5] = { 1.0, 0.8, 0.5, 0.1, 0.0 };
    float weight = 0.0;
    if (near != 1.0) {
        float f = near * 5.0;
        int i = clamp(int(f), 0, 4);
        int j = clamp(i + 1, 0, 4);
        weight = lerp(pom_weights[i], pom_weights[j], f - float(int(f)));
    }
    float steps_f = weight * (27.0 - 24.0 * n_dot_v);
    int steps = int(steps_f);
    if (steps < 1) {
        return result;
    }
    float amount = (1.0 - fade) * keep * saturate(steps_f - 1.0) * saturate((n_dot_v - 0.1) * 4.0) * terrain.spec_map2.y;
    if (amount <= 0.0) {
        return result;
    }
    float4 s = shares(weights);
    float scale = dot(terrain.height_scale, s) * amount;
    if (scale == 0.0) {
        return result;
    }
    float bias = dot(terrain.height_bias, s);
    float step = 1.0 / float(steps);
    float3 tangent_view = normalize(view);
    float lean = max((flattest == 0.0 ? 0.1 : flattest), tangent_view.z);
    float2 reach = -tangent_view.xy / lean * scale;
    float2 start = bias * amount * (tangent_view.xy / lean);
    float2 advance = reach * step;

    float h0 = height_at(input.uv, (float2)0.0, s) + 1e-6;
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
        h = height_at(input.uv, offset, s);
    }
    float after = layer - h;
    float before = previous_layer - previous_h;
    float t = 1.0;
    if (before - after != 0.0) {
        t = (before * layer - after * previous_layer) / (before - after);
    }
    result.offset = (1.0 - t) * reach + start;

    // The self-shadow, towards the way the light travels (gDirectionalLight) in tangent space.
    float3 travel = -light.sun_direction.xyz;
    float3 towards = normalize(float3(dot(input.tangent, travel), dot(input.binormal, travel), dot(n, travel)));
    if (dot(n, towards) > 0.0 && terrain.layers.w > 0.0) {
        float2 along = towards.xy / towards.z * scale;
        float deepest = 0.0;
        for (int k = 0; k < 7; k++) {
            float f = 1.0 - float(k) / 7.0;
            deepest = max(deepest, (height_at(input.uv, along * f, s) - h0 - f) * float(k + 1));
        }
        result.shadow = 1.0 - terrain.layers.w * saturate(deepest);
    }
    return result;
}

float4 shade_terrain(TerrainOutput input)
{
    // The weights, from where the shader takes them.
    float3 lookup = lookup_map.Sample(terrain_sampler, input.uv.zw).rgb;
    uint source = uint(terrain.options.x + 0.5);
    float3 weights = input.colour1.rgb;
    if (source == 1u) {
        weights = lerp(lookup, input.colour1.rgb, input.colour0.a);
    } else if (source == 2u) {
        weights = lookup;
    }
    float4 diffuse_shares = shares(saturate(weights));
    float4 bump_shares = shares(weights);

    // Where the layers are read: their UV sets, moved by the parallax.
    Parallax par = parallax(input, weights);
    float2 first = input.uv.xy + par.offset;
    float2 rest = (terrain.layers.x > 0.5 ? input.uv.zw : input.uv.xy) + par.offset;
    float4 d0 = diffuse0.Sample(terrain_sampler, first);
    float4 d1 = diffuse1.Sample(terrain_sampler, rest);
    float4 d2 = diffuse2.Sample(terrain_sampler, rest);
    float4 d3 = diffuse3.Sample(terrain_sampler, rest);
    float4 b0 = bump0.Sample(terrain_sampler, first);
    float4 b1 = bump1.Sample(terrain_sampler, rest);
    float4 b2 = bump2.Sample(terrain_sampler, rest);
    float4 b3 = bump3.Sample(terrain_sampler, rest);
    float4 h0 = height0.Sample(terrain_sampler, first);
    float4 h1 = height1.Sample(terrain_sampler, rest);
    float4 h2 = height2.Sample(terrain_sampler, rest);
    float4 h3 = height3.Sample(terrain_sampler, rest);

    // Albedo as stored: the layers mixed, by the tint palette's colour for the _tnt shaders.
    float3 stored = (d0.rgb * diffuse_shares.x + d1.rgb * diffuse_shares.y + d2.rgb * diffuse_shares.z + d3.rgb * diffuse_shares.w) * input.tint;

    // The normal: the layers' bump XY mixed, Z rebuilt from it, XY scaled by bumpiness (at least 0.001) in the
    // tangent frame.
    float3 normal = normalize(input.normal);
    if (terrain.options.y > 0.5) {
        float2 mixed = b0.xy * bump_shares.x + b1.xy * bump_shares.y + b2.xy * bump_shares.z + b3.xy * bump_shares.w;
        float2 xy = mixed * 2.0 - 1.0;
        float z = sqrt(abs(1.0 - dot(xy, xy)));
        float scale = max(0.001, terrain.specular.z);
        normal = normalize(scale * xy.x * input.tangent + scale * xy.y * input.binormal + z * input.normal);
    }

    // Specular: specularIntensityMult squared, specularFalloffMult as the power, and the fixed fresnel (dry; the
    // game's wetness raises both where it rains). The _spm shaders take both from the height maps' green instead,
    // squared less one, by their adjustments.
    float intensity = terrain.specular.x * terrain.specular.x;
    float power = terrain.specular.y;
    if (terrain.spec_map.x > 0.5) {
        float green = dot(float4(h0.g, h1.g, h2.g, h3.g), bump_shares);
        float a = green * green - 1.0;
        intensity = (a * terrain.spec_map.z + 1.0) * terrain.spec_map.y;
        power = terrain.spec_map.w * (a * terrain.spec_map2.x + 1.0);
    }

    // The self-shadow the directional pass multiplies the sun by: the bump self-shadow, kept off bright albedo; near
    // the camera, the _pxm shaders' parallax self-shadow in its place.
    float bump_shadow = saturate(input.bump_shadow - 0.5 + dot(stored, float3(1.2750001, 4.2923002, 0.43260002)));
    float self_shadow = bump_shadow;
    if (terrain.layers.z > 0.5) {
        float near = saturate(input.distance * 0.05);
        if (near != 1.0) {
            self_shadow = (near > 0.8 ? lerp(par.shadow, bump_shadow, (near - 0.8) * 5.0) : par.shadow);
        }
    }

    // The natural ambient the program stores is the draw's ambient level plus the vertex red, unscaled (where the
    // other families scale the red by the occlusion multiplier): taken here as one less the multiplier, plus the red.
    float ambient = saturate(1.0 - gta_occlusion().x + input.colour0.r);

    float3 view = normalize(scene.eye.xyz - (input.place + scene.origin.xyz));
    float shadow = sun_shadow(input.place, normalize(input.normal)) * self_shadow;
    float artificial = saturate(input.colour0.g);
    return float4(gta_lit(stored, normal, view, intensity, power, terrain.specular.w, ambient * ambient, shadow, 1.0, artificial * artificial), 1.0);
}
