// What Watch Dogs' material programs share: their bindings, the vertex stage, the G-buffer their deferred
// passes fill, the game's deferred lighting of it (meta\deferredlighting.fx, lighting.inc.fx) and its forward lighting
// (forwardlighting.inc.fx), lit with the game's environment preset at the viewer's hour. Each type's file
// (<type>.wgsl) follows it and defines wd_shade, the colour and alpha its pixel ends up with.
// Put after scene.wgsl and light.wgsl.

// A type's constants: 32 vectors its C# mapping (Rendering/WatchDogs/*.cs) fills and its file names; the last, v[31],
// is the framework's: x is one when the material is blended (WatchDogsMaterial.Blended), y and z its pull towards the
// camera (WatchDogsMaterial.CameraPull), w one when it is added (WatchDogsMaterial.Additive).
struct WdParams {
    v: array<vec4f, 32>,
};

@group(1) @binding(0) var<uniform> wd: WdParams;
@group(1) @binding(1) var wd_sampler: sampler;
@group(1) @binding(2) var wd_t0: texture_2d<f32>;
@group(1) @binding(3) var wd_t1: texture_2d<f32>;
@group(1) @binding(4) var wd_t2: texture_2d<f32>;
@group(1) @binding(5) var wd_t3: texture_2d<f32>;
@group(1) @binding(6) var wd_t4: texture_2d<f32>;
@group(1) @binding(7) var wd_t5: texture_2d<f32>;
@group(1) @binding(8) var wd_t6: texture_2d<f32>;
@group(1) @binding(9) var wd_t7: texture_2d<f32>;
@group(1) @binding(10) var wd_t8: texture_2d<f32>;
@group(1) @binding(11) var wd_t9: texture_2d<f32>;
@group(1) @binding(12) var wd_t10: texture_2d<f32>;

struct WdVertex {
    @location(0) position: vec3f,
    @location(1) normal: vec3f,
    @location(2) tangent: vec4f,
    @location(3) uv0: vec2f,
    @location(4) uv1: vec2f,
    @location(5) colour0: vec4f,
    // The vertex colour, its alpha the ambient occlusion (VertexDeclaration.inc.fx: occlusion = color.a).
    @location(6) colour1: vec4f,
    @location(7) uv2: vec2f,
};

struct WdVaryings {
    @builtin(position) position: vec4f,
    // The position relative to the scene's origin.
    @location(0) relative: vec3f,
    @location(1) normal: vec3f,
    @location(2) tangent: vec3f,
    @location(3) binormal: vec3f,
    // Both UV sets, as the game's SMeshVertex.uvs: the first in xy, the second in zw.
    @location(4) uvs: vec4f,
    // The vertex colour (RGBA, the alpha the occlusion).
    @location(5) colour: vec4f,
    @location(6) fade: vec2f,
    @location(7) building_tint: vec4f,
    @location(8) @interpolate(flat) placement: vec3f,
};

@vertex
fn vs_wd(stored: WdVertex) -> WdVaryings {
    // The type's own step first: the vertex as stored (vertex.wgsl), or as its vertex shader builds it.
    return wd_project(wd_vertex(stored));
}

fn wd_project(vertex: WdVertex) -> WdVaryings {
    var output: WdVaryings;
    // Pulled towards the camera by v[31].y, plus v[31].z per unit of its distance (WatchDogsMaterial.CameraPull):
    // WindowLight's guard against z-fighting with the building its windows lie on.
    var position = vertex.position;
    let pull = wd.v[31].yz;
    let camera_to_point = position - (scene.eye.xyz - scene.origin.xyz);
    let camera_to_point_distance = length(camera_to_point);
    if (any(pull != vec2f(0.0)) && camera_to_point_distance > 0.0) {
        position -= camera_to_point / camera_to_point_distance * (pull.x + camera_to_point_distance * pull.y);
    }
    output.position = scene.view_projection * vec4f(position, 1.0);
    output.relative = position;
    output.normal = vertex.normal;
    output.tangent = vertex.tangent.xyz;
    // The binormal as stored, rebuilt from the tangent's handedness as SurfaceVertex keeps it.
    output.binormal = cross(vertex.tangent.xyz, vertex.normal) * vertex.tangent.w;
    output.uvs = vec4f(vertex.uv0, vertex.uv1);
    output.colour = vertex.colour1;
    output.building_tint = vec4f(vertex.colour0.rgb * 2.0, vertex.uv2.x);
    output.placement = vec3f(0.0);
    return output;
}

