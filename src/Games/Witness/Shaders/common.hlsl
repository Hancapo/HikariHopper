// What The Witness' material programs share: their bindings, the vertex stage, and the game's lighting of a surface:
// the sun with its shadow, the light baked into its lightmap, and the light probe near the camera. Each program's file
// follows it and defines witness_shade, the colour and alpha its pixel ends up with. Put after Witness/frame.hlsl.

struct WitnessParams {
    // The colour, and light of its own.
    float4 colour;
    // The gloss exponent, and how metallic it is; then the decal's scroll.
    float4 specular;
    // A plant's: how far its shadow is taken along the sun, and the slope and offset its edge-on cards fade by.
    float4 foliage;
    // How sharply the layers blend.
    float4 blend;
    // How much of the island's colours each layer takes.
    float4 tint;
    // Whether it has a lightmap, whether that's read at its vertices, which half of the island's colour map it reads, and
    // whether it takes its entity's colour (two for a plant, over its map's mean).
    float4 flags;
    // The mean colour of each layer's colour map.
    float4 mean0;
    float4 mean1;
    float4 mean2;
};

#ifdef HH_INDIRECT
ConstantBuffer<WitnessParams> materialHeap[] : register(b0, space110);
#define material materialHeap[materialBase + 1]
#else
ConstantBuffer<WitnessParams> material : register(b0, space2);
#endif
static const SamplerState material_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(colour_map0, 2);
MATERIAL_TEXTURE(normal_map0, 3);
MATERIAL_TEXTURE(blend_map0, 4);
MATERIAL_TEXTURE(colour_map1, 5);
MATERIAL_TEXTURE(normal_map1, 6);
MATERIAL_TEXTURE(blend_map1, 7);
MATERIAL_TEXTURE(colour_map2, 8);
MATERIAL_TEXTURE(normal_map2, 9);
MATERIAL_TEXTURE(blend_map2, 10);
MATERIAL_TEXTURE(colour_map3, 11);
MATERIAL_TEXTURE(normal_map3, 12);
MATERIAL_TEXTURE(blend_map3, 13);

struct WitnessVertex {
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv : LOC3;
    float2 lightmap_uv : LOC4;
    float4 colour : LOC5;
};

struct WitnessVaryings {
    float4 position : SV_Position;
    // The position relative to the scene's origin.
    float3 relative : LOC0;
    float3 normal : LOC1;
    float3 tangent : LOC2;
    float3 binormal : LOC3;
    float4 uv : LOC4;
    float4 colour : LOC5;
    float3 baked : LOC6;
    nointerpolation uint placement : LOC7;
    nointerpolation float2 fade : LOC8;
};

WitnessPlacement witness_placement(uint index);
float3 witness_vertex(float3 position, float4 colour, float3 middle);
float4 witness_shade(WitnessVaryings input, bool front);

WitnessVaryings witness_project(WitnessVertex vertex, uint placement, float3 middle)
{
    WitnessVaryings output = (WitnessVaryings)0;
    output.relative = witness_vertex(vertex.position, vertex.colour, middle);
    output.position = mul(float4(output.relative, 1.0), scene.view_projection);
    output.normal = vertex.normal;
    output.tangent = vertex.tangent.xyz;
    output.binormal = cross(vertex.normal, vertex.tangent.xyz) * vertex.tangent.w;
    output.uv = float4(vertex.uv, vertex.lightmap_uv);
    output.colour = vertex.colour;
    output.placement = placement;
    output.baked = (float3)0.0;
    if (material.flags.y > 0.5) {
        output.baked = witness_baked_vertex(witness_placement(placement), vertex.lightmap_uv);
    }
    output.fade = (float2)0.0;
    return output;
}

// The first placement has no lightmap: the viewer's, and what the game lights by default.
WitnessPlacement witness_placement(uint index)
{
    if (index == 0u) {
        return MakeWitnessPlacement((float4)0.0, (float4)0.0, (float4)1.0);
    }
    return witness_placements.Load<WitnessPlacement>(index * sizeof(WitnessPlacement));
}

