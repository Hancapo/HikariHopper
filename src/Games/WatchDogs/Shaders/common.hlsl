// What Watch Dogs' material programs share: their bindings, the vertex stage, the G-buffer their deferred
// passes fill, the game's deferred lighting of it (meta\deferredlighting.fx, lighting.inc.fx) and its forward lighting
// (forwardlighting.inc.fx), lit with the game's environment preset at the viewer's hour. Each type's file
// (<type>.hlsl) follows it and defines wd_shade, the colour and alpha its pixel ends up with.
// Put after scene.hlsl and light.hlsl.

// A type's constants: 32 vectors its C# mapping (Rendering/WatchDogs/*.cs) fills and its file names; the last, v[31],
// is the framework's: x is one when the material is blended (WatchDogsMaterial.Blended), y and z its pull towards the
// camera (WatchDogsMaterial.CameraPull), w one when it is added (WatchDogsMaterial.Additive).
struct WdParams {
    float4 v[32];
};

#ifdef HH_INDIRECT
ConstantBuffer<WdParams> wdHeap[] : register(b0, space110);
#define wd wdHeap[materialBase + 1]
#else
ConstantBuffer<WdParams> wd : register(b0, space2);
#endif
static const SamplerState wd_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(wd_t0, 2);
MATERIAL_TEXTURE(wd_t1, 3);
MATERIAL_TEXTURE(wd_t2, 4);
MATERIAL_TEXTURE(wd_t3, 5);
MATERIAL_TEXTURE(wd_t4, 6);
MATERIAL_TEXTURE(wd_t5, 7);
MATERIAL_TEXTURE(wd_t6, 8);
MATERIAL_TEXTURE(wd_t7, 9);
MATERIAL_TEXTURE(wd_t8, 10);
MATERIAL_TEXTURE(wd_t9, 11);
MATERIAL_TEXTURE(wd_t10, 12);

struct WdVertex {
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float2 uv1 : LOC4;
    float4 colour0 : LOC5;
    // The vertex colour, its alpha the ambient occlusion (VertexDeclaration.inc.fx: occlusion = color.a).
    float4 colour1 : LOC6;
    float2 uv2 : LOC7;
};

struct WdVaryings {
    float4 position : SV_Position;
    // The position relative to the scene's origin.
    float3 relative : LOC0;
    float3 normal : LOC1;
    float3 tangent : LOC2;
    float3 binormal : LOC3;
    // Both UV sets, as the game's SMeshVertex.uvs: the first in xy, the second in zw.
    float4 uvs : LOC4;
    // The vertex colour (RGBA, the alpha the occlusion).
    float4 colour : LOC5;
    float2 fade : LOC6;
    float4 building_tint : LOC7;
    nointerpolation float3 placement : LOC8;
};

WdVaryings wd_project(WdVertex vertex);
WdVertex wd_vertex(WdVertex stored);
float4 wd_shade(WdVaryings input, bool front);

WdVaryings vs_wd(WdVertex stored)
{
    // The type's own step first: the vertex as stored (vertex.hlsl), or as its vertex shader builds it.
    return wd_project(wd_vertex(stored));
}

WdVaryings wd_project(WdVertex vertex)
{
    WdVaryings output = (WdVaryings)0;
    // Pulled towards the camera by v[31].y, plus v[31].z per unit of its distance (WatchDogsMaterial.CameraPull):
    // WindowLight's guard against z-fighting with the building its windows lie on.
    float3 position = vertex.position;
    float2 pull = wd.v[31].yz;
    float3 camera_to_point = position - (scene.eye.xyz - scene.origin.xyz);
    float camera_to_point_distance = length(camera_to_point);
    if (any(pull != (float2)0.0) && camera_to_point_distance > 0.0) {
        position -= camera_to_point / camera_to_point_distance * (pull.x + camera_to_point_distance * pull.y);
    }
    output.position = mul(float4(position, 1.0), scene.view_projection);
    output.relative = position;
    output.normal = vertex.normal;
    output.tangent = vertex.tangent.xyz;
    // The binormal as stored, rebuilt from the tangent's handedness as SurfaceVertex keeps it.
    output.binormal = cross(vertex.tangent.xyz, vertex.normal) * vertex.tangent.w;
    output.uvs = float4(vertex.uv0, vertex.uv1);
    output.colour = vertex.colour1;
    output.building_tint = float4(vertex.colour0.rgb * 2.0, vertex.uv2.x);
    output.placement = (float3)0.0;
    return output;
}

