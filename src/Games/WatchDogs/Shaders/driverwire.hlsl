// DriverWire builds a sagging cable from the model's template and WaveParams. Its coverage is
// the wire radius divided by the radius drawn. The template uses the local Y axis.
//
// Constants (wd.v): 0 DiffuseTiling1 and WireRadius, 1 DiffuseColor1, 2 Mesh_BoundingBoxMin, 3 Mesh_BoundingBoxMax (set in
// code: the model's box), 4 WaveParams (intensity, speed, noise intensity).
// Textures: t0 DiffuseTexture1.

// MainVS, from the template's vertex to the wire's.
WdVertex wd_vertex(WdVertex stored)
{
    WdVertex vertex = stored;
    float wire_radius = wd.v[0].z;
    float3 bounding_box_min = wd.v[2].xyz;
    float3 bounding_box_max = wd.v[3].xyz;

    // The world is the model's own space, which the viewer draws relative to the scene's origin.
    float3 origin = scene.origin.xyz;
    float3 camera_position = scene.eye.xyz;
    float3 position = stored.position + origin;
    // The NORMAL the shader reads is the mesh's colour attribute: x, y and z mapping 0 to 1 onto -1 to 1.
    float3 normal = stored.colour1.xyz * 2.0 - 1.0;

    float normalized_position_on_wire_length = stored.uv0.y;
    float weight = abs(normalized_position_on_wire_length * 2.0 - 1.0);

    // curve with a power
    weight = 1.0 - weight * weight;

    // GetInstanceScale(input).y: the model's, one.
    float wire_length = 1.0;
    position = float3(0.0, position.y * wire_length, 0.0);

    float3 normal_ws = normalize(normal);

    // ComputeImprovedPrecisionPositions: the world position, and the wire's centre on screen.
    float3 position_ws = position;
    float4 center_projected_position = mul(float4(position_ws - origin, 1.0), scene.view_projection);

    // pixelHeightAtUnitDistance could be pre-computed on CPU: the near plane's height over its distance, by one over the
    // target's height (the HDR target the drawables are drawn at).
    float pixel_height_at_unit_distance = 2.0 * scene.projection.y / scene.viewport.w;
    float pixel_radius = pixel_height_at_unit_distance * center_projected_position.w;
    float radius = max(wire_radius, pixel_radius);

    // apply gravity, to a maximum of the size (Z height) of the scaled bounding box of the mesh; this is needed to avoid moving beyond what the CPU culling sees
    position_ws.z -= weight * ((abs(bounding_box_min.z) * wire_length) - wire_radius);

    // apply time-based wave. this too is limited to the size (X width) of the scaled bounding box
    float wave_intensity = wd.v[4].x;
    float wave_speed = wd.v[4].y;
    float wave_noise_intensity = wd.v[4].z;
    float time = wd_light.parameters.w;
    float3 instance_position_frac = (float3)0.0 * wave_noise_intensity;
    float noise = wave_speed * (time + instance_position_frac.x + instance_position_frac.y + instance_position_frac.z);
    position_ws += float3(1.0, 0.0, 0.0) * sin(noise) * weight * wave_intensity * (wire_length * bounding_box_max.x - wire_radius);

    float3 wire_center_position = position_ws;
    position_ws += normal_ws * radius;

    // make the normal point towards the camera but keep it orthogonal to the wire direction. this reduces aliasing when wires are thin on screen
    float3 vertex_to_camera = normalize(camera_position - wire_center_position);
    float3 wire_direction = float3(0.0, 1.0, 0.0);
    float3 temp = normalize(cross(vertex_to_camera, wire_direction));

    vertex.position = position_ws - origin;
    vertex.normal = normalize(cross(wire_direction, temp));
    // output.opacity, to the pixel stage in the colour's alpha (the colour attribute held the normal).
    vertex.colour1 = float4(1.0, 1.0, 1.0, wire_radius / radius);
    return vertex;
}

float4 wd_shade(WdVaryings input, bool front)
{
    // The first UV set by DiffuseTiling1, as the vertex shader passes it.
    float2 uv = input.uvs.xy * wd.v[0].xy;
    float4 diffuse_texture = wd_t0.Sample(wd_sampler, uv);

    float3 albedo = diffuse_texture.rgb * wd.v[1].rgb;

    float3 normal_ws = normalize(input.normal);

    // ProcessLighting: the sun, from the back colour (none) towards the front by the shadow, by facing; no specular
    // (specularIntensity nought) and no translucency.
    float3 to_light = normalize(light.sun_direction.xyz);
    float3 diffuse_sum = (float3)0.0;
    float shadow = wd_sun_shadow(input.relative, normal_ws);
    float3 back_colour = (float3)0.0;
    float3 light_colour = lerp(back_colour, wd_light.sun_front.rgb, shadow);
    float intensity = dot(normal_ws, to_light);
    diffuse_sum += lerp(back_colour, light_colour, wd_clamp_facing(intensity, false, false, false));

    // ambient, by an occlusion of one
    diffuse_sum += wd_ambient(normal_ws, wd_to_camera(input.relative), input.relative) * 1.0;

    float3 output_color = albedo * diffuse_sum;

    // ApplyFog: no fog here, but its ExposureScale.
    output_color *= wd_light.parameters.x;

    // output.opacity: WireRadius over the radius drawn.
    return wd_output(output_color, input.colour.a);
}
