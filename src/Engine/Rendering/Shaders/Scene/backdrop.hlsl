// The 3D viewport's backdrop, drawn as one full-screen triangle behind everything: a sky from horizon to zenith,
// the void below the horizon, and an infinite grid on the ground plane with the X and Y axes along it.
// Scene and the colour helpers come from Scene/scene.hlsl; the frame is dithered as it goes to the window (Post/present.hlsl).

struct Backdrop {
    float4 position : SV_Position;
    float2 ndc : LOC0;
};

Backdrop vs_backdrop(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corners[3] = { float2(-1.0, -1.0), float2(3.0, -1.0), float2(-1.0, 3.0) };
    Backdrop output = (Backdrop)0;
    // Reversed Z: the backdrop sits at depth zero, behind everything.
    output.position = float4(corners[index], 0.0, 1.0);
    output.ndc = corners[index];
    return output;
}

// Coverage of the nearest line of a unit grid, about one pixel wide at any distance.
float grid_line(float2 coordinate, float2 derivative)
{
    float2 distance_to_line = abs(frac(coordinate - 0.5) - 0.5) / max(derivative, (float2)0.00001);
    return 1.0 - clamp(min(distance_to_line.x, distance_to_line.y), 0.0, 1.0);
}

// Coverage of the line where a coordinate is zero, a little wider than the grid's.
float axis_line(float value, float derivative)
{
    return 1.0 - clamp(abs(value) / max(derivative * 1.5, 0.00001), 0.0, 1.0);
}

float4 fs_backdrop(Backdrop input) : SV_Target0
{
    float aspect = scene.projection.x;
    float tan_half = scene.projection.y;
    float ground = scene.projection.z;
    float spacing = scene.projection.w;
    float3 ray = normalize(scene.forward.xyz + scene.right.xyz * input.ndc.x * aspect * tan_half + scene.up.xyz * input.ndc.y * tan_half);

    // The sky brightens towards the horizon; below it, the void. A thin blend keeps the horizon from aliasing.
    float3 sky = lerp(scene.horizon.rgb, scene.zenith.rgb, sqrt(clamp(ray.z, 0.0, 1.0)));
    float3 colour = lerp(scene.void_colour.rgb, sky, smoothstep(-0.004, 0.004, ray.z));

    // Where the ray meets the ground plane. Derivatives need uniform control flow, so this runs for every pixel
    // and only the result is masked.
    float toward = (abs(ray.z) < 1e-6 ? -1e-6 : ray.z);
    float distance = (ground - scene.eye.z) / toward;
    float3 pointPos = scene.eye.xyz + ray * distance;
    float2 cell = pointPos.xy / spacing;
    float minor = grid_line(cell, fwidth(cell));
    float major = grid_line(cell * 0.1, fwidth(cell * 0.1));
    float axis_x = axis_line(pointPos.y, fwidth(pointPos.y));
    float axis_y = axis_line(pointPos.x, fwidth(pointPos.x));
    if (distance > 0.0) {
        // Faded with distance, and at grazing angles, where lines would shimmer.
        float fade = exp(-distance / (spacing * 400.0)) * smoothstep(0.0, 0.08, abs(ray.z));
        colour = lerp(colour, scene.grid_minor.rgb, minor * scene.grid_minor.a * fade);
        colour = lerp(colour, scene.grid_major.rgb, major * scene.grid_major.a * fade);
        colour = lerp(colour, scene.axis_x.rgb, axis_x * scene.axis_x.a * fade);
        colour = lerp(colour, scene.axis_y.rgb, axis_y * scene.axis_y.a * fade);
    }

    return float4(colour, 1.0);
}
