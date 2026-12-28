// Red Dead Redemption 2's material: RedFury.Rendering's viewer_material.hlsl, copied as it is, but for where its light
// comes from. RedFury lights it with its own atmosphere, screen-space shadow mask, GTAO and local lights; here it takes
// the viewer's light (Scene/light.hlsl through Rdr2/light.hlsl): the key light with its cascaded shadow, the ambient for a
// normal and the reflection map. What changed from RedFury's file:
//   - group 0's camera and group 2's lighting are the viewer's (Scene/scene.hlsl, Scene/light.hlsl); RedFury's shadow-caster, world
//     instance, depth-prepass and shadow entry points are left out (the viewer has its own passes);
//   - the vertex comes in the viewer's layout (Rdr2/surface.hlsl's entry points), positions relative to the scene's origin;
//   - the sun's shadow is Scene/light.hlsl's cascades for every surface (no screen-space mask), with no screen-space occlusion;
//   - no local lights, no aerial perspective, dry weather, no debug views;
//   - cut-outs in the main view are drawn with the game's sub-sampled alpha (Rdr2/cutout.hlsl);
//   - water is drawn with the generic material, as RedFury draws a water shader it can't: its shading needs a copy of
//     the scene behind it, which the viewer doesn't make yet.
// The rest (layers, terrain blends, tints, dirt, decals, the PBR material decoding and BRDF) is RedFury's, unchanged.

struct MaterialUniforms {
    float4 base_colour_factor;
    float4 surface;
    float4 emission_alpha_layers;
    float4 decal_opacity;
    uint4 flags;
    float4 dirt_settings;
    float4 pbr_specular;
    float4 layer_normal_scale;
    float4 layer_fresnel;
    float4 pbr_tweaks;
    float4 specular_mask;
    float4 layer_tint_strength;
    float4 terrain_uv_sets;
    float4 terrain_uv_flags;
    float4 terrain_uv_scale_bias;
    float4 terrain_layer_uv_scale_01;
    float4 terrain_layer_uv_scale_23;
    float4 terrain_blend_softness;
    float4 terrain_hbb_scale;
    float4 terrain_hbb_bias;
    float4 terrain_pxm_scale;
    float4 terrain_pxm_bias;
    float4 terrain_tint_intensity;
    float4 terrain_tint_blend;
    float4 terrain_wetness;
    float4 terrain_porosity;
    float4 terrain_fresnel;
    float4 terrain_height;
    float4 decal_height_filter;
    float4 decal_height_settings;
    float4 water_colour;
    float4 water_settings;
    float4 water_detail;
    float4 water_opacity_override;
    float4 grass_settings;
    // The heights a decal's are stretched from (nought) to (one), and how much its tint keeps to the second material map.
    float4 decal_height_range;
    // Two layers (RDR2_TWO_LAYERS): what of the control map's channels blends them.
    float4 layer_control;
    // How soft the blend is, whether the control map is the other way round, its UV set, and how much rougher dirt is.
    float4 layer_blend;
    // Which way the second layer lies on the first's bumps (a direction in the world), and past how much of it; none without.
    float4 layer_procedural;
    // Parallax (RDR2_PARALLAX): how far apart the first layer's heights are, how much of it over the surface, how dark what
    // stands towards the sun makes what's behind, and whether the terrain's layers' heights are read together.
    float4 parallax;
    // The second layer's, as the first two.
    float4 parallax_second;
    // Which channel of their map the heights are.
    float4 parallax_channel;
};

#ifdef HH_INDIRECT
ConstantBuffer<MaterialUniforms> materialHeap[] : register(b0, space110);
#define material materialHeap[materialBase + 1]
#else
ConstantBuffer<MaterialUniforms> material : register(b0, space2);
#endif
static const SamplerState material_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(base_texture, 2);
MATERIAL_TEXTURE(normal_texture, 3);
MATERIAL_TEXTURE(occlusion_texture, 4);
MATERIAL_TEXTURE(emissive_texture, 5);
MATERIAL_TEXTURE(control_texture, 6);
MATERIAL_TEXTURE(layer1_texture, 7);
MATERIAL_TEXTURE(layer1_normal, 8);
MATERIAL_TEXTURE(layer2_texture, 9);
MATERIAL_TEXTURE(layer2_normal, 10);
MATERIAL_TEXTURE(layer3_texture, 11);
MATERIAL_TEXTURE(layer3_normal, 12);
MATERIAL_TEXTURE(dirt_texture, 13);
MATERIAL_TEXTURE(tint_palette_texture, 14);
MATERIAL_TEXTURE(material0_texture, 15);
MATERIAL_TEXTURE(material1_texture, 16);
MATERIAL_TEXTURE(material2_texture, 17);
MATERIAL_TEXTURE(material3_texture, 18);
MATERIAL_TEXTURE(terrain_tint_texture, 19);
MATERIAL_TEXTURE(terrain_tint_normal, 20);
MATERIAL_TEXTURE(terrain_height_texture, 21);
MATERIAL_TEXTURE(material_b0_texture, 22);
MATERIAL_TEXTURE(material_b1_texture, 23);
MATERIAL_TEXTURE(material_b2_texture, 24);
MATERIAL_TEXTURE(material_b3_texture, 25);
static const SamplerState clamp_sampler = samplers[samplerIndices1[26]];
// Vertex coordinates and encoded BC/raw rows both retain their authored orientation.
// No image or UV conversion is required at this boundary.
float4 sample_rage(Texture2D<float4> image, SamplerState filtering, float2 uv)
{
    // Anti-aliased over time, a texture is read a little finer than a pixel: the frames blended bring its detail out.
    return image.SampleBias(filtering, uv, scene.eye.w > 0.0 ? -0.5 : 0.0);
}

static const float PI = 3.14159265359;

struct MaterialVertexInput {
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv : LOC3;
    float2 uv1 : LOC4;
    float2 uv2 : LOC5;
    float4 colour : LOC6;
    float tint_palette_coordinate : LOC7;
    float3 layers : LOC8;
};

struct MaterialVertexOutput {
    // Invariant: the prepass and the forward pass must produce bit-identical depth.
    precise float4 position : SV_Position;
    float3 world_position : LOC0;
    float2 uv : LOC1;
    float4 colour : LOC2;
    float3 tangent : LOC3;
    float3 bitangent : LOC4;
    float3 normal : LOC5;
    float3 palette_tint : LOC6;
    float2 uv1 : LOC7;
    float2 uv2 : LOC8;
    float4 grass_colour_ao : LOC9;
    float3 relative_position : LOC10;
    float hemisphere : LOC11;
    // Its placement's level of detail fade in a world (Scene/light.hlsl's lod_fade_keeps): none in the viewer.
    nointerpolation float2 lod_fade : LOC12;
    // One for a placement in an interior in a world (Scene/light.hlsl's shaded_room).
    nointerpolation float room : LOC13;
    // Two layers' second vertex colour: how much of the second there is, how much of the first's bumps show through it, and
    // how little parallax; for one layer's or the terrain's parallax, how flat a view it stops growing at (y), and how little (z).
    float3 layers : LOC14;
};

