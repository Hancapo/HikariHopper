// Watch Dogs' DriverEye: meta\mesh_drivereye.fx's forward blended pass, ported line for line, with its
// variations as flags rather than defines (Rendering/WatchDogs/DriverEye.cs says which). It draws only a reflection over
// the eye (paraboloid, static or a matcap atlas) plus EmissiveColor, and darkens what is under it towards
// AmbientOcclusionColor by the mask's blue. The game blends that by a second colour target (SrcBlend One, DestBlend
// Src1Color); the viewer has one target and blends by alpha, so this takes the program's own single-target path
// (SHADERMODEL < 40: DestBlend SrcAlpha, the darkening by AmbientOcclusionColor's luminance) and writes it as
// colour / (1 - m) with alpha 1 - m, which blends to the same colour + destination * m. Left out: the depth offset
// towards the camera (DepthOffset: the vertex stage is shared), skinning, the fog (none here: its factor zero), the
// character modifier's matcap override (MATCAP_OVERRIDE, set in code) and the static reflection's cube maps
// (REFLECTION_STATIC samples GlobalReflectionTexture, a cube: the viewer's paraboloid map stands in). Put after
// common.wgsl.
//
// Constants (wd.v): 0 MaskUVTiling, 1 NormalUVTiling1, 2 SpecularPower (power, a second one, both over 8192),
// 3 Reflectance (value, then a range the program doesn't read) and NormalIntensity, 4 ReflectionIntensityAndStretch
// (intensity, the matcap's HDR range, the paraboloid's stretch) and ReflectionAtlasIndex, 5 ReflectionVerticalFade
// (the lower fade's one less start and size, the upper's), 6 AmbientOcclusionColor, 7 EmissiveColor, 8 NORMALMAP,
// PER_PIXEL_GLOSSINESS, REFLECTION_STATIC, MATCAP, 9 HDR_MATCAP_REFLECTION, VERTICAL_STRETCH, UPPER_VERTICAL_FADE,
// LOWER_VERTICAL_FADE.
// Textures: t0 MaskTexture, t1 NormalTexture1, t2 ReflectionTexture (the matcap atlas).

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let normal_map = on(wd.v[8].x);
    let per_pixel_glossiness = on(wd.v[8].y);
    let matcap = on(wd.v[8].w);
    let hdr_matcap_reflection = on(wd.v[9].x);
    let vertical_stretch = on(wd.v[9].y);
    let upper_vertical_fade = on(wd.v[9].z);
    let lower_vertical_fade = on(wd.v[9].w);
    let reflectance = wd.v[3].x;
    let reflection_intensity_and_stretch = wd.v[4].xyz;
    let reflection_vertical_fade = wd.v[5];

    let mask_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    let vertex_to_camera = wd_to_camera(input.relative);

    // Sampled up front: WGSL samples only where control flow is uniform.
    let mask = textureSample(wd_t0, wd_sampler, mask_uv);
    let normal_sample = wd_uncompress_normal_map(textureSample(wd_t1, wd_sampler, normal_uv));

    let vertex_normal_ws = normalize(input.normal);
    var normal_ws = vertex_normal_ws;
    if (normal_map) {
        let normal_ts = vec3f(normal_sample.xy * wd.v[3].w, normal_sample.z);
        normal_ws = normalize(wd_tangent_to_world(input, normal_ts));
    }

    var glossiness: f32;
    var specular_power: f32;
    if (per_pixel_glossiness) {
        let gloss_max = wd.v[2].z;
        let gloss_min = wd.v[2].w;
        let gloss_range = gloss_max - gloss_min;
        glossiness = gloss_min + mask.r * gloss_range;
        specular_power = exp2(glossiness * 13.0);
    } else {
        specular_power = wd.v[2].x;
        glossiness = log2(specular_power) / 13.0;
    }

    // MATCAP: the atlas's square elements side by side, ReflectionAtlasIndex picking one (the vertex stage's
    // reflectionUvScaleBias, ReflectionTextureSize from the texture itself).
    let reflection_texture_size = vec2f(textureDimensions(wd_t2));
    let num_atlas_elements = max(floor(reflection_texture_size.x / max(reflection_texture_size.y, 1.0)), 1.0);
    let u_scale = 1.0 / num_atlas_elements;
    let u_bias = wd.v[4].w * u_scale;
    let reflection_uv_scale_bias = vec4f(0.5 * u_scale, -0.5, 0.5 * u_scale + u_bias, 0.5);
    let incident_vec = vertex_to_camera;
    var up_vec = scene.up.xyz;
    let right_vec = cross(up_vec, incident_vec);
    up_vec = cross(incident_vec, right_vec);
    let reflection_vector = vec2f(dot(right_vec, normal_ws), dot(up_vec, normal_ws));
    let reflection_uv = reflection_vector * reflection_uv_scale_bias.xy + reflection_uv_scale_bias.zw;
    // The matcaps are 256 square (nine mips): sharper the glossier.
    let reflection_texture = textureSampleLevel(wd_t2, wd_sampler, reflection_uv, glossiness * -9.0 + 9.0);

    var reflection_color: vec3f;
    var reflection_vector_z: f32;
    if (matcap) {
        reflection_color = reflection_texture.xyz * reflection_intensity_and_stretch.x;
        if (hdr_matcap_reflection) {
            reflection_color *= reflection_texture.w * reflection_intensity_and_stretch.y + 1.0;
        }
        let reflection_fresnel = wd_reflection_fresnel(normal_ws, vertex_to_camera, glossiness, reflectance);
        reflection_color *= reflection_fresnel;
        reflection_color *= glossiness;
        reflection_vector_z = reflection_vector.y;
    } else {
        // DYNAMIC/STATIC REFLECTION: ProcessReflection with a specular intensity of one, by fresnel, glossiness and
        // ReflectionIntensity.
        var reflected_ws = reflect(-vertex_to_camera, normal_ws);
        reflection_vector_z = reflected_ws.z;
        if (vertical_stretch) {
            // Lower stretch
            let stretch_divider = 1.0 / (1.0 + reflection_intensity_and_stretch.z);
            reflected_ws.z = reflection_vector_z * stretch_divider + reflection_intensity_and_stretch.z * stretch_divider;
            reflected_ws = normalize(reflected_ws);
        }
        var reflection = wd_environment(reflected_ws, glossiness);
        reflection *= wd_reflection_fresnel(normal_ws, vertex_to_camera, glossiness, reflectance);
        reflection *= glossiness;
        reflection *= reflection_intensity_and_stretch.x;
        reflection_color = reflection;
    }

    if (lower_vertical_fade) {
        // Lower fade
        let lower_fade_divider = 1.0 / reflection_vertical_fade.y;
        reflection_color *= saturate(reflection_vector_z * lower_fade_divider + reflection_vertical_fade.x * lower_fade_divider);
    }
    if (upper_vertical_fade) {
        // Upper fade
        let upper_fade_divider = 1.0 / reflection_vertical_fade.w;
        reflection_color *= saturate(reflection_vector_z * -upper_fade_divider + reflection_vertical_fade.z * upper_fade_divider);
    }

    reflection_color *= mask.g;
    // ApplyFog scales by ExposureScale; the emissive is put in before it by ExposedWhitePointOverExposureScale (set in
    // code: a white point of one), so it comes out as itself.
    let exposure_scale = wd_light.parameters.x;
    reflection_color = reflection_color * exposure_scale + wd.v[7].rgb;

    // No fog: the destination's factor is the mask's blue.
    let dest_mul_factor = mask.b;
    let ambient_occlusion_lum = dot(vec3f(0.2989, 0.5870, 0.1140), wd.v[6].rgb);
    let dest_mul = mix(ambient_occlusion_lum, 1.0, dest_mul_factor);

    // colour + destination * dest_mul as an alpha blend.
    let alpha = max(1.0 - dest_mul, 1.0 / 256.0);
    return wd_output(reflection_color / alpha, alpha);
}
