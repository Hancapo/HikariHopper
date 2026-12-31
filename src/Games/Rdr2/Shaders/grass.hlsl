// Red Dead Redemption 2's grass (grass_batch and its kin), as the game's programs draw it: plants' cards, seen from both sides.
//   - Wind (the vertex programs'): the wind at the plant, swinging across it on the vertex's own beat, wider and quicker as it
//     blows harder between gWindMinMaxThreshholds, then by gWindBendScaleVar as far up the plant as the vertex is, or as its
//     colour's red lets it. The plant's upright bends to it, so a blade keeps its length.
//   - Normal: the vertex's, turned up by useGlobalUpNormal, bumped; the backs aren't flipped, so a field is lit as the ground it
//     grows on. A slow noise over the field turns it and its roughness a little.
//   - Colour: the diffuse map, by the plant's colour squared as far as the second colour's red goes; or, by gTintensity, that
//     colour alone in the map's own light and dark, where the material map's blue says.
//   - Material map: its red how little light comes through a blade, its green how rough it is, its blue its occlusion.
//   - Cut out at an even width however far it is: by how fast the alpha changes across the pixels, dithered over the frames.
// Put after Rdr2/material.hlsl, whose material and light it uses, and World/wind.hlsl.

// What a grass material keeps where water has its own: gGrassMicroMovementSpeed and gGrassMicroMovementScale; the wind it moves
// from and moves most in, how far it bends, and useGlobalUpNormal; how uneven its roughness is.
#define grass_beat material.water_colour
#define grass_bend material.water_settings
#define grass_uneven material.water_detail.x

// The open plains' wind against the breeze flags hang in, and the most a plant bends to it: the tall ones would lie down.
static const float GRASS_WIND = 3.5;
static const float GRASS_BEND = 0.14;

// A vertex of a plant, placed: position is from the plant's root in the world, x and up its axes, height how far up it is.
float3 grass_blown(float3 position, float3 x, float3 up, float height, float4 colour, float3 root)
{
    float3 general = float3(scene.wind.xy, 0.0) * GRASS_WIND;
    float3 wind = float3(wind_at(root.xy), 0.0) * GRASS_WIND;
    float range = grass_bend.y - grass_bend.x;
    float blows = (abs(range) < 1e-3 ? 0.0 : saturate((length(wind) - grass_bend.x) / range));
    float wide = 0.5 * lerp(grass_beat.z, grass_beat.w, blows);
    float2 scatter = frac(root.xy * 0.1) + frac(root.xy * 10.0);
    float turn = 2.0 * PI * (colour.g + scatter.x + scatter.y);
    float seconds = 2.0 * PI * wind_seconds();
    float swing = lerp(sin(seconds * grass_beat.x + turn), sin(seconds * grass_beat.y + turn), blows) * wide;
    wind += x * swing * dot(x, wind);
    wind = lerp(wind, general, 0.75 * abs(sin(seconds * 0.5 + turn)));
    float3 bend = wind * (0.25 * grass_bend.z * min(saturate(2.0 * height), colour.r));
    float3 aside = bend - up * dot(up, bend);
    aside *= min(1.0, GRASS_BEND / max(length(aside), 1e-6));
    float amount = min(pow(max(length(aside), 1e-6), 0.2), 0.8);
    float3 leant = normalize(lerp(up, aside, amount));
    float along = dot(position, up);
    return position + (leant - up) * max(along, 0.0);
}

// A smooth noise over the ground, from nought to one.
float grass_noise(float2 place)
{
    float2 cell = floor(place);
    float2 f = place - cell;
    f = f * f * (3.0 - 2.0 * f);
    float4 corners = float4(cell, cell + 1.0) % 289.0;
    float4 values = frac(sin(corners.xzxz * 12.9898 + corners.yyww * 78.233) * 43758.5453);
    return lerp(lerp(values.x, values.y, f.x), lerp(values.z, values.w, f.x), f.y);
}