MaterialVertexOutput material_vertex_geometry(MaterialVertexInput input)
{
    MaterialVertexOutput output = (MaterialVertexOutput)0;
    float3 n = normalize(input.normal);
    float3 projected_tangent = input.tangent.xyz - n * dot(n, input.tangent.xyz);
    if (dot(projected_tangent, projected_tangent) < 0.00000001) {
        float3 fallback_axis = float3(1.0, 0.0, 0.0);
        if (abs(n.x) > 0.9) {
            fallback_axis = float3(0.0, 1.0, 0.0);
        }
        projected_tangent = cross(fallback_axis, n);
    }
    float3 tangent = normalize(projected_tangent);
    output.world_position = input.position;
    output.uv = input.uv;
    output.uv1 = input.uv1;
    output.uv2 = input.uv2;
    output.colour = input.colour;
    output.layers = input.layers;
    output.tangent = tangent;
    // Retail vertex programs build the binormal as cross(tangent, normal) * w; the opposite order
    // inverts the normal map's green channel and lights bumps from the wrong side along V.
    output.bitangent = normalize(cross(tangent, n)) * input.tangent.w;
    output.normal = n;
    output.palette_tint = (float3)1.0;
    output.grass_colour_ao = (float4)1.0;
    output.hemisphere = 1.0;
    return output;
}

float3 vertex_tint_palette(float coordinate);

MaterialVertexOutput material_vertex(MaterialVertexInput input)
{
    MaterialVertexOutput output = material_vertex_geometry(input);
    if ((material.flags.w & 64u) != 0u) {
        // Retail samples COLOR0.B with PointClamp at mip zero in the vertex stage.
        // Interpolate colours, never palette indices: intermediate slots may be unrelated colours.
        output.palette_tint = vertex_tint_palette(input.tint_palette_coordinate);
    }
    return output;
}

float distribution_ggx(float3 n, float3 h, float roughness)
{
    float alpha = roughness * roughness;
    float alpha2 = alpha * alpha;
    float ndoth = max(dot(n, h), 0.0);
    float denominator = ndoth * ndoth * (alpha2 - 1.0) + 1.0;
    return alpha2 / max(PI * denominator * denominator, 0.000001);
}

// Analytic fit of the split-sum environment BRDF (Karis 2014): returns scale and bias for F0.
float2 environment_brdf(float ndotv, float roughness)
{
    float4 c0 = float4(-1.0, -0.0275, -0.572, 0.022);
    float4 c1 = float4(1.0, 0.0425, 1.04, -0.04);
    float4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * ndotv)) * r.x + r.y;
    return float2(-1.04, 1.04) * a004 + r.zw;
}

// Multi-bounce approximation for ambient occlusion (Jimenez et al. 2016): brighter albedo
// recovers light that a single-bounce visibility term would lose.
float3 multi_bounce_occlusion(float visibility, float3 albedo)
{
    float3 a = 2.0404 * albedo - 0.3324;
    float3 b = -4.7951 * albedo + 0.6417;
    float3 c = 2.7552 * albedo + 0.6903;
    return max((float3)visibility, ((visibility * a + b) * visibility + c) * visibility);
}

// Specular occlusion from ambient visibility (Lagarde and de Rousiers 2014).
float specular_occlusion(float ndotv, float visibility, float roughness)
{
    return clamp(pow(ndotv + visibility, exp2(-16.0 * roughness - 1.0)) - 1.0 + visibility, 0.0, 1.0);
}

// The retail lighting program limits the grazing reflectance to saturate(50 * mean(f0)): surfaces
// with almost no specular reflectance (dry soil, grass) get no white Fresnel sheen at grazing angles.
float fresnel_f90(float3 f0)
{
    return clamp(dot(f0, (float3)0.33) * 50.0, 0.0, 1.0);
}

float3 fresnel_schlick(float cos_theta, float3 f0)
{
    return f0 + ((float3)(fresnel_f90(f0)) - f0)
        * pow(clamp(1.0 - cos_theta, 0.0, 1.0), 5.0);
}

// Retail Smith-Schlick visibility with k = alpha / 2, returned as G / (4 NdotL NdotV).
float visibility_smith_schlick(float ndotv, float ndotl, float roughness)
{
    float k = max(roughness * roughness, 0.0002) * 0.5;
    float view = ndotv / (ndotv * (1.0 - k) + k);
    float light = ndotl / (ndotl * (1.0 - k) + k);
    return view * light / max(4.0 * ndotv * ndotl, 0.0001);
}

// Retail diffuse: Frostbite's energy-normalized Disney (Burley) term, divided by pi.
float diffuse_burley(float ndotv, float ndotl, float ldoth, float roughness)
{
    float energy_bias = 0.5 * roughness;
    float energy_factor = lerp(1.0, 1.0 / 1.52, roughness);
    float f90 = energy_bias + 2.0 * ldoth * ldoth * roughness;
    float light = 1.0 + (f90 - 1.0) * pow(1.0 - ndotl, 5.0);
    float view = 1.0 + (f90 - 1.0) * pow(1.0 - ndotv, 5.0);
    return light * view * energy_factor / PI;
}

// How much of a local light is left at a distance from it, given squared, as the game fades it: by its exponent as Schlick's
// quick power has it, or by the inverse square of the distance, both gone at its reach.
float local_falloff(LocalLight light, float square)
{
    float reach = light.position_radius.w * light.position_radius.w, faded;
    if ((uint(light.flags_specular.x) & LOCAL_LIGHT_INVERSE_SQUARE) != 0u) {
        float share = square / reach;
        faded = max(1.0 - share * share, 0.0);
        faded = faded * faded / max(square + light.shape.x, 0.0001);
    } else {
        faded = saturate(1.0 - (square + light.shape.x) / reach);
        faded /= max(lerp(light.outer_falloff.y + 0.0001, 1.0, faded), 0.01);
    }
    // None right by it, where it says so.
    faded *= saturate(square * light.shape.y + light.shape.z);
    return faded;
}

// A local light's colour by its strength. The light of a window takes the sky's from behind it, times its own or in its
// place, its colour kept as bright as its own.
float3 local_light_colour(LocalLight light)
{
    float3 colour = light.colour_type.rgb;
    float taken = light.facing_sky.y;
    if (taken <= 0.0 || !rdr2_sky_lit()) {
        return colour;
    }
    bool spot = light.colour_type.w > 0.5 && light.colour_type.w < 1.5;
    float3 sky = (spot ? rdr2_ambient_cube(-light.direction_inner.xyz)
        : (rdr2_sky_ambient(0u) + rdr2_sky_ambient(1u) + rdr2_sky_ambient(2u) + rdr2_sky_ambient(3u) + rdr2_sky_ambient(4u) + rdr2_sky_ambient(5u)) / 6.0);
    if (rdr2_ambient_mapped()) {
        sky *= ambient_maps.world.w;
    }
    float strength = max(max(colour.r, max(colour.g, colour.b)), 0.0001), of_sky = length(sky);
    float3 own = colour / strength, mixed = sky / max(of_sky, 0.0001);
    float mixed_strength = taken * of_sky;
    if ((uint(light.flags_specular.x) & LOCAL_LIGHT_TIMES_SKY) != 0u) {
        mixed *= own;
        mixed_strength = strength * lerp(1.0, of_sky, saturate(taken));
    }
    mixed /= max(max(mixed.r, max(mixed.g, mixed.b)), 0.0001);
    return lerp(own, mixed, light.facing_sky.w) * lerp(strength, mixed_strength, light.facing_sky.z);
}