WitnessVaryings vs_witness(WitnessVertex vertex)
{
    return witness_project(vertex, 0u, vertex.position);
}

WitnessVaryings witness_blade(WitnessVertex stored, WorldInstance instance);

WitnessVaryings vs_witness_world(WitnessVertex stored, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    if (is_grass(instance)) {
        return witness_blade(stored, instance);
    }
    WitnessVertex vertex = stored;
    float4x4 model = instance_model(instance);
    vertex.position = (mul(float4(stored.position, 1.0), model)).xyz - scene.origin.xyz;
    vertex.normal = normalize((mul(float4(stored.normal, 0.0), instance_normal_matrix(instance))).xyz);
    vertex.tangent = float4(normalize((mul(float4(stored.tangent.xyz, 0.0), model)).xyz), stored.tangent.w * instance_handedness(instance));
    WitnessVaryings output = witness_project(vertex, uint(max(instance.n3.x, 0.0) + 0.5), model[3].xyz - scene.origin.xyz);
    output.fade = instance_lod_fade(instance);
    return output;
}

// Three bytes a placement keeps in one number.
float3 witness_unpack(float packed)
{
    uint bits = uint(packed);
    return float3(float(bits & 255u), float(bits >> 8u & 255u), float(bits >> 16u & 255u)) / 255.0;
}

// A blade of grass: its placement carries the light baked onto it, the ground's colour under it and its own, and where
// it goes as the camera leaves (WitnessGrass). Its tip takes its own colour and its foot the ground's; it's lit as the
// ground it stands on is.
WitnessVaryings witness_blade(WitnessVertex stored, WorldInstance instance)
{
    WitnessVaryings output = (WitnessVaryings)0;
    float4x4 model = instance_model(instance);
    float3 position = (mul(float4(stored.position, 1.0), model)).xyz;
    float size = length(float2(instance.m0.x, instance.m0.y));
    // Two flutters over a slow gust, more towards the tip.
    float2 flutter = (stored.colour.r * 0.4 + witness.wind.w) * float2(0.975, 0.375);
    float gust = witness_wave((dot(position.xy, witness.wind.xy) * 8.0 + witness.wind.w) * 0.193) * 4.0;
    float sway = gust - 0.25 * (witness_wave(flutter.x) + witness_wave(flutter.y));
    position -= float3(sway * size * witness.wind.xy * stored.colour.r, 0.0);
    output.relative = position - scene.origin.xyz;
    output.position = mul(float4(output.relative, 1.0), scene.view_projection);
    output.normal = normalize(cross(instance.m0.xyz, instance.m1.xyz));
    output.tangent = float3(1.0, 0.0, 0.0);
    output.binormal = float3(0.0, 1.0, 0.0);
    output.uv = float4(stored.uv, 0.0, 0.0);
    float3 ground = witness_unpack(instance.n1.w);
    float3 own = witness_unpack(instance.n2.w);
    float3 tint = lerp(ground * ground, own * own, stored.colour.a) / max(material.mean0.rgb, (float3)0.001);
    float distance = length(instance.m3.xyz - scene.eye.xyz);
    output.colour = float4(tint, saturate((instance.n3.y - distance) / max(instance.n3.y - instance.n3.x, 0.01)));
    float3 baked = witness_unpack(instance.n0.w);
    output.baked = baked * baked * instance.n3.w;
    output.placement = 0u;
    output.fade = float2(-1.0, 0.0);
    return output;
}

struct WitnessPixel {
    // From the pixel to the camera.
    float3 to_camera;
    // The interpolated normal, turned to the side seen where both are.
    float3 ground;
    float3 normal;
    float3 baked;
    // The colour the surface is multiplied by, and its own light.
    float4 tint;
};

float3 witness_unpack_normal(float4 sampled)
{
    float2 xy = 2.0 * float2(sampled.r * sampled.a, sampled.g) - 254.0 / 255.0;
    return float3(xy, sqrt(max(0.0, 1.0 - dot(xy, xy))));
}

// Whether a blade of grass is being shaded.
bool witness_is_blade(WitnessVaryings input)
{
    return input.fade.x < -0.5;
}