@fragment
fn fs_wd(input: WdVaryings, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    return wd_shade(input, front);
}

fn on(flag: f32) -> bool {
    return flag > 0.5;
}

// What wd_shade returns: the colour, and the alpha only when the material is blended. The viewport reads its target's
// alpha as coverage (tonemap.wgsl's composite), so an opaque or cut-out surface writes one, as surface.wgsl's do. An
// added one (v[31].w) goes out already scaled by its alpha, as the game's SrcAlpha-One blend scales it, and covers the
// backdrop by its brightest channel (the viewer's choice, kept by the pipeline's max: where it adds nothing, the
// backdrop shows; where it lies over a surface, that stays covered).
fn wd_output(colour: vec3f, alpha: f32) -> vec4f {
    if (on(wd.v[31].w)) {
        let added = colour * saturate(alpha);
        return vec4f(added, saturate(max(added.r, max(added.g, added.b))));
    }
    return vec4f(colour, select(1.0, saturate(alpha), on(wd.v[31].x)));
}

// VertexDeclaration.inc.fx's SwitchGroupAndTiling: both UV sets in one vector, the tiling on the set it uses.
fn switch_group_and_tiling(uvs: vec4f, uv_tiling: vec4f) -> vec2f {
    let t = uvs * uv_tiling;
    return t.xy + t.zw;
}

// NormalMap.inc.fx on PC (NORMALMAP_COMPRESSED_DXT5_GA): X in alpha, Y in green, Z rebuilt.
fn wd_uncompress_normal_map(sampled: vec4f) -> vec3f {
    var n = vec3f(sampled.a, sampled.g, 0.0) * 2.0 - 1.0;
    n.z = sqrt(1.0 - saturate(dot(n.xy, n.xy)));
    return n;
}

// A tangent-space normal into world space, by the interpolated frame.
fn wd_tangent_to_world(input: WdVaryings, normal_ts: vec3f) -> vec3f {
    return normal_ts.x * normalize(input.tangent) + normal_ts.y * normalize(input.binormal) + normal_ts.z * normalize(input.normal);
}

// From the pixel to the eye, normalised.
fn wd_to_camera(relative: vec3f) -> vec3f {
    return normalize(scene.eye.xyz - scene.origin.xyz - relative);
}

// SRGBToLinear, for colours the shaders convert themselves.
fn wd_srgb_to_linear(c: vec3f) -> vec3f {
    return srgb_to_linear(c);
}

// The G-buffer a deferred pass writes (GBuffer.inc.fx's GBuffer, before ConvertToGBufferRaw packs it).
struct WdGBuffer {
    albedo: vec3f,
    alpha: f32,
    specular_mask: f32,
    glossiness: f32,
    reflectance: f32,
    normal: vec3f,
    ambient_occlusion: f32,
    translucency: f32,
    half_lambert: bool,
    is_character: bool,
    is_hair: bool,
    // isDeferredReflectionOn: false where the material bakes its own reflection (CUSTOM_REFLECTION, MATCAP).
    deferred_reflection: bool,
};

// GBuffer.inc.fx's InitGBufferValues.
fn wd_gbuffer() -> WdGBuffer {
    var g: WdGBuffer;
    g.albedo = vec3f(0.0);
    g.alpha = 1.0;
    g.specular_mask = 0.0;
    g.glossiness = 1.0;
    g.reflectance = 0.04;
    g.normal = vec3f(0.0, 0.0, 1.0);
    g.ambient_occlusion = 1.0;
    g.translucency = 0.0;
    g.half_lambert = false;
    g.is_character = false;
    g.is_hair = false;
    g.deferred_reflection = true;
    return g;
}

// Lighting.inc.fx's ClampFacingAttenuation.
fn wd_clamp_facing(d: f32, half_lambert: bool, is_character: bool, is_hair: bool) -> vec3f {
    var result = vec3f(d);
    if (is_character) {
        // bias to make it look more like skin
        result = saturate(d * vec3f(0.45, 0.5, 0.5) + vec3f(0.55, 0.5, 0.5));
    }
    if (is_hair || (!is_character && half_lambert)) {
        result = vec3f(d * 0.5 + 0.5);
    }
    if (is_character || is_hair) {
        result = result * result;
        result = result * result;
    }
    return saturate(result);
}

