// Watch Dogs' DriverWire: meta\mesh_driverwire.fx's colour pass (AMBIENT, SUN, SAMPLE_SHADOW), a cable, ported
// line for line. Its vertex stage (MainVS) builds the wire from its template, a tube along the model's y axis whose
// normals the mesh stores in its colour attribute (the shader declares NORMAL, the mesh's format COLOR: four bytes, x, y,
// z then a spare): flattened onto its axis, pushed out by WireRadius or a pixel, whichever is wider, sagged by gravity
// to the template's depth below its axis, swayed by WaveParams at Time, its normal turned to the camera. The pixel stage
// lights its albedo by the sun and the sky's ambient (ProcessLighting and ProcessAmbient of lighting.inc.fx, specular
// intensity nought; the reflection is commented out in the game) and blends it by how much of the pixel the wire covers,
// WireRadius over the radius drawn (its technique: SrcAlpha, InvSrcAlpha). The model stands at its own origin, unscaled
// and unrotated (its world matrix the identity): the wire's length is its template's, its axis the model's y. Time is set
// in code: nought, so it hangs at rest. Left out: the scene's fog (ApplyFog keeps only its ExposureScale), the light
// probes (the sky's ambient stands in) and the extra lights' additive passes. Put after common.wgsl.
//
// Constants (wd.v): 0 DiffuseTiling1 and WireRadius, 1 DiffuseColor1, 2 Mesh_BoundingBoxMin, 3 Mesh_BoundingBoxMax (set in
// code: the model's box), 4 WaveParams (intensity, speed, noise intensity).
// Textures: t0 DiffuseTexture1.

// MainVS, from the template's vertex to the wire's.
fn wd_vertex(stored: WdVertex) -> WdVertex {
    var vertex = stored;
    let wire_radius = wd.v[0].z;
    let bounding_box_min = wd.v[2].xyz;
    let bounding_box_max = wd.v[3].xyz;

    // The world is the model's own space, which the viewer draws relative to the scene's origin.
    let origin = scene.origin.xyz;
    let camera_position = scene.eye.xyz;
    var position = stored.position + origin;
    // The NORMAL the shader reads is the mesh's colour attribute: x, y and z mapping 0 to 1 onto -1 to 1.
    let normal = stored.colour1.xyz * 2.0 - 1.0;

    let normalized_position_on_wire_length = stored.uv0.y;
    var weight = abs(normalized_position_on_wire_length * 2.0 - 1.0);

    // curve with a power
    weight = 1.0 - weight * weight;

    // GetInstanceScale(input).y: the model's, one.
    let wire_length = 1.0;
    position = vec3f(0.0, position.y * wire_length, 0.0);

    let normal_ws = normalize(normal);

    // ComputeImprovedPrecisionPositions: the world position, and the wire's centre on screen.
    var position_ws = position;
    let center_projected_position = scene.view_projection * vec4f(position_ws - origin, 1.0);

    // pixelHeightAtUnitDistance could be pre-computed on CPU: the near plane's height over its distance, by one over the
    // target's height (the HDR target the drawables are drawn at).
    let pixel_height_at_unit_distance = 2.0 * scene.projection.y / scene.viewport.w;
    let pixel_radius = pixel_height_at_unit_distance * center_projected_position.w;
    let radius = max(wire_radius, pixel_radius);

    // apply gravity, to a maximum of the size (Z height) of the scaled bounding box of the mesh; this is needed to avoid moving beyond what the CPU culling sees
    position_ws.z -= weight * ((abs(bounding_box_min.z) * wire_length) - wire_radius);

    // apply time-based wave. this too is limited to the size (X width) of the scaled bounding box
    let wave_intensity = wd.v[4].x;
    let wave_speed = wd.v[4].y;
    let wave_noise_intensity = wd.v[4].z;
    // Time, set in code: nought. The world matrix's translation: the model's origin.
    let time = 0.0;
    let instance_position_frac = vec3f(0.0) * wave_noise_intensity;
    let noise = wave_speed * (time + instance_position_frac.x + instance_position_frac.y + instance_position_frac.z);
    position_ws += vec3f(1.0, 0.0, 0.0) * sin(noise) * weight * wave_intensity * (wire_length * bounding_box_max.x - wire_radius);

    let wire_center_position = position_ws;
    position_ws += normal_ws * radius;

    // make the normal point towards the camera but keep it orthogonal to the wire direction. this reduces aliasing when wires are thin on screen
    let vertex_to_camera = normalize(camera_position - wire_center_position);
    let wire_direction = vec3f(0.0, 1.0, 0.0);
    let temp = normalize(cross(vertex_to_camera, wire_direction));

    vertex.position = position_ws - origin;
    vertex.normal = normalize(cross(wire_direction, temp));
    // output.opacity, to the pixel stage in the colour's alpha (the colour attribute held the normal).
    vertex.colour1 = vec4f(1.0, 1.0, 1.0, wire_radius / radius);
    return vertex;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    // The first UV set by DiffuseTiling1, as the vertex shader passes it.
    let uv = input.uvs.xy * wd.v[0].xy;
    let diffuse_texture = textureSample(wd_t0, wd_sampler, uv);

    let albedo = diffuse_texture.rgb * wd.v[1].rgb;

    let normal_ws = normalize(input.normal);

    // ProcessLighting: the sun, from the back colour (none) towards the front by the shadow, by facing; no specular
    // (specularIntensity nought) and no translucency.
    let to_light = normalize(light.sun_direction.xyz);
    var diffuse_sum = vec3f(0.0);
    let shadow = wd_sun_shadow(input.relative, normal_ws);
    let back_colour = vec3f(0.0);
    let light_colour = mix(back_colour, wd_light.sun_front.rgb, shadow);
    let intensity = dot(normal_ws, to_light);
    diffuse_sum += mix(back_colour, light_colour, wd_clamp_facing(intensity, false, false, false));

    // ambient, by an occlusion of one
    diffuse_sum += wd_ambient_sky_light(normal_ws, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb) * 1.0;

    var output_color = albedo * diffuse_sum;

    // ApplyFog: no fog here, but its ExposureScale.
    output_color *= wd_light.parameters.x;

    // output.opacity: WireRadius over the radius drawn.
    return wd_output(output_color, input.colour.a);
}