// Unshadowed local direct light: Scene/light.hlsl's local lights, in the world. The CPU's conservative clusters of the view
// bound the light loop; exact radial and cone rejection happens here, blended surfaces included.
float3 local_irradiance(float2 pixel, float3 position, float3 n, float3 v, float3 base_colour, float3 f0, float roughness, float metallic, float specular_scale, float edge_strength)
{
    uint2 list = local_light_list();
    float ndotv = max(dot(n, v), 0.0001);
    // What doesn't light this side of the walls.
    uint elsewhere = (shaded_room.w > 0.5 ? LOCAL_LIGHT_EXTERIOR_ONLY : LOCAL_LIGHT_INTERIOR_ONLY);
    float3 radiance = (float3)0.0;
    for (uint i = 0u; i < list.y; i++) {
        LocalLight light = local_lights.Load<LocalLight>((local_light_tiles.Load<uint>((list.x + i) * 4)) * sizeof(LocalLight));
        uint flags = uint(light.flags_specular.x);
        float3 delta = local_light_point(light) - position;
        float square = dot(delta, delta);
        if ((flags & elsewhere) != 0u || square >= light.position_radius.w * light.position_radius.w
            || dot(light.cull_plane, float4(position, 1.0)) < 0.0) {
            continue;
        }
        float3 l = delta / max(sqrt(square), 0.0001);
        float facing = dot(n, l), taken = saturate(facing * light.shape.w + light.facing_sky.x), ndotl = max(facing, 0.0);
        if (taken <= 0.0 && ndotl <= 0.0) {
            continue;
        }
        float attenuation = local_falloff(light, square);
        if (light.colour_type.w > 0.5 && light.colour_type.w < 1.5) {
            float cone = saturate((dot(-l, light.direction_inner.xyz) - light.outer_falloff.x) / max(light.direction_inner.w - light.outer_falloff.x, 0.000001));
            attenuation *= cone * cone;
        }
        if (attenuation <= 0.0) {
            continue;
        }
        float3 half_sum = v + l;
        float3 h = half_sum / max(length(half_sum), 0.0001);
        float3 fresnel = lerp(f0, fresnel_schlick(max(dot(h, v), 0.0), f0), edge_strength);
        float highlight = ((flags & LOCAL_LIGHT_NO_SPECULAR) != 0u ? 0.0 : light.flags_specular.y * ndotl);
        float3 specular = distribution_ggx(n, h, roughness)
            * visibility_smith_schlick(ndotv, max(ndotl, 0.0001), roughness) * fresnel * specular_scale;
        float3 diffuse = (1.0 - metallic) * base_colour
            * diffuse_burley(ndotv, ndotl, max(dot(l, h), 0.0), roughness);
        radiance += (diffuse * taken + specular * highlight) * local_light_colour(light) * attenuation;
    }
    return radiance;
}

uint terrain_flags()
{
    return uint(material.terrain_uv_flags.y + 0.5);
}

bool native_terrain_blend()
{ return (terrain_flags() & 1024u) != 0u; }
// Retail terrain_lod_* / terrain_slod deferred programs: the bump texture is the world-space normal (no tangent
// frame, no bumpiness), SpecularTexture.G is smoothness, .R scales f0 and metalness is zero.
bool lod_terrain_encoding()
{ return (terrain_flags() & 16384u) != 0u; }

// The material's bit in flags.w that says it's one of the _2lyr shaders (Rdr2Material.cs).
static const uint RDR2_TWO_LAYERS = 8192u;

bool two_layers()
{ return (material.flags.w & RDR2_TWO_LAYERS) != 0u; }

// And that it has heights to march (Rdr2/parallax.hlsl).
static const uint RDR2_PARALLAX = 16384u;

// Where the view meets the heights, from the UVs, for the first layer (and all of the terrain's) and the second of two;
// and how much of the sun the heights towards it let through. Found once a pixel, before the maps are read.
static float2 parallax_offset = (float2)0.0;
static float2 parallax_offset_second = (float2)0.0;
static float parallax_sun = 1.0;
void find_parallax(MaterialVertexOutput input, float4 weights);

float2 select_texcoord(MaterialVertexOutput input, float selector)
{
    uint index = uint(clamp(round(selector), 0.0, 2.0));
    if (index == 1u) {
        return input.uv1;
    }
    if (index == 2u) {
        return input.uv2;
    }
    return input.uv;
}

float2 terrain_lookup_uv(MaterialVertexOutput input)
{
    float2 transformed = select_texcoord(input, material.terrain_uv_sets.x);
    return ((terrain_flags() & 2u) != 0u ? clamp(transformed, (float2)0.0, (float2)1.0) : transformed);
}

float2 layer_uv(MaterialVertexOutput input, uint index)
{
    if (two_layers()) {
        return (index == 0u ? select_texcoord(input, material.terrain_uv_sets.y) + parallax_offset
            : select_texcoord(input, material.terrain_uv_sets.z) * material.terrain_layer_uv_scale_01.zw + parallax_offset_second);
    }
    if ((terrain_flags() & 1u) == 0u) {
        return input.uv + parallax_offset;
    }
    float selector = material.terrain_uv_sets.y;
    float2 scale = material.terrain_layer_uv_scale_01.xy;
    if (index == 1u) {
        selector = material.terrain_uv_sets.z;
        scale = material.terrain_layer_uv_scale_01.zw;
    } else if (index == 2u) {
        selector = material.terrain_uv_sets.w;
        scale = material.terrain_layer_uv_scale_23.xy;
    } else if (index == 3u) {
        selector = material.terrain_uv_flags.x;
        scale = material.terrain_layer_uv_scale_23.zw;
    }
    float2 uv = select_texcoord(input, selector);
    uint selector_index = uint(clamp(round(selector), 0.0, 2.0));
    // Terrain UV0 is the normalized tile coordinate and needs UVScaleBias to
    // reach authored world tiling. UV1/UV2 are already pre-tiled by the vertex
    // stream; multiplying those by values such as 128 creates severe moire.
    if (selector_index == 0u) {
        uv = uv * material.terrain_uv_scale_bias.xy
            + material.terrain_uv_scale_bias.zw;
    }
    return uv * scale + parallax_offset;
}

float terrain_material_height(MaterialVertexOutput input, uint index)
{
    float2 uv = layer_uv(input, index);
    float value = sample_rage(material0_texture, material_sampler, uv).a;
    if (index == 1u) {
        value = sample_rage(material1_texture, material_sampler, uv).a;
    } else if (index == 2u) {
        value = sample_rage(material2_texture, material_sampler, uv).a;
    } else if (index == 3u) {
        value = sample_rage(material3_texture, material_sampler, uv).a;
    }
    if ((terrain_flags() & 512u) != 0u) {
        float displacement = sample_rage(
            terrain_height_texture,
            material_sampler,
            terrain_lookup_uv(input)
        ).r * material.terrain_height.z + material.terrain_height.w;
        value = lerp(value, displacement, 0.5);
    }
    return value;
}

float4 terrain_material_a(MaterialVertexOutput input, uint index)
{
    float2 uv = layer_uv(input, index);
    if (index == 1u) { return sample_rage(material1_texture, material_sampler, uv); }
    if (index == 2u) { return sample_rage(material2_texture, material_sampler, uv); }
    if (index == 3u) { return sample_rage(material3_texture, material_sampler, uv); }
    return sample_rage(material0_texture, material_sampler, uv);
}

float3 decoded_normal(float3 value, float normal_scale, uint layer);