// Lighting.inc.fx's ComputeSpecular with the material defaults (GetDefaultMaterialContext): Schlick's fresnel,
// Blinn-Phong's distribution, the simplified Neumann normalisation and Neumann-Neumann visibility.
fn wd_specular(normal: vec3f, to_camera: vec3f, to_light: vec3f, power: f32, reflectance: f32, specular_intensity: f32) -> f32 {
    let halfway = normalize(to_light + to_camera);
    let ndoth = saturate(dot(normal, halfway));
    let ndotl = saturate(dot(normal, to_light));
    let ndotv = saturate(dot(normal, to_camera));
    let ldoth = saturate(dot(to_light, halfway));
    let fresnel = reflectance + (1.0 - reflectance) * pow(1.0 - ldoth, 5.0);
    let distribution = pow(ndoth, power);
    let normalization = 0.0397436 * power + 0.0856832;
    let visibility = 1.0 / max(max(ndotl, ndotv), 0.0000001);
    return specular_intensity * fresnel * distribution * normalization * visibility * ndotl;
}

// Lighting.inc.fx's GetReflectionFresnel (REFLECTION_FRESNEL 1).
fn wd_reflection_fresnel(normal: vec3f, to_camera: vec3f, glossiness: f32, reflectance: f32) -> f32 {
    let ndotv = saturate(dot(normal, to_camera));
    let s = max(glossiness, reflectance) - reflectance;
    return s * pow(saturate(1.0 - ndotv), 5.0) + reflectance;
}

// Ambient.inc.fx's EvaluateAmbientSkyLight, high contrast.
fn wd_ambient_sky_light(normal: vec3f, upper: vec3f, lower: vec3f) -> vec3f {
    var weights = normal.z * vec2f(0.5, -0.5) + vec2f(0.5, 0.5);
    weights *= weights;
    return upper * weights.x + lower * weights.y;
}

// The sun's shadow at the pixel, by LightShadowFactor.
fn wd_sun_shadow(relative: vec3f, normal: vec3f) -> f32 {
    return sun_shadow(relative, normal) * wd_light.parameters.y + wd_light.parameters.z;
}

// The reflection the game samples in the reflected direction: its dynamic paraboloid, here the viewer's map, the mip by
// glossiness over the map's own (MaxParaboloidReflectionMipIndex is set in code).
fn wd_environment(reflected: vec3f, glossiness: f32) -> vec3f {
    let mips = max(light.reflection.x - 1.0, 0.0);
    return textureSampleLevel(reflection_map, reflection_sampler, paraboloid_uv(reflected), glossiness * -mips + mips).rgb;
}

// Batch lights use the same screen clusters as the other worlds. The game's
// quadratic falloff uses (distance + 1) and reaches zero at the authored radius.
fn wd_local_light(normal: vec3f, to_camera: vec3f, albedo: vec3f, specular: vec3f, power: f32, reflectance: f32) -> vec3f {
    let list = local_light_list();
    var sum = vec3f(0.0);
    for (var i = 0u; i < list.y; i++) {
        let source = local_lights[local_light_tiles[list.x + i]];
        let delta = source.position_radius.xyz - local_place;
        let radius = source.position_radius.w;
        let d2 = dot(delta, delta);
        if (d2 >= radius * radius || dot(normal, delta) <= 0.0) { continue; }
        let distance = sqrt(d2);
        let incoming = delta / max(distance, 0.0001);
        let edge = 1.0 / ((radius + 1.0) * (radius + 1.0));
        var falloff = (1.0 / ((distance + 1.0) * (distance + 1.0)) - edge) / max(1.0 - edge, 0.0001);
        if (source.colour_type.w == 1.0) {
            let cone = dot(-incoming, source.direction_inner.xyz);
            let outer = source.outer_falloff.x;
            falloff *= saturate((cone - outer) / max(source.direction_inner.w - outer, 0.0001));
        }
        if ((u32(source.flags_specular.x) & 32u) != 0u) {
            falloff *= wd_switched_on(source.position_radius.xyz + scene.origin.xyz, vec4f(1.0, 0.0, 0.0, 0.0));
        }
        if (falloff <= 0.0) { continue; }
        let highlight = wd_specular(normal, to_camera, incoming, power, reflectance, 1.0);
        sum += source.colour_type.rgb * falloff * (albedo * dot(normal, incoming) + specular * highlight);
    }
    return sum;
}