// Its light: the leaves' (Rdr2/material.hlsl's shade_material), for what grass has of it.
float4 shade_grass(MaterialVertexOutput input, float tint_weight)
{
    float4 texel = sample_rage(base_texture, material_sampler, input.uv);
    float3 packed = ((material.flags.y >> 1u) != 0u ? sample_rage(material0_texture, material_sampler, input.uv).rgb : float3(0.6, 0.7, 1.0));
    // As much of the pixel as the blade covers.
    float edge = max(abs(ddx(texel.a)) + abs(ddy(texel.a)), 1e-4);
    float level = max(base_texture.CalculateLevelOfDetailUnclamped(material_sampler, input.uv), 0.0);
    // The alpha of the smaller mips blurs away: a thin blade would go before its plant does.
    float coverage = saturate((texel.a * (1.0 + 0.25 * level) - material.emission_alpha_layers.y) / edge + 0.5);
    if (scene.eye.w > 0.0 && sub_sampled_view) {
        if (rdr2_dither_drops(input.position.xy, input.uv.x, coverage, (uint)scene.eye.w)) {
            discard;
        }
    } else if (coverage < 0.5) {
        discard;
    }

    float3 colour = input.grass_colour_ao.rgb * input.grass_colour_ao.rgb;
    float3 tint = lerp((float3)1.0, colour, tint_weight);
    float occlusion = packed.b;
    float3 base = texel.rgb * tint;
    if (material.grass_settings.x > 0.0) {
        float shade = saturate(16.0 * material.grass_settings.x * dot(texel.rgb, float3(0.3, 0.59, 0.11)));
        base = lerp(texel.rgb, shade * tint, packed.b);
        occlusion = 1.0;
    }

    float3 n = normalize(input.normal);
    if ((material.flags.x & 1u) != 0u) {
        float3 bump = decoded_normal(sample_rage(normal_texture, material_sampler, input.uv).xyz, material.layer_normal_scale.x, 0u);
        n = normalize(bump.x * input.tangent + bump.y * input.bitangent + bump.z * n);
    }
    float2 place = input.world_position.xy + scene.origin.xy;
    float2 uneven = float2(grass_noise(place * 0.45), grass_noise(place * 0.45 + 37.0)) + 0.5 * float2(grass_noise(place * 1.7), grass_noise(place * 1.7 + 71.0)) - 0.75;
    n = normalize(n + float3(uneven * 0.35, 0.0));
    float roughness = clamp(packed.g + uneven.x * 0.3 * grass_uneven, 0.45, 1.0);
    float translucency = saturate(1.0 - packed.r);

    float3 v = normalize(rdr2_eye() - input.world_position);
    float3 l = light.sun_direction.xyz;
    float3 h = normalize(v + l);
    float ndotl = saturate(dot(n, l));
    // A blade seen from behind is lit by the same normal, but shows no highlight.
    float ndotv = max(abs(dot(n, v)), 0.15);
    const float3 f0 = (float3)0.04;
    float shadow = sun_shadow(input.world_position, n) * rdr2_cloud_light(input.world_position);
    float3 sun = rdr2_sun();
    float ambient_visibility = occlusion;
    float3 lit = (float3)0.0;
    float open_reflection = 1.0;
    float3 ambient = (float3)0.0;
    if (rdr2_ambient_mapped()) {
        ambient_visibility *= ambient_visibility;
        float open = rdr2_place_openness(input.world_position + scene.origin.xyz, n, false);
        ambient = rdr2_ambient_light(input.world_position, n, open) * ambient_visibility;
        open *= ambient_visibility;
        sun = rdr2_open_sun(open);
        open_reflection = rdr2_open_reflection(open, length(input.world_position - rdr2_eye()));
        lit = base * ambient;
        occludable(lit, 1.0, n, base);
    } else {
        float3 irradiance = sky_irradiance(n);
        lit = base * irradiance * ambient_visibility;
        occludable(base * irradiance, ambient_visibility, n, base);
    }
    // What the sky leaves on a blade.
    float2 split = environment_brdf(ndotv, roughness);
    float3 reflected = reflect(-v, (dot(n, v) < 0.0 ? -n : n));
    float3 sky = (rdr2_ambient_mapped() ? rdr2_sky(reflected, roughness) : sky_irradiance(reflected));
    // The sky, not the ground, and less of it the lower: the field round it stands in the way.
    float horizon = saturate(reflected.z);
    float3 reflection = sky * horizon * (f0 * split.x + split.y) * open_reflection * ambient_visibility;
    if (rdr2_ambient_mapped()) {
        reflection *= ambient_maps.world.w * rdr2_reflection_kept(reflection, ambient, ndotv, roughness);
    }
    lit += reflection;
    float3 specular = distribution_ggx(n, h, roughness) * visibility_smith_schlick(ndotv, max(ndotl, 0.0001), roughness)
        * fresnel_schlick(saturate(dot(h, v)), f0) * saturate(3.0 * dot(n, v));
    float3 diffuse = base * diffuse_burley(ndotv, ndotl, saturate(dot(l, h)), roughness);
    lit += (diffuse + specular) * sun * (ndotl * shadow);
    lit += base * leaf_translucency(translucency, dot(n, l), -dot(v, l)) / PI * sun * shadow;
    lit += local_irradiance(input.position.xy, input.relative_position, n, v, base, f0, roughness, 0.0, 1.0, 1.0);
    return float4(apply_aerial_perspective(lit, input.world_position, input.position.xy), 1.0);
}

// In the model viewer: one plant, in a breeze, in the colour most of the fields give theirs.
MaterialVertexOutput grass_vertex(Rdr2Vertex vertex)
{
    MaterialVertexInput input = rdr2_input(vertex);
    float3 up = float3(0.0, 0.0, 1.0);
    float3 root = float3(scene.origin.xy, 0.0);
    float3 from_root = input.position + scene.origin.xyz - root;
    input.position = grass_blown(from_root, float3(1.0, 0.0, 0.0), up, from_root.z, input.colour, root) + root - scene.origin.xyz;
    input.normal = normalize(lerp(input.normal, up, grass_bend.w));
    MaterialVertexOutput output = material_vertex_geometry(input);
    output.relative_position = input.position;
    output.grass_colour_ao = float4(0.48, 0.5, 0.26, 1.0);
    // How far the plant's colour goes.
    output.layers.x = input.layers.x;
    return output;
}

MaterialVertexOutput vs_rdr2_grass(Rdr2Vertex vertex)
{
    MaterialVertexOutput output = grass_vertex(vertex);
    output.position = mul(float4(output.relative_position, 1.0), scene.view_projection);
    return output;
}

float4 fs_rdr2_grass(MaterialVertexOutput input) : SV_Target0
{
    use_local_lights(input.position.xy, input.relative_position);
    sub_sampled_view = true;
    return shade_grass(input, input.layers.x);
}