// How much of the second of two layers there is, as standard_2lyr's programs have it (PS_TexturedDeferred): the vertices'
// second colour's red, up to twice as much where the control map says, kept to a softness; or, for the procedural ones,
// by which way the first layer's bumps face. Then by its own texture's alpha.
float second_layer(MaterialVertexOutput input)
{
    float painted = input.layers.x;
    float control = dot(sample_rage(control_texture, material_sampler, select_texcoord(input, material.layer_blend.z)), material.layer_control);
    if (material.layer_blend.y != 0.0) {
        control = 1.0 - control;
    }
    float amount = 0.0;
    if (any(material.layer_procedural.xyz != (float3)0.0)) {
        float3 bumps = decoded_normal(sample_rage(normal_texture, material_sampler, layer_uv(input, 0u)).xyz, material.layer_normal_scale.x, 0u);
        float facing = dot(material.layer_procedural.xyz, normalize(mul(bumps, float3x3(input.tangent, input.bitangent, input.normal))));
        float threshold = material.layer_procedural.w, softness = 2.0 * material.layer_blend.x + 0.001;
        float whole = smoothstep(threshold, max(min(threshold + softness, 1.0), threshold + 0.0001), facing);
        float from = lerp(1.0, threshold, painted);
        float some = smoothstep(from, max(min(from + softness, 1.0), from + 0.0001), facing) * control;
        amount = lerp(some, whole, pow(max(painted, 0.0), 25.0));
    } else {
        amount = saturate(painted * control + painted);
        float hardness = 1.0 / max(material.layer_blend.x * material.layer_blend.x, 0.00001);
        amount = saturate(amount / max(lerp(hardness, 1.0, amount), 0.01));
    }
    return amount * sample_rage(layer1_texture, material_sampler, layer_uv(input, 1u)).a;
}

float4 layer_weights(MaterialVertexOutput input)
{
    uint layer_count = uint(material.emission_alpha_layers.z + 0.5);
    uint has_control = material.flags.w & 1u;
    if (two_layers()) {
        float second = second_layer(input);
        return float4(1.0 - second, second, 0.0, 0.0);
    }
    if (layer_count <= 1u) {
        return float4(1.0, 0.0, 0.0, 0.0);
    }
    if ((terrain_flags() & 8192u) != 0u) { return terrain_lod_weights(input.colour); }
    if (native_terrain_blend()) {
        float2 uv = select_texcoord(input, material.terrain_uv_sets.x);
        float3 lookup = sample_rage(control_texture, material_sampler, uv).rgb;
        if ((terrain_flags() & 2u) != 0u) {
            lookup = sample_rage(control_texture, clamp_sampler, uv).rgb;
        }
        bool two_layers = (terrain_flags() & 4096u) != 0u;
        float4 mask = terrain_painted_weights(lookup, input.colour, two_layers);
        if ((terrain_flags() & 2048u) != 0u) { return mask; }
        float4 heights = float4(terrain_material_a(input, 0u).b, terrain_material_a(input, 1u).b,
            terrain_material_a(input, 2u).b, terrain_material_a(input, 3u).b);
        if (two_layers) { heights.z = 0.0; heights.w = 0.0; }
        return terrain_height_weights(mask, heights,
            material.terrain_hbb_scale, material.terrain_hbb_bias, material.terrain_blend_softness);
    }
    if (has_control == 0u) {
        if ((terrain_flags() & 1u) != 0u && layer_count == 2u) {
            float lod_blend = clamp(input.colour.b, 0.0, 1.0);
            return float4(1.0 - lod_blend, lod_blend, 0.0, 0.0);
        }
        return float4(1.0, 0.0, 0.0, 0.0);
    }
    float4 control = max(
        sample_rage(control_texture, material_sampler, terrain_lookup_uv(input)),
        (float4)0.0
    );
    if (layer_count == 2u) {
        control = float4(1.0 - control.r, control.r, 0.0, 0.0);
    } else if (layer_count == 3u) {
        control = float4(control.rgb, 0.0);
    }
    if ((terrain_flags() & 1u) != 0u) {
        float4 softness = max(material.terrain_blend_softness, (float4)0.05);
        control = pow(max(control, (float4)0.0001), softness);
        float4 raw_height = float4(
            terrain_material_height(input, 0u),
            terrain_material_height(input, 1u),
            terrain_material_height(input, 2u),
            terrain_material_height(input, 3u)
        );
        if ((terrain_flags() & 8u) != 0u) {
            float4 pxm = clamp(
                raw_height * material.terrain_pxm_scale
                    + material.terrain_pxm_bias,
                (float4)0.0,
                (float4)1.0
            );
            control *= lerp((float4)1.0, max(pxm, (float4)0.05), 0.65);
        }
        if ((terrain_flags() & 4u) != 0u) {
            float4 hbb = raw_height * material.terrain_hbb_scale
                + material.terrain_hbb_bias;
            float peak = max(max(hbb.x, hbb.y), max(hbb.z, hbb.w));
            float4 gate = smoothstep(
                (float4)peak - 0.25 / softness,
                (float4)peak + 0.02,
                hbb
            );
            control *= max(gate, (float4)0.025);
        }
    }
    float total = dot(control, (float4)1.0);
    if (total > 0.0001) {
        return control / total;
    }
    return float4(1.0, 0.0, 0.0, 0.0);
}

float4 tinted_colour(float4 texture_value, float3 palette_tint, float tint_strength)
{
    float3 tint = lerp(
        (float3)1.0,
        palette_tint,
        clamp(tint_strength, 0.0, 1.0)
    );
    return float4(texture_value.rgb * tint, texture_value.a);
}

float4 apply_terrain_tint(MaterialVertexOutput input, float4 colour, float4 weights)
{
    if (native_terrain_blend() || (terrain_flags() & 128u) == 0u) {
        return colour;
    }
    float3 tint = sample_rage(
        terrain_tint_texture,
        material_sampler,
        terrain_lookup_uv(input)
    ).rgb;
    float blend = clamp(dot(weights, material.terrain_tint_blend), 0.0, 1.0);
    // Retail intensity spans a much wider domain than a colour multiplier.
    // Normalize it before applying the authored blend so strong values do not
    // crush the albedo to black.
    float intensity = max(dot(weights, material.terrain_tint_intensity), 0.0);
    float strength = blend * intensity / (intensity + 16.0);
    float3 tint_multiplier = clamp(
        tint * 2.0,
        (float3)0.35,
        (float3)1.65
    );
    return float4(
        colour.rgb * lerp((float3)1.0, tint_multiplier, strength),
        colour.a
    );
}

float4 sample_colour(MaterialVertexOutput input, float4 weights, float3 palette_tint)
{
    if (native_terrain_blend()) {
        // Macro colour uses UV0, independently of the blend lookup's selector.
        float3 macro_colour = sample_rage(terrain_tint_texture, clamp_sampler, input.uv).rgb;
        float4 colours[4] = {
            sample_rage(base_texture, material_sampler, layer_uv(input, 0u)),
            sample_rage(layer1_texture, material_sampler, layer_uv(input, 1u)),
            sample_rage(layer2_texture, material_sampler, layer_uv(input, 2u)),
            sample_rage(layer3_texture, material_sampler, layer_uv(input, 3u)) };
        float4 masks = float4(terrain_material_a(input, 0u).a, terrain_material_a(input, 1u).a,
            terrain_material_a(input, 2u).a, terrain_material_a(input, 3u).a);
        float4 sum = (float4)0.0;
        for (uint i = 0u; i < 4u; i++) {
            float3 rgb = colours[i].rgb;
            if ((terrain_flags() & 128u) != 0u) {
                rgb = terrain_layer_tint(rgb, macro_colour, masks[i], material.terrain_tint_intensity[i], material.terrain_tint_blend[i]);
            }
            sum += float4(rgb, colours[i].a) * weights[i];
        }
        return sum;
    }
    uint layer_count = uint(material.emission_alpha_layers.z + 0.5);
    float4 tint_strength = material.layer_tint_strength;
    if (material.decal_height_range.z > 0.0) {
        // Only what the second material map's alpha marks is tinted (translucencyAsTintMask).
        tint_strength.x *= 1.0 - (1.0 - sample_rage(material_b0_texture, material_sampler, layer_uv(input, 0u)).a) * material.decal_height_range.z;
        if (layer_count > 1u) {
            tint_strength.y *= 1.0 - (1.0 - sample_rage(material_b1_texture, material_sampler, layer_uv(input, 1u)).a) * material.decal_height_range.z;
        }
    }
    float4 colour = tinted_colour(
        sample_rage(base_texture, material_sampler, layer_uv(input, 0u)),
        palette_tint,
        tint_strength.x
    ) * weights.x;
    if (layer_count > 1u) {
        colour += tinted_colour(
            sample_rage(layer1_texture, material_sampler, layer_uv(input, 1u)),
            palette_tint,
            tint_strength.y
        ) * weights.y;
    }
    if (layer_count > 2u) {
        colour += tinted_colour(
            sample_rage(layer2_texture, material_sampler, layer_uv(input, 2u)),
            palette_tint,
            material.layer_tint_strength.z
        ) * weights.z;
    }
    if (layer_count > 3u) {
        colour += tinted_colour(
            sample_rage(layer3_texture, material_sampler, layer_uv(input, 3u)),
            palette_tint,
            material.layer_tint_strength.w
        ) * weights.w;
    }
    return colour;
}

