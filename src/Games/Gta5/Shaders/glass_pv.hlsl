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
// Put after Gta5/surface.hlsl, whose material and maps it reads.

struct GlassPvOutput {
    float4 position : SV_Position;
    // Relative to the scene's origin.
    float3 place : LOC0;
    // Turned to the camera.
    float3 normal : LOC1;
    float2 uv0 : LOC2;
    // The sun's diffuse (without the albedo) and its highlight, both before the shadow.
    float3 sun_diffuse : LOC3;
    float3 sun_specular : LOC4;
    // The ambient, without the albedo.
    float3 ambient : LOC5;
    // The share the fresnel reflects, the exponent, the adjusted alpha, the greater ambient scale.
    float4 values : LOC6;
    // What the fresnel leaves, the specular intensity, the fresnel, the vertex alpha.
    float4 light : LOC7;
    // In a world: the interior room it's in, and its level of detail fade.
    nointerpolation float4 room : LOC8;
    float2 lod_fade : LOC9;
};

// VSBreakableGlass_Low at a vertex relative to the scene's origin, in an interior room or not.
GlassPvOutput glass_pv_vertex(float3 place, float3 original_normal, float2 uv0, float4 colour0, float4 room)
{
    GlassPvOutput output = (GlassPvOutput)0;
    use_room(room);
    output.room = room;
    output.lod_fade = (float2)0.0;
    output.place = place;
    output.uv0 = uv0;
    float3 eye = scene.eye.xyz - scene.origin.xyz;
    float3 view = normalize(eye - place);
    float3 normal = original_normal;
    if (dot(normal, normal) < 1e-12) {
        normal = float3(0.0, 0.0, 1.0);
    }
    normal = normalize(normal);
    normal = (dot(normal, view) >= 0.0 ? normal : -normal);
    output.normal = normal;

    float alpha = colour0.a;
    float inside = (room.w > 0.5 ? 1.0 : 0.0);
    float bake = saturate(gta_artificial_down().w + inside);
    float natural = 1.0;
    float artificial = bake;
    if (uint(material.glass.x + 0.5) == 6u) {
        natural = colour0.r;
        artificial = bake * colour0.g;
    }
    natural *= room_scales().x;
    artificial *= room_scales().y;
    natural *= natural;
    artificial *= artificial;

    float spec = saturate(material.specular.z);
    float power = material.specular.y;
    float over = max(0.0, power - 500.0);
    float exponent = 3.0 * (power - over) + 558.0 * over;
    float fresnel_value = material.specular.x;

    float3 to_light = normalize(light.sun_direction.xyz);
    float c = dot(normal, to_light);
    float cosine = abs(c) + alpha * (saturate(c) - abs(c));
    float reflected = fresnel(fresnel_value, saturate(dot(normal, view)));
    float shown = max(alpha, reflected);
    float kept = 1.0 - spec * lerp(1.0, reflected, shown);
    float3 half_vector = normalize(view + to_light);
    float3 sun = light.sun_colour.rgb * gta_artificial_up().w;
    output.sun_diffuse = kept * cosine * sun;
    output.sun_specular = spec * cosine * (exponent + 2.0) / 8.0 * pow(saturate(dot(normal, half_vector) + 1e-8), exponent + 1e-8)
        * fresnel(fresnel_value, saturate(dot(half_vector, to_light))) * sun;
    output.ambient = kept * (timecycle_ambient(normal) * natural + gta_artificial_ambient(normal) * artificial);
    output.values = float4(1.0 - kept, exponent, shown, max(natural, artificial));
    output.light = float4(kept, spec, fresnel_value, alpha);
    return output;
}

GlassPvOutput vs_glasspv(SurfaceInput input)
{
    GlassPvOutput output = glass_pv_vertex(input.position, input.normal, input.uv0, input.colour0, (float4)0.0);
    output.position = mul(float4(input.position, 1.0), scene.view_projection);
    return output;
}

// PS_BreakableGlassLow.
float4 shade_glass_pv(GlassPvOutput input)
{
    float4 diffuse = diffuse_map.Sample(surface_sampler, input.uv0);
    use_room(input.room);
    float3 albedo = diffuse.rgb * diffuse.rgb;
    float alpha = diffuse.a * input.values.z;
    float3 normal = normalize(input.normal);
    float3 view = normalize(scene.eye.xyz - (input.place + scene.origin.xyz));
    float3 to_light = normalize(light.sun_direction.xyz);
    float shadow = sun_shadow(input.place, (dot(normal, to_light) >= 0.0 ? normal : -normal));
    float kept = input.light.x;
    float spec = input.light.y;
    float exponent = input.values.y;
    // Its local lights from the front, and from the back by how much of it shows; the diffuse by what the fresnel leaves
    // twice, the specular by the intensity twice, as the game's vertex program has them.
    float3 front = gta_local_lights_glass(albedo, kept * kept, spec * spec, exponent, input.light.z, normal, view, input.light.w);
    float3 back = gta_local_lights_glass(albedo, kept * kept, spec * spec, exponent, input.light.z, -normal, view, input.light.w);
    float3 lit = albedo * (input.sun_diffuse * shadow + input.ambient) + input.sun_specular * shadow + front + back * alpha;
    float3 reflection = gta_reflection(input.normal, view, exponent, input.values.x) * input.values.w;
    return float4(lit + reflection, saturate(alpha));
}

float4 fs_glasspv(GlassPvOutput input) : SV_Target0
{
    use_local_lights(input.position.xy, input.place);
    return shade_glass_pv(input);
}