float4 fs_wd(WdVaryings input, bool front : SV_IsFrontFace) : SV_Target0
{
    return wd_shade(input, front);
}

bool on(float flag)
{
    return flag > 0.5;
}

// What wd_shade returns: the colour, and the alpha only when the material is blended. The viewport reads its target's
// alpha as coverage (tonemap.hlsl's composite), so an opaque or cut-out surface writes one, as surface.hlsl's do. An
// added one (v[31].w) goes out already scaled by its alpha, as the game's SrcAlpha-One blend scales it, and covers the
// backdrop by its brightest channel (the viewer's choice, kept by the pipeline's max: where it adds nothing, the
// backdrop shows; where it lies over a surface, that stays covered).
float4 wd_output(float3 colour, float alpha)
{
    if (on(wd.v[31].w)) {
        float3 added = colour * saturate(alpha);
        return float4(added, saturate(max(added.r, max(added.g, added.b))));
    }
    return float4(colour, (on(wd.v[31].x) ? saturate(alpha) : 1.0));
}

// VertexDeclaration.inc.fx's SwitchGroupAndTiling: both UV sets in one vector, the tiling on the set it uses.
float2 switch_group_and_tiling(float4 uvs, float4 uv_tiling)
{
    float4 t = uvs * uv_tiling;
    return t.xy + t.zw;
}

// NormalMap.inc.fx on PC (NORMALMAP_COMPRESSED_DXT5_GA): X in alpha, Y in green, Z rebuilt.
float3 wd_uncompress_normal_map(float4 sampled)
{
    float3 n = float3(sampled.a, sampled.g, 0.0) * 2.0 - 1.0;
    n.z = sqrt(1.0 - saturate(dot(n.xy, n.xy)));
    return n;
}

// A tangent-space normal into world space, by the interpolated frame.
float3 wd_tangent_to_world(WdVaryings input, float3 normal_ts)
{
    return normal_ts.x * normalize(input.tangent) + normal_ts.y * normalize(input.binormal) + normal_ts.z * normalize(input.normal);
}

// From the pixel to the eye, normalised.
float3 wd_to_camera(float3 relative)
{
    return normalize(scene.eye.xyz - scene.origin.xyz - relative);
}

// SRGBToLinear, for colours the shaders convert themselves.
float3 wd_srgb_to_linear(float3 c)
{
    return srgb_to_linear(c);
}

// The G-buffer a deferred pass writes (GBuffer.inc.fx's GBuffer, before ConvertToGBufferRaw packs it).
struct WdGBuffer {
    float3 albedo;
    float alpha;
    float specular_mask;
    float glossiness;
    float reflectance;
    float3 normal;
    float ambient_occlusion;
    float translucency;
    bool half_lambert;
    bool is_character;
    bool is_hair;
    // isDeferredReflectionOn: false where the material bakes its own reflection (CUSTOM_REFLECTION, MATCAP).
    bool deferred_reflection;
};

// GBuffer.inc.fx's InitGBufferValues.
WdGBuffer wd_gbuffer()
{
    WdGBuffer g = (WdGBuffer)0;
    g.albedo = (float3)0.0;
    g.alpha = 1.0;
    g.specular_mask = 0.0;
    g.glossiness = 1.0;
    g.reflectance = 0.04;
    g.normal = float3(0.0, 0.0, 1.0);
    g.ambient_occlusion = 1.0;
    g.translucency = 0.0;
    g.half_lambert = false;
    g.is_character = false;
    g.is_hair = false;
    g.deferred_reflection = true;
    return g;
}

// Lighting.inc.fx's ClampFacingAttenuation.
float3 wd_clamp_facing(float d, bool half_lambert, bool is_character, bool is_hair)
{
    float3 result = (float3)d;
    if (is_character) {
        // bias to make it look more like skin
        result = saturate(d * float3(0.45, 0.5, 0.5) + float3(0.55, 0.5, 0.5));
    }
    if (is_hair || (!is_character && half_lambert)) {
        result = (float3)(d * 0.5 + 0.5);
    }
    if (is_character || is_hair) {
        result = result * result;
        result = result * result;
    }
    return saturate(result);
}

