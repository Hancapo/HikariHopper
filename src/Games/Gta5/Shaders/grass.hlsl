// GTA V's grass (grass_batch), checked against Enhanced's programs: plants' cards, drawn from both sides and lit as leaves are.
//   - Movement: each vertex sways on its own beat (its colour's green), across the ground by its red and up by one less its
//     blue, as far and as fast as uMovementParams says. The wind leans the plant over by the game's response to its speed.
//     The game's batches keep to swaying; here they lean in the weather's gusts too, as its other plants do.
//   - Colour: the diffuse map, by the plant's colour as far as the vertex's second colour's red goes; cut out at gAlphaTest.
//   - Light: the foliage's (Gta5/surface.hlsl's tree_foliage_light): the vertex normal turned to the sun, whichever side is
//     seen, with light through the blades by ShadowFalloff; no specular; the plant's occlusion as its natural ambient.
// Put after Gta5/surface.hlsl, whose material it reads, and World/wind.hlsl.

// uMovementParams: how far across the ground and up, and how often a second.
#define grass_movement material.tree_size

// The way a plant's upright goes in the wind: the game's lean, three quarters at most, from a wind of 1.5 metres a second.
// The wind over the ground is less than half the weather's own.
float2 grass_lean(float2 wind)
{
    float speed = length(wind);
    if (speed < 1e-3) {
        return (float2)0.0;
    }
    return wind / speed * (saturate((speed * 2.5 - 1.5) / 20.5) * 0.75);
}

// How far a vertex sways from its place, before its plant's scale and turn.
float3 grass_sway(float4 colour, float2 place, float gust)
{
    // Neighbours are a little behind one another, so it passes along the field.
    float turn = 6.2831853 * colour.g + dot(place, float2(0.9, 0.7));
    float3 beat = sin(6.2831853 * wind_seconds() * grass_movement.zzw + turn);
    return beat * float3(colour.rr * grass_movement.x, (1.0 - colour.b) * grass_movement.y) * gust;
}

struct GrassOutput {
    float4 position : SV_Position;
    // Relative to the scene's origin.
    float3 place : LOC0;
    float3 normal : LOC1;
    float2 uv : LOC2;
    // The plant's colour, as far as the vertex takes it; how much of the plant is left.
    float4 tint : LOC3;
    float ambient : LOC4;
    float hemisphere : LOC5;
};

// The plant's colour as a vertex takes it.
float3 grass_tint(float3 colour, float4 colour1)
{
    return lerp((float3)1.0, colour, colour1.r);
}

float4 shade_grass(GrassOutput input)
{
    float4 diffuse = diffuse_map.Sample(surface_sampler, input.uv);
    // The alpha of the smaller mips blurs away: a thin blade would go before its plant does.
    float level = max(diffuse_map.CalculateLevelOfDetailUnclamped(surface_sampler, input.uv), 0.0);
    if (diffuse.a * (1.0 + 0.25 * level) * input.tint.a <= material.extra.x) {
        discard;
    }
    float3 view = normalize(scene.eye.xyz - (input.place + scene.origin.xyz));
    float ambient = clamp(occluded(input.ambient, gta_occlusion().x), 0.0, 2.0);
    return float4(tree_foliage_light(input.place, diffuse.rgb * input.tint.rgb, normalize(input.normal), view, 0.0, 0.0, material.specular.x,
        ambient * ambient, 0.0, material.tree_shade.z * (1.0 - 2.0 / 255.0)), 1.0);
}

// In the model viewer: one plant, uncoloured, in a breeze.
GrassOutput grass_vertex(SurfaceInput input)
{
    float2 place = input.position.xy + scene.origin.xy;
    float2 wind = wind_at(place);
    GrassOutput output = (GrassOutput)0;
    output.place = input.position + grass_sway(input.colour0, place, gust_at(place));
    float height = max(output.place.z + scene.origin.z, 0.0);
    output.place += (normalize(float3(grass_lean(wind), 1.0)) - float3(0.0, 0.0, 1.0)) * height;
    output.normal = normalize(input.normal);
    output.uv = input.uv0;
    output.tint = (float4)1.0;
    output.ambient = 1.0;
    output.hemisphere = 1.0;
    return output;
}

GrassOutput vs_grass(SurfaceInput input)
{
    GrassOutput output = grass_vertex(input);
    output.position = mul(float4(output.place, 1.0), scene.view_projection);
    return output;
}

// Into the reflection map, as Gta5/surface.hlsl's vs_surface_paraboloid.
GrassOutput vs_grass_paraboloid(SurfaceInput input)
{
    GrassOutput output = grass_vertex(input);
    float3 offset = output.place - reflection_view.eye.xyz;
    float distance = max(length(offset), 1e-5);
    float3 d = offset / distance;
    float side = reflection_view.side.x;
    float z = d.z * side;
    float2 p = d.xy / max(1.0 + z, 1e-3);
    output.position = float4(p.x * side, p.y, saturate(distance / reflection_view.eye.w), 1.0);
    output.hemisphere = z;
    return output;
}

// The sub-sampled alpha is written as none, over what was behind.
SurfaceTargets fs_grass(GrassOutput input)
{
    use_local_lights(input.position.xy, input.place);
    float4 colour = shade_grass(input);
    return MakeSurfaceTargets(colour, 0.0, occludable_ambient, occludable_normal);
}

float4 fs_grass_reflected(GrassOutput input) : SV_Target0
{
    float4 colour = shade_grass(input);
    if (input.hemisphere < 0.0) {
        discard;
    }
    return colour;
}