float3 witness_sunlight(float3 relative, float3 ground);

float4 witness_blade_shade(WitnessVaryings input, float4 texel)
{
    if (texel.a * input.colour.a < 0.4) { discard; }
    float3 ground = normalize(input.normal);
    float facing = saturate(dot(ground, witness_sun()));
    float3 sun = witness_sunlight(input.relative, ground) * facing * facing;
    return float4(saturate(texel.rgb * input.colour.rgb) * 0.78 * (sun + input.baked), 1.0);
}

// What a surface is multiplied by, and its own light: its entity's, where it has one and the material takes it.
float4 witness_colour(WitnessPlacement placement)
{
    if (material.flags.w < 0.5 || placement.atlas.w < 0.5) {
        return material.colour;
    }
    float4 colour = float4(placement.colour.rgb, placement.colour.a * 10.0);
    // A plant's is the mean it ends up with.
    if (material.flags.w > 1.5) {
        colour = float4(colour.rgb / select(material.mean0.rgb > (float3)0.0, material.mean0.rgb, (float3)1.0), colour.a);
    }
    return colour;
}

WitnessPixel witness_pixel(WitnessVaryings input, float3 tangent_normal, float side)
{
    WitnessPixel pixel = (WitnessPixel)0;
    pixel.to_camera = normalize(scene.eye.xyz - scene.origin.xyz - input.relative);
    pixel.ground = normalize(input.normal) * side;
    pixel.normal = normalize(input.tangent * tangent_normal.x + input.binormal * tangent_normal.y + pixel.ground * tangent_normal.z);
    WitnessPlacement placement = witness_placement(input.placement);
    if (material.flags.y > 0.5) {
        pixel.baked = input.baked;
    } else if (material.flags.x > 0.5) {
        pixel.baked = witness_baked(placement, input.uv.zw);
    } else {
        pixel.baked = witness.default_light.rgb;
    }
    pixel.tint = witness_colour(placement);
    return pixel;
}

// The sun's light at a point, before its angle.
float3 witness_sunlight(float3 relative, float3 ground)
{
    return witness.sun.rgb * sun_shadow(relative, ground);
}

float witness_probe_fade(float3 relative)
{
    return saturate((32.0 - distance(relative + scene.origin.xyz, scene.eye.xyz)) / 16.0) * witness.probe.w;
}

// How the light probe bends the baked light towards the bumps.
float3 witness_probe_ratio(WitnessPixel pixel, float fade)
{
    if (fade <= 0.0) {
        return (float3)1.0;
    }
    float3 bent = witness_probe.SampleLevel(reflection_sampler, -pixel.normal, 3.0).rgb;
    float3 flat = witness_probe.SampleLevel(reflection_sampler, -pixel.ground, 3.0).rgb;
    return lerp((float3)1.0, bent / max(flat, (float3)0.001), fade);
}

float witness_specular_edge(float cosine)
{
    return min(1.0, exp2(-9.0 * cosine));
}

struct WitnessLight {
    float3 diffuse;
    float3 specular;
    float3 glancing;
};

WitnessLight witness_add(WitnessLight sum, WitnessPixel pixel, float3 towards, float3 colour, float gloss)
{
    WitnessLight result = sum;
    float3 halfway = normalize(pixel.to_camera + towards);
    float facing = saturate(dot(pixel.normal, towards));
    float shine = saturate(dot(pixel.normal, halfway));
    result.diffuse += colour * 0.78 * facing * facing;
    float3 specular = colour * shine * pow(shine, max(1.0, gloss));
    result.specular += specular;
    result.glancing += specular * witness_specular_edge(dot(towards, halfway));
    return result;
}

