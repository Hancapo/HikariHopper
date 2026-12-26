// GTA V's vertex-lit map glass, glass_pv and glass_pv_env, as VSBreakableGlass_Low and PS_BreakableGlassLow draw it
// (checked against Enhanced's): lit as the breakable glass is (glass lighting, the alpha's fresnel adjust, the reflection
// map), but with the sun and the ambient worked out at each vertex, and no normal or specular map.
//   - Vertex: the normal turned to the camera; the vertex alpha; the ambient scales (glass_pv: the vertex red, and the
//     vertex green by light_ambient_bake_ramp, raised to whole inside an interior; glass_pv_env: one, and the bake ramp
//     alone), squared; the specular from the constants; the sun (what the alpha pass keeps of it) on the glass lit from
//     either side by how clear it is, and the highlight; the ambient by what the fresnel leaves.
//   - Pixel: the diffuse map squared into linear, its alpha by the vertex's adjusted alpha; the sun by its shadow; the
//     reflection map by the share the fresnel takes, by the greater ambient scale.
//   - Not as the game: its local lights are lit per pixel (the game lights them per vertex, from the front and the back:
//     here also both, the back by the alpha); the same on a flat pane but for where the falloff and highlight fall.
// Put after Gta5/surface.wgsl, whose material and maps it reads.

struct GlassPvOutput {
    @builtin(position) position: vec4f,
    // Relative to the scene's origin.
    @location(0) place: vec3f,
    // Turned to the camera.
    @location(1) normal: vec3f,
    @location(2) uv0: vec2f,
    // The sun's diffuse (without the albedo) and its highlight, both before the shadow.
    @location(3) sun_diffuse: vec3f,
    @location(4) sun_specular: vec3f,
    // The ambient, without the albedo.
    @location(5) ambient: vec3f,
    // The share the fresnel reflects, the exponent, the adjusted alpha, the greater ambient scale.
    @location(6) values: vec4f,
    // What the fresnel leaves, the specular intensity, the fresnel, the vertex alpha.
    @location(7) light: vec4f,
    // In a world: the interior room it's in, and its level of detail fade.
    @location(8) @interpolate(flat) room: vec4f,
    @location(9) lod_fade: vec2f,
};

// VSBreakableGlass_Low at a vertex relative to the scene's origin, in an interior room or not.
fn glass_pv_vertex(place: vec3f, original_normal: vec3f, uv0: vec2f, colour0: vec4f, room: vec4f) -> GlassPvOutput {
    var output: GlassPvOutput;
    use_room(room);
    output.room = room;
    output.lod_fade = vec2f(0.0);
    output.place = place;
    output.uv0 = uv0;
    let eye = scene.eye.xyz - scene.origin.xyz;
    let view = normalize(eye - place);
    var normal = original_normal;
    if (dot(normal, normal) < 1e-12) {
        normal = vec3f(0.0, 0.0, 1.0);
    }
    normal = normalize(normal);
    normal = select(-normal, normal, dot(normal, view) >= 0.0);
    output.normal = normal;

    let alpha = colour0.a;
    let inside = select(0.0, 1.0, room.w > 0.5);
    let bake = saturate(gta_artificial_down().w + inside);
    var natural = 1.0;
    var artificial = bake;
    if (u32(material.glass.x + 0.5) == 6u) {
        natural = colour0.r;
        artificial = bake * colour0.g;
    }
    natural *= room_scales().x;
    artificial *= room_scales().y;
    natural *= natural;
    artificial *= artificial;

    let spec = saturate(material.specular.z);
    let power = material.specular.y;
    let over = max(0.0, power - 500.0);
    let exponent = 3.0 * (power - over) + 558.0 * over;
    let fresnel_value = material.specular.x;

    let to_light = normalize(light.sun_direction.xyz);
    let c = dot(normal, to_light);
    let cosine = abs(c) + alpha * (saturate(c) - abs(c));
    let reflected = fresnel(fresnel_value, saturate(dot(normal, view)));
    let shown = max(alpha, reflected);
    let kept = 1.0 - spec * mix(1.0, reflected, shown);
    let half_vector = normalize(view + to_light);
    let sun = light.sun_colour.rgb * gta_artificial_up().w;
    output.sun_diffuse = kept * cosine * sun;
    output.sun_specular = spec * cosine * (exponent + 2.0) / 8.0 * pow(saturate(dot(normal, half_vector) + 1e-8), exponent + 1e-8)
        * fresnel(fresnel_value, saturate(dot(half_vector, to_light))) * sun;
    output.ambient = kept * (timecycle_ambient(normal) * natural + gta_artificial_ambient(normal) * artificial);
    output.values = vec4f(1.0 - kept, exponent, shown, max(natural, artificial));
    output.light = vec4f(kept, spec, fresnel_value, alpha);
    return output;
}

@vertex
fn vs_glasspv(input: SurfaceInput) -> GlassPvOutput {
    var output = glass_pv_vertex(input.position, input.normal, input.uv0, input.colour0, vec4f(0.0));
    output.position = scene.view_projection * vec4f(input.position, 1.0);
    return output;
}

// PS_BreakableGlassLow.
fn shade_glass_pv(input: GlassPvOutput) -> vec4f {
    let diffuse = textureSample(diffuse_map, surface_sampler, input.uv0);
    use_room(input.room);
    let albedo = diffuse.rgb * diffuse.rgb;
    let alpha = diffuse.a * input.values.z;
    let normal = normalize(input.normal);
    let view = normalize(scene.eye.xyz - (input.place + scene.origin.xyz));
    let to_light = normalize(light.sun_direction.xyz);
    let shadow = sun_shadow(input.place, select(-normal, normal, dot(normal, to_light) >= 0.0));
    let kept = input.light.x;
    let spec = input.light.y;
    let exponent = input.values.y;
    // Its local lights from the front, and from the back by how much of it shows; the diffuse by what the fresnel leaves
    // twice, the specular by the intensity twice, as the game's vertex program has them.
    let front = gta_local_lights_glass(albedo, kept * kept, spec * spec, exponent, input.light.z, normal, view, input.light.w);
    let back = gta_local_lights_glass(albedo, kept * kept, spec * spec, exponent, input.light.z, -normal, view, input.light.w);
    let lit = albedo * (input.sun_diffuse * shadow + input.ambient) + input.sun_specular * shadow + front + back * alpha;
    let reflection = gta_reflection(input.normal, view, exponent, input.values.x) * input.values.w;
    return vec4f(lit + reflection, saturate(alpha));
}

@fragment
fn fs_glasspv(input: GlassPvOutput) -> @location(0) vec4f {
    use_local_lights(input.position.xy, input.place);
    return shade_glass_pv(input);
}
