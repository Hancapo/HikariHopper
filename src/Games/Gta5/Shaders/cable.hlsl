// GTA V's cables (the cable shader: power lines, telephone wires, tram wires), as VS_Cable and PS_Cable draw them
// (checked against Enhanced's). A cable is stored as a ribbon of no width: each point of its centre line twice, the
// normal along the wire, the first UV's x the radius signed by the side. The vertex shader pushes the two apart, square
// to the wire and the view, so it always faces the camera. Every wire is widened by up to half a unit (a unit is about
// a pixel), so one thinner than a unit is drawn half as wide again as it is, and faded by how thin it is: far wires fade
// out as they thin, as in the game, which has no minimum width. It is forward, blended over what is behind it: lit by
// the ambient alone, natural and artificial, with no sun, shadow or specular. The game sways it in the wind; this shows
// it at rest. The model viewer draws it with vs_cable and fs_cable; a world places it first (Gta5/world_cable.hlsl).
// Scene comes from Scene/scene.hlsl, the light from Scene/light.hlsl.

struct Cable {
    // shader_radiusScale, shader_fadeExponent, shader_cableEmissive, and the alpha test (the game's 0.1).
    float4 options;
    // shader_cableDiffuse and shader_cableDiffuse2: the colour, from the first to the second by the vertex alpha.
    float4 diffuse;
    float4 diffuse2;
    // shader_cableAmbient: the natural and the artificial ambient's scales.
    float4 ambient;
};

#ifdef HH_INDIRECT
ConstantBuffer<Cable> cableHeap[] : register(b0, space110);
#define cable cableHeap[materialBase + 1]
#else
ConstantBuffer<Cable> cable : register(b0, space2);
#endif

struct CableInput {
    float3 position : LOC0;
    // The wire's direction.
    float3 normal : LOC1;
    // The radius in metres, signed by the side; then how much the wire sways.
    float2 uv0 : LOC3;
    // The wind's phases in x and y, the colour's blend in alpha.
    float4 colour0 : LOC5;
};

struct CableOutput {
    float4 position : SV_Position;
    // The colour, and the alpha for how thin the wire is.
    float4 colour : LOC0;
    // Across the wire: 0 on one side, 1 on the other.
    float across : LOC1;
    // Square to the wire and the view, then square to that and the wire, away from the camera.
    float3 side : LOC2;
    float3 back : LOC3;
    // Across the wire in units, from minus to plus its half-width, and its half-width.
    float2 width : LOC4;
    // Where it is, relative to the scene's origin.
    float3 place : LOC5;
    // Its placement's room lighting (Gta5/lighting.hlsl's use_room) and level of detail fade (lod_fade_keeps): none in
    // the viewer.
    nointerpolation float4 room : LOC6;
    nointerpolation float2 lod_fade : LOC7;
};

// gCableParams[0].x, as the game sets it: the target's height over 2.25 tan(fov / 2), so a unit is about 1.1 pixels.
float cable_scale()
{
    return scene.viewport.y / (2.25 * scene.projection.y);
}

// A point of the wire, relative to the scene's origin, and the wire's direction there.
CableOutput cable_vertex(float3 p, float3 direction, float2 uv0, float4 colour0)
{
    CableOutput output = (CableOutput)0;
    float3 eye = scene.eye.xyz - scene.origin.xyz;
    float radius = cable.options.x * abs(uv0.x);
    float side_sign = (uv0.x > 0.0 ? 1.0 : -1.0);
    float depth = max(0.01, dot(p - eye, scene.forward.xyz));
    float k = cable_scale() / depth;
    float3 side = cross(eye - p, direction);
    side = (dot(side, side) > 1e-12 ? normalize(side) : float3(0.0, 0.0, 1.0));
    // The radius in units, widened by up to half a unit.
    float units = radius * k;
    float half_width = units + 0.5 * saturate(units);
    float3 place = p + side * side_sign * half_width / max(k, 1e-8);
    output.position = mul(float4(place, 1.0), scene.view_projection);
    // Thinner than a unit, as faint as it is thin, by shader_fadeExponent (the game raises the thinness squared to half
    // the exponent: gCableParams[0].z is a half).
    float alpha = pow(min(1.0, units), max(1e-8, cable.options.y));
    output.colour = float4(lerp(cable.diffuse.rgb, cable.diffuse2.rgb, colour0.a), alpha);
    output.across = (side_sign + 1.0) * 0.5;
    output.side = side;
    output.back = cross(side, direction);
    output.width = float2(side_sign * half_width, half_width);
    output.place = place;
    output.room = (float4)0.0;
    output.lod_fade = (float2)0.0;
    return output;
}

CableOutput vs_cable(CableInput input)
{
    // At rest the wind sways nothing.
    return cable_vertex(input.position, input.normal, input.uv0, input.colour0);
}

// The wire's colour and alpha; cut out under the alpha test.
float4 cable_colour(CableOutput input)
{
    // Its edges smoothed over their last unit, once the wire is wide enough for it.
    float edge = saturate(input.width.y - abs(input.width.x));
    float alpha = input.colour.a * lerp(1.0, edge, saturate(input.width.y * 2.0 / 3.0));
    if (alpha < cable.options.w) {
        discard;
    }
    // The normal turns from the back towards the side across the second half of the ribbon, as on a half cylinder.
    float t = saturate(2.0 * input.across - 1.0);
    float3 normal = float3(0.0, 0.0, 1.0);
    if (dot(input.side, input.side) * dot(input.back, input.back) > 1e-8) {
        normal = normalize(t * normalize(input.side) + sqrt(1.0 - t * t) * normalize(input.back));
    }
    // The natural ambient (with the directional ambient) and the artificial, each by the material's scale squared. Lit
    // as the game does: the ambient by the colour squared, the emissive by the colour.
    float2 scales = cable.ambient.xy * room_scales();
    float natural = scales.x * scales.x;
    float artificial = scales.y * scales.y;
    float3 d = input.colour.rgb;
    float3 ambient = timecycle_ambient(normal) * natural + gta_artificial_ambient(normal) * artificial;
    return float4((ambient * d + cable.options.z) * d, alpha);
}

float4 fs_cable(CableOutput input) : SV_Target0
{
    return cable_colour(input);
}