float3 sample_material_packed(MaterialVertexOutput input, float4 weights)
{
    uint layer_count = uint(material.emission_alpha_layers.z + 0.5);
    uint material_mask = material.flags.y >> 1u;
    float3 fallback = float3(
        material.surface.y,
        material.surface.x,
        material.surface.z
    );
    if (material_mask == 0u) {
        return fallback;
    }
    float3 packed = ((material_mask & 1u) != 0u ? sample_rage(
            material0_texture, material_sampler, layer_uv(input, 0u)
        ).rgb : fallback) * weights.x;
    if (layer_count > 1u) {
        packed += ((material_mask & 2u) != 0u ? sample_rage(
                material1_texture, material_sampler, layer_uv(input, 1u)
            ).rgb : fallback) * weights.y;
    }
    if (layer_count > 2u) {
        packed += ((material_mask & 4u) != 0u ? sample_rage(
                material2_texture, material_sampler, layer_uv(input, 2u)
            ).rgb : fallback) * weights.z;
    }
    if (layer_count > 3u) {
        packed += ((material_mask & 8u) != 0u ? sample_rage(
                material3_texture, material_sampler, layer_uv(input, 3u)
            ).rgb : fallback) * weights.w;
    }
    return packed;
}

float4 sample_terrain_material_b(MaterialVertexOutput input, float4 weights)
{
    uint layer_count = uint(material.emission_alpha_layers.z + 0.5);
    float4 packed = sample_rage(
        material_b0_texture,
        material_sampler,
        layer_uv(input, 0u)
    ) * weights.x;
    if (layer_count > 1u) {
        packed += sample_rage(
            material_b1_texture,
            material_sampler,
            layer_uv(input, 1u)
        ) * weights.y;
    }
    if (layer_count > 2u) {
        packed += sample_rage(
            material_b2_texture,
            material_sampler,
            layer_uv(input, 2u)
        ) * weights.z;
    }
    if (layer_count > 3u) {
        packed += sample_rage(
            material_b3_texture,
            material_sampler,
            layer_uv(input, 3u)
        ) * weights.w;
    }
    return packed;
}

float3 decoded_normal(float3 value, float normal_scale, uint layer)
{
    if (native_terrain_blend()) { return terrain_normal_rg(value.rg, normal_scale); }
    float3 normal = value * 2.0 - 1.0;
    if ((material.flags.x & (1u << (8u + layer))) != 0u) {
        normal.z = sqrt(max(0.0, 1.0 - dot(normal.xy, normal.xy)));
    }
    float scale = (lod_terrain_encoding() ? 1.0 : normal_scale);
    return float3(
        normal.x * scale,
        normal.y * scale,
        normal.z
    );
}

float3 sample_normal(MaterialVertexOutput input, float4 weights)
{
    uint layer_count = uint(material.emission_alpha_layers.z + 0.5);
    uint normal_mask = material.flags.x;
    if (normal_mask == 0u) {
        return normalize(input.normal);
    }
    if (two_layers()) {
        weights.y *= 1.0 - input.layers.y;
        weights.x = 1.0 - weights.y;
    }
    float3 value = float3(0.0, 0.0, 1.0);
    if ((normal_mask & 1u) != 0u) {
        value = decoded_normal(
            sample_rage(
                normal_texture, material_sampler, layer_uv(input, 0u)
            ).xyz,
            material.layer_normal_scale.x, 0u
        );
    }
    float3 blended = value * weights.x;
    if (layer_count > 1u && (normal_mask & 2u) != 0u) {
        blended += decoded_normal(
            sample_rage(
                layer1_normal, material_sampler, layer_uv(input, 1u)
            ).xyz,
            material.layer_normal_scale.y, 1u
        ) * weights.y;
    }
    if (layer_count > 2u && (normal_mask & 4u) != 0u) {
        blended += decoded_normal(
            sample_rage(
                layer2_normal, material_sampler, layer_uv(input, 2u)
            ).xyz,
            material.layer_normal_scale.z, 2u
        ) * weights.z;
    }
    if (layer_count > 3u && (normal_mask & 8u) != 0u) {
        blended += decoded_normal(
            sample_rage(
                layer3_normal, material_sampler, layer_uv(input, 3u)
            ).xyz,
            material.layer_normal_scale.w, 3u
        ) * weights.w;
    }
    if ((terrain_flags() & 256u) != 0u && native_terrain_blend()) {
        float2 tint_rg = sample_rage(terrain_tint_normal, clamp_sampler, input.uv).rg;
        blended = terrain_reorient_normal(blended, tint_rg);
    } else if ((terrain_flags() & 256u) != 0u) {
        float3 tint_normal_value = decoded_normal(
            sample_rage(
                terrain_tint_normal,
                material_sampler,
                terrain_lookup_uv(input)
            ).xyz,
            1.0, 4u
        );
        float tint_normal_strength = clamp(
            dot(weights, material.terrain_tint_blend) * 0.25,
            0.0,
            0.25
        );
        blended = normalize(lerp(blended, tint_normal_value, tint_normal_strength));
    }
    if (lod_terrain_encoding()) {
        return normalize(blended);
    }
    float3x3 tangent_frame = float3x3(
        input.tangent,
        input.bitangent,
        input.normal
    );
    return normalize(mul(normalize(blended), tangent_frame));
}

// The irradiance over pi on a decal, as much of the sun as reaches it.
float3 decal_irradiance(float3 n, float sunlit)
{
    return sky_irradiance(n) + rdr2_sun() * (max(dot(n, light.sun_direction.xyz), 0.0) * sunlit / 3.14159265);
}

// Entity tint palette row of the placement being drawn; 0 keeps the material's row (set by vs_world).
static int instance_tint_row = 0;

float3 vertex_tint_palette(float coordinate)
{
    uint2 size = dimensions(tint_palette_texture);
    // Normalized point sampling selects floor(uv * size), clamped at the edges.
    int x = min(int(floor(clamp(coordinate, 0.0, 1.0) * float(size.x))), int(size.x) - 1);
    int source_row = int(floor(clamp(material.dirt_settings.y, 0.0, 1.0) * float(size.y)));
    if (instance_tint_row > 0) {
        source_row = instance_tint_row;
    }
    int viewer_row = -1;
    if (viewer_row >= 0) {
        source_row = viewer_row;
    }
    source_row = clamp(source_row, 0, int(max(size.y, 1u)) - 1);
    // Direct encoded uploads retain authored palette row order.
    int y = source_row;
    return tint_palette_texture.Load(int3(int2(x, y), 0)).rgb;
}