// A solid surface: albedo's alpha says how much it shines.
float3 witness_lit(WitnessVaryings input, WitnessPixel pixel, float4 albedo)
{
    float gloss = material.specular.x;
    WitnessLight sum = (WitnessLight)0;
    if (dot(pixel.normal, witness_sun()) > 0.0) {
        sum = witness_add(sum, pixel, witness_sun(), witness_sunlight(input.relative, pixel.ground), gloss);
    }
    uint2 list = local_light_list();
    for (uint i = 0u; i < list.y; i++) {
        LocalLight source = local_lights.Load<LocalLight>((local_light_tiles.Load<uint>((list.x + i) * 4)) * sizeof(LocalLight));
        float3 ray = local_place - source.position_radius.xyz;
        float reach = saturate(length(ray) / source.position_radius.w);
        float3 towards = -normalize(ray);
        float amount = reach / max(1.0 - reach * reach, 1e-4) * 0.5 + 1.0;
        amount = 1.0 / (amount * amount);
        // The cone, soft towards its edge.
        float along = dot(-towards, source.direction_inner.xyz);
        float outer = source.outer_falloff.x;
        amount *= smoothstep(outer, max(source.direction_inner.w, outer + 1e-3), along);
        if (amount > 0.0) {
            amount *= local_shadow(source, ray, pixel.ground, dot(pixel.ground, towards));
            sum = witness_add(sum, pixel, towards, source.colour_type.rgb * amount, gloss);
        }
    }
    float fade = witness_probe_fade(input.relative);
    float k = (gloss + 2.0) / 8.0;
    if (fade > 0.0) {
        float3 mirrored = witness_probe.SampleLevel(reflection_sampler, reflect(pixel.to_camera, pixel.normal), 3.5 - 0.5 * log2(max(gloss, 1.0))).rgb;
        float3 shine = mirrored * pixel.baked * witness.probe.rgb * fade / k;
        sum.specular += shine;
        sum.glancing += shine * witness_specular_edge(dot(pixel.normal, pixel.to_camera));
    }
    sum.diffuse += pixel.baked * witness_probe_ratio(pixel, fade) * 0.39 * (1.0 + saturate(dot(pixel.normal, pixel.ground)));
    float3 colour = albedo.rgb * pixel.tint.rgb;
    float metal = saturate(material.specular.y);
    float share = 0.8 * metal;
    return colour * (sum.diffuse * (1.0 - metal) + pixel.tint.w)
        + k * ((0.03 * albedo.a + share * colour) * sum.specular + (0.97 * albedo.a + share * (1.0 - colour)) * sum.glancing);
}

// How much of a card seen edge-on is left, by the way it faces.
float witness_card_alpha(WitnessVaryings input, float alpha)
{
    float3 face = normalize(cross(ddy(input.relative), ddx(input.relative)));
    float3 to_camera = normalize(scene.eye.xyz - scene.origin.xyz - input.relative);
    float shown = saturate(material.foliage.z * min(abs(dot(face, to_camera)), 1.0) + material.foliage.w);
    return saturate(alpha + shown * shown * (3.0 - 2.0 * shown) - 1.0);
}

// The island's colours over a layer, where it takes them.
float3 witness_tinted(float3 texel, float3 relative, float3 mean, float amount)
{
    if (amount <= 0.0 || witness.sun.w < 0.5) {
        return texel;
    }
    float2 pointPos = relative.xy + scene.origin.xy;
    float4 map = witness.colour_map;
    float2 uv = float2(pointPos.x * map.x + map.z, (pointPos.y * map.x + map.w + material.flags.z) * 0.5);
    float3 island = witness_colour_map.SampleLevel(material_sampler, uv, 0.0).rgb;
    return lerp(texel, saturate(island * texel / max(mean, (float3)0.001)), amount);
}

float4 witness_frame(WitnessVaryings input, float4 colour)
{
    float4 fog = witness_fog(input.relative + scene.origin.xyz);
    return float4(colour.rgb * witness.default_light.w * fog.w + fog.rgb, colour.a);
}

float4 fs_witness(WitnessVaryings input, bool front : SV_IsFrontFace) : SV_Target0
{
    return witness_frame(input, witness_shade(input, front));
}

float4 fs_witness_world(WitnessVaryings input, bool front : SV_IsFrontFace) : SV_Target0
{
    use_local_lights(input.position.xy, input.relative);
    float4 colour = witness_shade(input, front);
    if (!lod_fade_keeps(input.position.xy, input.fade)) { discard; }
    return witness_frame(input, colour);
}