// Lighting.inc.fx's ComputeSpecular with the material defaults (GetDefaultMaterialContext): Schlick's fresnel,
// Blinn-Phong's distribution, the simplified Neumann normalisation and Neumann-Neumann visibility.
float wd_specular(float3 normal, float3 to_camera, float3 to_light, float power, float reflectance, float specular_intensity)
{
    float3 halfway = normalize(to_light + to_camera);
    float ndoth = saturate(dot(normal, halfway));
    float ndotl = saturate(dot(normal, to_light));
    float ndotv = saturate(dot(normal, to_camera));
    float ldoth = saturate(dot(to_light, halfway));
    float fresnel = reflectance + (1.0 - reflectance) * pow(1.0 - ldoth, 5.0);
    float distribution = pow(ndoth, power);
    float normalization = 0.0397436 * power + 0.0856832;
    float visibility = 1.0 / max(max(ndotl, ndotv), 0.0000001);
    return specular_intensity * fresnel * distribution * normalization * visibility * ndotl;
}

// Lighting.inc.fx's GetReflectionFresnel (REFLECTION_FRESNEL 1).
float wd_reflection_fresnel(float3 normal, float3 to_camera, float glossiness, float reflectance)
{
    float ndotv = saturate(dot(normal, to_camera));
    float s = max(glossiness, reflectance) - reflectance;
    return s * pow(saturate(1.0 - ndotv), 5.0) + reflectance;
}

// The sun's shadow at the pixel, by LightShadowFactor.
float wd_sun_shadow(float3 relative, float3 normal)
{
    return sun_shadow(relative, normal) * wd_light.parameters.y + wd_light.parameters.z;
}

// The reflection the game samples in the reflected direction: its dynamic paraboloid, here the viewer's map, the mip by
// glossiness over the map's own (MaxParaboloidReflectionMipIndex is set in code).
float3 wd_environment(float3 reflected, float glossiness)
{
    float mips = max(light.reflection.x - 1.0, 0.0);
    return reflection_map.SampleLevel(reflection_sampler, paraboloid_uv(reflected), glossiness * -mips + mips).rgb;
}

// Batch lights use the same screen clusters as the other worlds. The game's
// quadratic falloff uses (distance + 1) and reaches zero at the authored radius.
float3 wd_local_light(float3 normal, float3 to_camera, float3 albedo, float3 specular, float power, float reflectance)
{
    uint2 list = local_light_list();
    float3 sum = (float3)0.0;
    for (uint i = 0u; i < list.y; i++) {
        LocalLight source = local_lights.Load<LocalLight>((local_light_tiles.Load<uint>((list.x + i) * 4)) * sizeof(LocalLight));
        float3 delta = source.position_radius.xyz - local_place;
        float radius = source.position_radius.w;
        float d2 = dot(delta, delta);
        if (d2 >= radius * radius || dot(normal, delta) <= 0.0) { continue; }
        float distance = sqrt(d2);
        float3 incoming = delta / max(distance, 0.0001);
        float edge = 1.0 / ((radius + 1.0) * (radius + 1.0));
        float falloff = (1.0 / ((distance + 1.0) * (distance + 1.0)) - edge) / max(1.0 - edge, 0.0001);
        if (source.colour_type.w == 1.0) {
            float cone = dot(-incoming, source.direction_inner.xyz);
            float outer = source.outer_falloff.x;
            falloff *= saturate((cone - outer) / max(source.direction_inner.w - outer, 0.0001));
        }
        if ((uint(source.flags_specular.x) & 32u) != 0u) {
            falloff *= wd_switched_on(source.position_radius.xyz + scene.origin.xyz, float4(1.0, 0.0, 0.0, 0.0));
        }
        if (falloff <= 0.0) { continue; }
        float highlight = wd_specular(normal, to_camera, incoming, power, reflectance, 1.0);
        sum += source.colour_type.rgb * falloff * (albedo * dot(normal, incoming) + specular * highlight);
    }
    return sum;
}