float3 sample_tint_palette(MaterialVertexOutput input)
{
    return input.palette_tint;
}

struct MaterialAlbedo {
    float4 weights;
    float4 sampled_colour;
    float dirt_mask;
    float4 albedo;
};

MaterialAlbedo MakeMaterialAlbedo(float4 weights, float4 sampled_colour, float dirt_mask, float4 albedo)
{
    MaterialAlbedo value = { weights, sampled_colour, dirt_mask, albedo };
    return value;
}

// Layer blend, tint, vertex colour and dirt. The caller supplies the palette tint so alpha-only
// passes (prepass, shadow casters) never reference scene uniforms they do not bind.
MaterialAlbedo material_albedo(MaterialVertexOutput input, float4 weights, float3 palette_tint)
{
    uint vertex_colour_mode = (material.flags.w >> 3u) & 3u;
    bool has_dirt = (material.flags.w & 32u) != 0u;
    float4 sampled_colour = sample_colour(input, weights, palette_tint);
    sampled_colour = apply_terrain_tint(input, sampled_colour, weights);
    if (material.grass_settings.w > 0.5) {
        sampled_colour = float4(sampled_colour.rgb * lerp((float3)1.0, input.grass_colour_ao.rgb, material.grass_settings.x)
            * lerp(0.35, 1.0, clamp(input.grass_colour_ao.a, 0.0, 1.0)), sampled_colour.a);
    }
    float3 vertex_tint = (float3)1.0;
    float dirt_mask = 0.0;
    if (vertex_colour_mode == 1u) {
        vertex_tint = input.colour.rgb;
    } else if (vertex_colour_mode == 3u && has_dirt) {
        // Retail dirt programs sample DiffuseTex2 with UV1 and weight it by its alpha, vertex alpha and dirtFactor.
        float4 dirt = sample_rage(dirt_texture, material_sampler, input.uv1);
        dirt_mask = clamp(dirt.a * input.colour.a * material.dirt_settings.x, 0.0, 1.0);
        float3 base = sampled_colour.rgb;
        float3 dirty = dirt.rgb;
        if (material.dirt_settings.w > 0.5) {
            // Hard light over the base, first desaturated by the same weight.
            float3 grey = lerp(base, (float3)(dot(base, float3(0.3, 0.59, 0.11))), dirt_mask);
            dirty = select(dirt.rgb < (float3)0.5, 2.0 * dirt.rgb * grey, (float3)1.0 - 2.0 * ((float3)1.0 - grey) * ((float3)1.0 - dirt.rgb));
        }
        sampled_colour = float4(lerp(base, dirty, dirt_mask), sampled_colour.a);
    }
    float4 albedo = float4(
        sampled_colour.rgb * material.base_colour_factor.rgb * vertex_tint,
        rdr2_vertex_alpha(sampled_colour.a * material.base_colour_factor.a, input.colour.a, material.flags.w)
    );
    return MakeMaterialAlbedo(weights, sampled_colour, dirt_mask, albedo);
}

bool alpha_tested_out(MaterialVertexOutput input)
{
    if (uint(material.emission_alpha_layers.w + 0.5) != 1u) {
        return false;
    }
    return material_albedo(input, layer_weights(input), (float3)1.0).albedo.a < material.emission_alpha_layers.y;
}

// The material's bits in flags.w that say it's a tree's, and a far tree's (Rdr2Material.cs).
static const uint RDR2_TREE = 1024u;
static const uint RDR2_FAR_TREE = 2048u;

// The light a leaf lets through from behind, as the game's deferred lighting has it (tiled_lighting's
// CS_TiledLighting_directional_p2): spread forward by Henyey and Greenstein's phase, tighter the more it lets through, and
// the rest evenly, both more from the side the light's on; by how the light meets its normal, and the view the light.
float leaf_translucency(float translucency, float normal_to_light, float along)
{
    float behind = saturate(-normal_to_light);
    float through = lerp(behind, 1.0, translucency);
    float g = 0.1 + 0.85 * translucency;
    float phase = (1.0 - g * g) / (4.0 * PI) * pow(1.0 + g * g - 2.0 * g * along, -1.5);
    return translucency * through * (phase * (1.0 + lerp(behind, 1.0, translucency)) + (1.0 - phase) / PI);
}

// Whether what's shaded goes to the main view, where cut-outs are sub-sampled: set by the view's entry points.
static bool sub_sampled_view = false;