// meta\deferredlighting.fx's ComputePixel over a G-buffer: its occlusion on the albedo and the specular, the sun
// (ProcessLight's SSunLight), the sky's ambient (ProcessAmbient without probes) and the reflection (ProcessReflection),
// then albedo times the diffuse plus the specular, by ExposureScale.
fn wd_deferred_light(g: WdGBuffer, relative: vec3f) -> vec3f {
    let to_camera = wd_to_camera(relative);
    let normal = normalize(g.normal);
    let specular_power = exp2(13.0 * g.glossiness);
    let albedo = g.albedo * g.ambient_occlusion;
    let specular_intensity = g.specular_mask * g.ambient_occlusion;

    var diffuse_sum = vec3f(0.0);
    var specular_sum = vec3f(0.0);

    // The sun: its colour from the back colour (none here) towards the front by the shadow, and by facing.
    let to_light = normalize(light.sun_direction.xyz);
    let shadow = wd_sun_shadow(relative, normal);
    let back_colour = vec3f(0.0);
    let light_colour = mix(back_colour, wd_light.sun_front.rgb, shadow);
    let intensity = dot(normal, to_light);
    diffuse_sum += mix(back_colour, light_colour, wd_clamp_facing(intensity, g.half_lambert, g.is_character, g.is_hair));
    diffuse_sum += mix(back_colour, light_colour, wd_clamp_facing(-intensity, g.half_lambert, false, false)) * g.translucency;
    specular_sum += wd_specular(normal, to_camera, to_light, specular_power, g.reflectance, specular_intensity) * light_colour;

    // The ambient: the sky above, the ground below.
    diffuse_sum += wd_ambient_sky_light(normal, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb);

    // The reflection, by fresnel, glossiness and the specular occlusion, and by the occlusion; a character's wraps
    // towards the sky (skinReflectionWrap).
    if (g.deferred_reflection) {
        var reflected = reflect(-to_camera, normal);
        if (g.is_character) {
            let skin_reflection_wrap = 0.96;
            reflected.z = (reflected.z + skin_reflection_wrap) / (skin_reflection_wrap + 1.0);
            reflected = normalize(reflected);
        }
        var reflection = wd_environment(reflected, g.glossiness);
        reflection *= wd_reflection_fresnel(normal, to_camera, g.glossiness, g.reflectance);
        reflection *= g.glossiness;
        reflection *= specular_intensity;
        reflection *= g.ambient_occlusion;
        specular_sum += reflection;
    }

    let local = wd_local_light(normal, to_camera, albedo, vec3f(specular_intensity), specular_power, g.reflectance);
    return (albedo * diffuse_sum + specular_sum + local) * wd_light.parameters.x;
}

// ForwardLighting.inc.fx's ComputeLighting for the sun and the ambient (SUN, AMBIENT, SAMPLE_SHADOW), for what is drawn
// forward: (albedo times the diffuse and ambient) plus the specular by its colour, plus the reflection scaled by the
// incoming light, by ExposureScale. The ambient is the sky's, the game's probes being absent.
struct WdForwardInput {
    albedo: vec3f,
    normal: vec3f,
    // What reflects, scaled by the incoming light rather than by albedo.
    reflection: vec3f,
    specular: vec3f,
    specular_power: f32,
    reflectance: f32,
    ambient_occlusion: f32,
    half_lambert: bool,
};

fn wd_forward_light(input: WdForwardInput, relative: vec3f) -> vec3f {
    let to_camera = wd_to_camera(relative);
    let normal = normalize(input.normal);
    let ambient = wd_ambient_sky_light(normal, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb) * input.ambient_occlusion;
    let to_light = normalize(light.sun_direction.xyz);
    let n_dot_l = dot(normal, to_light);
    var facing = saturate(n_dot_l);
    if (input.half_lambert) {
        facing = n_dot_l * 0.5 + 0.5;
    }
    let halfway = normalize(to_light + to_camera);
    let ndoth = saturate(dot(normal, halfway));
    let ndotl = saturate(dot(normal, to_light));
    let ndotv = saturate(dot(normal, to_camera));
    let ldoth = saturate(dot(to_light, halfway));
    let n = input.specular_power;
    let fresnel = input.reflectance + (1.0 - input.reflectance) * pow(1.0 - ldoth, 5.0);
    let specular_attenuation = fresnel * pow(ndoth, n) * (0.0397436 * n + 0.0856832) / max(max(ndotl, ndotv), 0.0000001) * ndotl;
    let incoming = wd_light.sun_front.rgb * wd_sun_shadow(relative, normal);
    var diffuse = incoming * facing + ambient;
    // LightSpecularIntensity is set in code: one.
    var specular = incoming * specular_attenuation * input.specular;
    specular += diffuse * input.reflection;
    diffuse *= input.albedo;
    let local = wd_local_light(normal, to_camera, input.albedo, input.specular, n, input.reflectance);
    return (diffuse + specular + local) * wd_light.parameters.x;
}