// meta\deferredlighting.fx's ComputePixel over a G-buffer: its occlusion on the albedo and the specular, the sun
// (ProcessLight's SSunLight), the light probes' ambient (LightProbes.fx) and the reflection (ProcessReflection),
// then albedo times the diffuse plus the specular, by ExposureScale.
float3 wd_deferred_light(WdGBuffer g, float3 relative)
{
    float3 to_camera = wd_to_camera(relative);
    float3 normal = normalize(g.normal);
    float specular_power = exp2(13.0 * g.glossiness);
    // GBuffer.inc.fx keeps only VertexAOIntensity of the vertices' occlusion.
    float ambient_occlusion = lerp(1.0, g.ambient_occlusion, wd_light.ambient_sky.w);
    float3 albedo = g.albedo * ambient_occlusion;
    float specular_intensity = g.specular_mask * ambient_occlusion;

    float3 diffuse_sum = (float3)0.0;
    float3 specular_sum = (float3)0.0;

    // The sun: its colour from the back colour (none here) towards the front by the shadow, and by facing.
    float3 to_light = normalize(light.sun_direction.xyz);
    float shadow = wd_sun_shadow(relative, normal);
    float3 back_colour = (float3)0.0;
    float3 light_colour = lerp(back_colour, wd_light.sun_front.rgb, shadow);
    float intensity = dot(normal, to_light);
    diffuse_sum += lerp(back_colour, light_colour, wd_clamp_facing(intensity, g.half_lambert, g.is_character, g.is_hair));
    diffuse_sum += lerp(back_colour, light_colour, wd_clamp_facing(-intensity, g.half_lambert, false, false)) * g.translucency;
    specular_sum += wd_specular(normal, to_camera, to_light, specular_power, g.reflectance, specular_intensity) * light_colour;

    diffuse_sum += wd_ambient(normal, to_camera, relative);

    // The reflection, by fresnel, glossiness and the specular occlusion, and by the occlusion; a character's wraps
    // towards the sky (skinReflectionWrap).
    if (g.deferred_reflection) {
        float3 reflected = reflect(-to_camera, normal);
        if (g.is_character) {
            float skin_reflection_wrap = 0.96;
            reflected.z = (reflected.z + skin_reflection_wrap) / (skin_reflection_wrap + 1.0);
            reflected = normalize(reflected);
        }
        float3 reflection = wd_environment(reflected, g.glossiness);
        reflection *= wd_reflection_fresnel(normal, to_camera, g.glossiness, g.reflectance);
        reflection *= g.glossiness;
        reflection *= specular_intensity;
        reflection *= ambient_occlusion;
        specular_sum += reflection;
    }

    float3 local = wd_local_light(normal, to_camera, albedo, (float3)specular_intensity, specular_power, g.reflectance);
    return (albedo * diffuse_sum + specular_sum + local) * wd_light.parameters.x;
}

// ForwardLighting.inc.fx's ComputeLighting for the sun and the ambient (SUN, AMBIENT, SAMPLE_SHADOW), for what is drawn
// forward: (albedo times the diffuse and ambient) plus the specular by its colour, plus the reflection scaled by the
// incoming light, by ExposureScale. The ambient is the light probes'.
struct WdForwardInput {
    float3 albedo;
    float3 normal;
    // What reflects, scaled by the incoming light rather than by albedo.
    float3 reflection;
    float3 specular;
    float specular_power;
    float reflectance;
    float ambient_occlusion;
    bool half_lambert;
};

float3 wd_forward_light(WdForwardInput input, float3 relative)
{
    float3 to_camera = wd_to_camera(relative);
    float3 normal = normalize(input.normal);
    float3 ambient = wd_ambient(normal, to_camera, relative) * input.ambient_occlusion;
    float3 to_light = normalize(light.sun_direction.xyz);
    float n_dot_l = dot(normal, to_light);
    float facing = saturate(n_dot_l);
    if (input.half_lambert) {
        facing = n_dot_l * 0.5 + 0.5;
    }
    float3 halfway = normalize(to_light + to_camera);
    float ndoth = saturate(dot(normal, halfway));
    float ndotl = saturate(dot(normal, to_light));
    float ndotv = saturate(dot(normal, to_camera));
    float ldoth = saturate(dot(to_light, halfway));
    float n = input.specular_power;
    float fresnel = input.reflectance + (1.0 - input.reflectance) * pow(1.0 - ldoth, 5.0);
    float specular_attenuation = fresnel * pow(ndoth, n) * (0.0397436 * n + 0.0856832) / max(max(ndotl, ndotv), 0.0000001) * ndotl;
    float3 incoming = wd_light.sun_front.rgb * wd_sun_shadow(relative, normal);
    float3 diffuse = incoming * facing + ambient;
    // LightSpecularIntensity is set in code: one.
    float3 specular = incoming * specular_attenuation * input.specular;
    specular += diffuse * input.reflection;
    diffuse *= input.albedo;
    float3 local = wd_local_light(normal, to_camera, input.albedo, input.specular, n, input.reflectance);
    return (diffuse + specular + local) * wd_light.parameters.x;
}