float4 shade_material(MaterialVertexOutput input, bool front_facing)
{
    bool has_tint_palette = (material.flags.w & 64u) != 0u;
    float3 palette_tint = (float3)1.0;
    if (has_tint_palette) {
        palette_tint = sample_tint_palette(input);
    }
    float4 found = layer_weights(input);
    find_parallax(input, found);
    // The second of two layers goes by its own alpha, which is read where the view meets it too.
    MaterialAlbedo surface = material_albedo(input, (two_layers() ? layer_weights(input) : found), palette_tint);
    float4 weights = surface.weights;
    float4 sampled_colour = surface.sampled_colour;
    float dirt_mask = surface.dirt_mask;
    float4 albedo = surface.albedo;
    uint alpha_mode = uint(material.emission_alpha_layers.w + 0.5);
    bool is_decal = (material.flags.w & 2u) != 0u;
    float final_alpha = (is_decal ? albedo.a * material.decal_opacity.x : albedo.a);
    if (material.decal_height_settings.x != 0.0) {
        float2 uv = select_texcoord(input, material.decal_height_settings.z);
        float height = dot(sample_rage(terrain_height_texture, material_sampler, uv), material.decal_height_filter);
        height = saturate(lerp(material.decal_height_range.x, material.decal_height_range.y, height));
        final_alpha = decal_hbb_coverage(height, input.colour.a, material.decal_height_settings.y,
            material.decal_height_settings.w != 0.0) * material.decal_opacity.x;
    }
    float3 packed_material = sample_material_packed(input, weights);
    float4 terrain_material_b = sample_terrain_material_b(input, weights);
    uint material_map_mask = material.flags.y >> 1u;
    bool legacy_specular = material.pbr_specular.y > 0.0001;
    // Shader-specific conservative decoding, independent of authored specular power.
    bool specular_only = (material.flags.w & 128u) != 0u;
    float surface_roughness = material.surface.x;
    float surface_metallic = material.surface.y;
    float surface_ao = material.surface.z;
    float specular_texture_intensity = 1.0;
    if (material_map_mask != 0u) {
        specular_texture_intensity = clamp(
            dot(packed_material, material.specular_mask.xyz),
            0.0,
            1.0
        );
        if (native_terrain_blend()) {
            surface_metallic = 0.0;
            // The deferred terrain program writes GBuffer smoothness = 1 - sum(weight * MaterialA.G) and the
            // lighting program reads roughness = 1 - smoothness, so Material A green is roughness itself.
            surface_roughness = packed_material.g;
            surface_ao *= packed_material.r;
            specular_texture_intensity = 1.0;
        } else if (lod_terrain_encoding()) {
            // LOD terrain writes GBuffer smoothness = SpecularTexture.G directly, so roughness is its complement.
            surface_metallic = 0.0;
            surface_roughness = 1.0 - packed_material.g;
            specular_texture_intensity = 1.0;
        } else if (!legacy_specular && !specular_only) {
            surface_metallic = packed_material.r;
            surface_roughness = packed_material.g;
            surface_ao *= packed_material.b;
        }
    }
    // Trees: their material map holds how little light a leaf lets through where others hold how metallic they are, and
    // their occlusion is their vertices' alpha; without a map (trees_normal) all of it comes through a matt leaf. The far
    // ones (trees_lod) have none, and half their vertices' red.
    bool leaves = (material.flags.w & RDR2_TREE) != 0u;
    bool far_tree = (material.flags.w & RDR2_FAR_TREE) != 0u;
    float translucency = 0.0;
    if (leaves) {
        translucency = (material_map_mask != 0u ? 1.0 - packed_material.r : 1.0);
        surface_roughness = (material_map_mask != 0u ? packed_material.g : 1.0);
        surface_ao = material.surface.z * (material_map_mask != 0u ? packed_material.b : 1.0) * input.colour.a;
        surface_metallic = 0.0;
        specular_texture_intensity = 1.0;
    } else if (far_tree) {
        surface_roughness = 1.0;
        surface_ao = material.surface.z * 0.5 * input.colour.r;
        surface_metallic = 0.0;
        specular_texture_intensity = 1.0;
    }
    float terrain_wetness = 0.0;
    float wetness_response = 0.0;
    if ((terrain_flags() & 1u) != 0u) {
        float authored_wetness = clamp(
            dot(weights, material.terrain_wetness),
            0.0,
            1.0
        );
        if ((terrain_flags() & 2048u) != 0u) {
            authored_wetness = max(authored_wetness, terrain_material_b.r);
        }
        float porosity = clamp(dot(weights, material.terrain_porosity), 0.0, 1.0);
        float puddle = 0.0;
        if ((terrain_flags() & 512u) != 0u && material.terrain_height.y > 0.0) {
            float height = sample_rage(
                terrain_height_texture,
                material_sampler,
                terrain_lookup_uv(input)
            ).r * material.terrain_height.z + material.terrain_height.w;
            puddle = clamp(
                (height + material.terrain_height.x) * material.terrain_height.y,
                0.0,
                1.0
            );
        }
        // Authored wetness and puddle masks describe how the surface responds to rain; the weather
        // decides how wet it actually is. Dry weather (the default) leaves terrain at its authored roughness.
        wetness_response = max(authored_wetness * (1.0 - 0.65 * porosity), puddle);
        terrain_wetness = wetness_response * 0.0;
        // Retail terrain wetting: luminance follows 0.305y^3 + 0.45y^2 + 0.135y + 0.01 and smoothness
        // follows 0.26s^3 - 0.915s^2 + 1.2s + 0.4, each blended in by the wet amount.
        float luminance = dot(albedo.rgb, float3(0.299, 0.587, 0.114)) + 0.000001;
        float wet_luminance = ((0.305 * luminance + 0.45) * luminance + 0.135) * luminance + 0.01;
        albedo = float4(albedo.rgb * lerp(luminance, wet_luminance, terrain_wetness) / luminance, albedo.a);
        float smoothness = 1.0 - clamp(surface_roughness, 0.0, 1.0);
        float wet_smoothness = ((0.26 * smoothness - 0.915) * smoothness + 1.2) * smoothness + 0.4;
        surface_roughness = 1.0 - lerp(smoothness, wet_smoothness, terrain_wetness);
    }
    surface_roughness = clamp(
        surface_roughness + material.pbr_tweaks.x + dirt_mask * material.layer_blend.w,
        0.08,
        1.0
    );
    surface_metallic = clamp(
        surface_metallic + material.pbr_tweaks.y,
        0.0,
        1.0
    );
    surface_ao = clamp(surface_ao + material.pbr_tweaks.z, 0.0, 1.0);
    uint debug_mode = 0u;
    if (debug_mode == 1u) {
        return float4((float3)final_alpha, 1.0);
    }
    if (debug_mode == 2u) {
        return float4((float3)sampled_colour.a, 1.0);
    }
    if (debug_mode == 3u) {
        return float4((float3)input.colour.a, 1.0);
    }
    if (debug_mode == 4u) {
        return float4(material.decal_opacity.rgb, 1.0);
    }
    if (debug_mode == 5u) {
        return float4((float3)dirt_mask, 1.0);
    }
    if (debug_mode == 6u) {
        return float4(palette_tint, 1.0);
    }
    if (debug_mode == 7u) {
        return float4(packed_material, 1.0);
    }
    if (debug_mode == 8u) {
        return float4((float3)specular_texture_intensity, 1.0);
    }
    if (debug_mode == 9u) {
        return float4(weights.rgb, 1.0);
    }
    if (debug_mode == 10u) {
        return float4(
            sample_rage(
                terrain_tint_texture,
                material_sampler,
                terrain_lookup_uv(input)
            ).rgb,
            1.0
        );
    }
    if (debug_mode == 11u) {
        return float4((float3)wetness_response, 1.0);
    }
    if (debug_mode == 13u) {
        return float4(terrain_material_b.rgb, 1.0);
    }
    // Cut-outs in the main view with the game's sub-sampled alpha (Rdr2/cutout.hlsl), elsewhere by the alpha test.
    float sub_sample_mark = 1.0;
    if (alpha_mode == 1u) {
        if (sub_sampled_view && rdr2_sub_sampled(material.flags.w)) {
            float coverage = rdr2_cutout_coverage(albedo.a, material.flags.w);
            if (scene.eye.w > 0.0) {
                if (rdr2_dither_drops(input.position.xy, input.uv.x, coverage, (uint)scene.eye.w)) {
                    discard;
                }
            } else {
                if (rdr2_sub_sample_drops(input.position.xy, albedo.a, material.flags.w)) {
                    discard;
                }
                sub_sample_mark = rdr2_sub_sample_mark(coverage);
            }
        } else if (albedo.a < material.emission_alpha_layers.y) {
            discard;
        }
    }

    float3 n = sample_normal(input, weights);
    if (!front_facing) {
        n = -n;
    }
    if (debug_mode == 12u) {
        return float4(n * 0.5 + 0.5, 1.0);
    }
    bool is_normal_only_decal = (material.flags.w & 4u) != 0u;
    if (is_normal_only_decal) {
        float3 receiver_normal = normalize(input.normal);
        if (!front_facing) {
            receiver_normal = -receiver_normal;
        }
        float sunlit = sun_shadow(input.world_position, receiver_normal);
        float3 receiver = max(decal_irradiance(receiver_normal, sunlit), (float3)0.0001);
        float3 bumped = decal_irradiance(n, sunlit);
        float coverage = clamp(
            albedo.a * material.decal_opacity.y,
            0.0,
            1.0
        );
        float3 modulation = lerp(
            (float3)1.0,
            clamp(bumped / receiver, (float3)0.0, (float3)2.0),
            coverage
        );
        return float4(modulation, 1.0);
    }
    float3 v = normalize(rdr2_eye() - input.world_position);
    float3 l = light.sun_direction.xyz;
    float3 h = normalize(v + l);
    float ndotl = max(dot(n, l), 0.0);
    float ndotv = max(dot(n, v), 0.0001);
    float roughness = surface_roughness;
    float metallic = surface_metallic;
    float3 base_colour = albedo.rgb;
    float3 f0 = clamp(
        lerp((float3)0.04, base_colour, metallic)
            + (float3)material.pbr_specular.w,
        (float3)0.0,
        (float3)1.0
    );
    if (native_terrain_blend()) {
        f0 = (float3)(clamp(1.0 - dot(weights, material.terrain_fresnel), 0.0, 0.08));
    } else if (lod_terrain_encoding() && material_map_mask != 0u) {
        // GBuffer2.x = saturate(SpecularTexture.R); the lighting pass reads f0 = 0.08 * GBuffer2.x.
        f0 = (float3)(0.08 * clamp(packed_material.r, 0.0, 1.0));
    }
    float3 fresnel_edge = fresnel_schlick(max(dot(h, v), 0.0), f0);
    float4 terrain_fresnel = ((terrain_flags() & 1u) != 0u ? material.terrain_fresnel : material.layer_fresnel);
    float fresnel_strength = clamp(
        dot(weights, terrain_fresnel) + terrain_wetness * 0.2,
        0.0,
        1.0
    );
    // Retail deferred terrain (HD and LOD) gets the full Schlick term from the tiled lighting pass.
    bool retail_terrain = native_terrain_blend() || lod_terrain_encoding();
    float3 fresnel = (retail_terrain ? fresnel_edge : lerp(f0, fresnel_edge, fresnel_strength));
    // The sun is a disk, not a point: widen the lobe by its angular radius and renormalize (Karis 2013),
    // so mirror-like wet surfaces show a sun-sized highlight instead of a sub-pixel spike.
    // RDR2's timecycle roughens its highlight at some hours.
    float sun_roughness = (rdr2_ambient_mapped() ? lerp(roughness, 1.0, ambient_maps.direct.z) : roughness);
    float alpha = sun_roughness * sun_roughness;
    float sun_alpha = clamp(alpha + 0.004756 * 0.5, 0.0, 1.0);
    float distribution = distribution_ggx(n, h, sqrt(sun_alpha)) * (alpha / sun_alpha) * (alpha / sun_alpha);
    float visibility = visibility_smith_schlick(ndotv, ndotl, sun_roughness);
    float specular_scale = material.pbr_specular.x * specular_texture_intensity;
    float2 brdf_scale_bias = environment_brdf(ndotv, roughness);
    float3 specular = distribution * visibility * fresnel * specular_scale;
    float3 diffuse = (1.0 - metallic) * base_colour * diffuse_burley(ndotv, ndotl, max(dot(l, h), 0.0), roughness);

    float ao = surface_ao;
    if ((material.flags.y & 1u) != 0u) {
        ao *= sample_rage(occlusion_texture, material_sampler, (two_layers() ? input.uv2 : input.uv)).r;
    }
    // The viewer has no screen-space mask: every surface reads the cascades (Scene/light.hlsl's sun_shadow), on the side of
    // its geometric normal being drawn. A world's screen-space occlusion is taken out after (Post/ambient_occlusion.hlsl).
    float screen_occlusion = 1.0;
    float sun_visibility = sun_shadow(input.world_position, (front_facing ? normalize(input.normal) : -normalize(input.normal)))
        * rdr2_cloud_light(input.world_position) * parallax_sun;
    // Baked and screen-space occlusion describe the same missing light; combine with min, not product.
    float ambient_visibility = min(ao, screen_occlusion);
    float3 diffuse_colour = base_colour * (1.0 - metallic);
    float3 lit = (float3)0.0;
    float3 ambient = (float3)0.0;
    // What comes from the sun's way, and how much of what's reflected is kept, by how open the place is.
    float3 sun = rdr2_sun();
    float open_reflection = 1.0;
    if (rdr2_ambient_mapped()) {
        // The game's: the ambient map's, by the material's occlusion and its vertices' together, squared.
        if (!retail_terrain && !leaves && !far_tree && material.grass_settings.w < 0.5) {
            ambient_visibility *= input.colour.r;
        }
        ambient_visibility *= ambient_visibility;
        float open = rdr2_place_openness(input.world_position + scene.origin.xyz, n, shaded_room.w > 0.5);
        ambient = rdr2_ambient_light(input.world_position, n, open) * ambient_visibility;
        if (shaded_room.w > 0.5) {
            ambient += rdr2_room_ambient(n);
        }
        open *= ambient_visibility;
        sun = rdr2_open_sun(open);
        open_reflection = rdr2_open_reflection(open, length(input.world_position - rdr2_eye()));
        lit = diffuse_colour * ambient;
        occludable(lit, 1.0, n, diffuse_colour);
    } else {
        float3 irradiance = sky_irradiance(n);
        lit = diffuse_colour * irradiance * multi_bounce_occlusion(ambient_visibility, diffuse_colour);
        occludable(diffuse_colour * irradiance, ao, n, diffuse_colour);
    }
    // Specular ambient: analytic sky along the reflection, widened towards irradiance with roughness.
    float3 reflected = reflect(-v, n);
    // The sky-view LUT is unfiltered; rough lobes average most of the sky, so fade towards the
    // cosine-convolved harmonics along the reflection (Karis-style roughness blend) instead of
    // mirroring the bright Mie halo around the sun onto rough ground.
    float3 prefiltered = rdr2_sky(reflected, roughness);
    if (rdr2_ambient_mapped() && shaded_room.w > 0.5) {
        // An interior reflects itself, not the sky: what light there is at the place from the way that's reflected.
        prefiltered = rdr2_ambient_light(input.world_position, reflected, rdr2_place_openness(input.world_position + scene.origin.xyz, reflected, true))
            + rdr2_room_ambient(reflected);
        open_reflection = ambient_visibility;
    }
    if (!rdr2_ambient_mapped()) {
        prefiltered = lerp(prefiltered, sky_irradiance(reflected), smoothstep(0.05, 0.55, roughness));
    }
    // Horizon occlusion: normal-mapped reflections cannot see sky below the geometric surface.
    float3 geometric = (front_facing ? normalize(input.normal) : -normalize(input.normal));
    float horizon = clamp(1.0 + 1.3 * dot(reflected, geometric), 0.0, 1.0);
    float3 environment = prefiltered * horizon * horizon;
    // The split-sum bias is the Fresnel edge term; authored fresnel strength attenuates it as it does for the sun.
    float edge_strength = (retail_terrain ? 1.0 : fresnel_strength);
    float3 reflection = environment * (f0 * brdf_scale_bias.x + brdf_scale_bias.y * edge_strength * fresnel_f90(f0))
        * (rdr2_ambient_mapped() ? open_reflection : specular_occlusion(ndotv, ambient_visibility, roughness)) * clamp(specular_scale, 0.0, 1.0);
    if (rdr2_ambient_mapped()) {
        reflection *= ambient_maps.world.w * rdr2_reflection_kept(reflection, ambient, ndotv, roughness);
    }
    lit += reflection;
    lit += (diffuse + specular)
        * sun
        * ndotl
        * sun_visibility;
    if (translucency > 0.0) {
        lit += diffuse_colour * leaf_translucency(translucency, dot(n, l), -dot(v, l)) / PI * sun * sun_visibility;
    }
    lit += local_irradiance(input.position.xy, input.relative_position, n, v, base_colour,
        f0, roughness, metallic, specular_scale, edge_strength);
    if (material.flags.z != 0u) {
        lit += sample_rage(emissive_texture, material_sampler, input.uv).rgb
            * material.emission_alpha_layers.x;
    }
    float output_alpha = sub_sample_mark;
    if (alpha_mode == 2u) {
        output_alpha = albedo.a;
    }
    if (is_decal) {
        output_alpha = final_alpha;
        if (output_alpha <= 0.001) {
            discard;
        }
    }
    lit = apply_aerial_perspective(lit, input.world_position, input.position.xy);
    return float4(lit, output_alpha);
}
