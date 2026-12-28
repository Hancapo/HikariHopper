// The dial under what the wheel turns in the world (ViewportRenderer.TurnDial.cs): a protractor lying on the surface,
// with a tick at each step, how far it has turned filled in, an arrow the way it faces, and the angle beside that.
// Its shapes are worked out at each pixel, as far from it as they are on screen, so that its lines are as wide near as far
// and their edges are smooth: it goes over the frame once that is anti-aliased.
// Scene and the colour helpers come from Scene/scene.hlsl.

struct TurnDial {
    // Its middle, from the scene's origin, and its ring's radius.
    float4 centre;
    // Where it turns from, a unit long, and how much of the world a pixel is there.
    float4 from;
    // A quarter turn on from that, and how far it has turned, in radians.
    float4 across;
    // Between its ticks, in radians; how much of it shows, and of its arrow; and how far out it's drawn.
    float4 look;
    // Where its label goes, in pixels, and its size.
    float4 label;
};
ConstantBuffer<TurnDial> dial : register(b0, space2);
// In sRGB, a pixel for each of the view's.
Texture2D<float4> dial_label : register(t1, space2);

// The app's accent (Theme.Accent, #5E8BD0), in sRGB.
static const float3 ACCENT = float3(0.369, 0.545, 0.816);
static const float TURN = 6.28318531;
static const float2 CORNERS[6] = { float2(0, 0), float2(1, 0), float2(0, 1), float2(0, 1), float2(1, 0), float2(1, 1) };

struct DialOutput {
    float4 position : SV_Position;
    float2 at : LOC0;
};

DialOutput vs_dial(uint index : SV_VertexID)
{
    DialOutput output;
    output.at = (CORNERS[index + firstVertex] * 2.0 - 1.0) * dial.look.w;
    float3 at = dial.centre.xyz + dial.from.xyz * output.at.x + dial.across.xyz * output.at.y;
    output.position = mul(float4(at, 1.0), scene.view_projection);
    return output;
}

float2 direction(float angle)
{
    float s, c;
    sincos(angle, s, c);
    return float2(c, s);
}

// How much of a pixel something covers, this far inside its edge.
float covers(float inside)
{
    return saturate(inside + 0.5);
}

float4 over(float4 below, float3 colour, float alpha)
{
    return float4(srgb_to_linear(colour) * alpha, alpha) + below * (1.0 - alpha);
}

float4 fs_dial(DialOutput input) : SV_Target0
{
    float2 at = input.at;
    float2 right = ddx(at), down = ddy(at);
    // How many pixels this far along a direction is.
    #define PIXELS(distance, along) ((distance) / max(length(float2(dot(right, along), dot(down, along))), 1e-9))
    float radius = dial.centre.w, pixel = dial.from.w, turned = dial.across.w, tick_step = dial.look.x;
    float far = length(at);
    float2 out_ = at / max(far, 1e-6);
    float outside = PIXELS(far - radius, out_);
    float angle = atan2(at.y, at.x);

    // The lines of it: white over a dark edge, to show on any ground.
    float white = 0.0, edge = 0.0;
    float ring = 0.9 - abs(outside);
    white = max(white, covers(ring));
    edge = max(edge, covers(ring + 1.5));

    // The ticks, from where it turns from: longer at each eighth of a turn, and by the arrow.
    float tick = round(angle / tick_step) * tick_step;
    float2 along = direction(tick);
    float eighth = abs(frac(tick / (TURN / 8.0) + 0.5) - 0.5) < 0.01 ? 1.0 : 0.0;
    float away = abs(frac((tick - turned) / TURN + 0.5) - 0.5) * TURN;
    float close = saturate(1.0 - away / 0.8);
    float reach = radius + (lerp(7.0, 13.0, eighth) + close * 8.0) * pixel;
    float tick_line = min(lerp(0.7, 1.1, eighth) - abs(PIXELS(dot(at, float2(-along.y, along.x)), float2(-along.y, along.x))),
        min(PIXELS(reach - dot(at, along), along), PIXELS(dot(at, along) - radius, along)));
    white = max(white, covers(tick_line));
    edge = max(edge, covers(tick_line + 1.5));

    // How far it has turned.
    float2 now = direction(turned);
    float2 side = float2(-now.y, now.x);
    float since = turned < 0.0 ? -angle : angle;
    since += since < 0.0 ? TURN : 0.0;
    float filled = (since <= abs(turned) ? 1.0 : 0.0) * covers(-outside);
    float moved = saturate(abs(turned) * 1000.0);
    float start = min(0.7 - abs(PIXELS(at.y, float2(0, 1))), min(PIXELS(at.x, float2(1, 0)), -outside));
    float end = min(1.3 - abs(PIXELS(dot(at, side), side)), min(PIXELS(dot(at, now), now), -outside));

    float4 colour = (float4)0.0;
    colour = over(colour, ACCENT, 0.42 * filled);
    colour = over(colour, float3(0.0, 0.0, 0.0), 0.32 * max(edge, covers(end + 1.5) * moved));
    colour = over(colour, float3(0.8, 0.82, 0.87), 0.75 * covers(start) * moved);
    colour = over(colour, float3(1.0, 1.0, 1.0), max(white, covers(end) * moved));
    colour *= dial.look.y;

    // The arrow, on the ring.
    float2 tip = now * (radius + 22.0 * pixel), base = now * (radius + 3.0 * pixel);
    float half_width = 9.0 * pixel, height = 19.0 * pixel;
    float2 left_out = normalize(now * half_width + side * height), right_out = normalize(now * half_width - side * height);
    float arrow = -max(PIXELS(dot(at - base, -now), -now), max(PIXELS(dot(at - tip, left_out), left_out), PIXELS(dot(at - tip, right_out), right_out)));
    colour = over(colour, float3(0.0, 0.0, 0.0), 0.4 * covers(arrow + 1.5) * dial.look.z);
    colour = over(colour, float3(1.0, 1.0, 1.0), covers(arrow) * dial.look.z);
    if (colour.a <= 0.0) {
        discard;
    }
    return colour;
}

float4 vs_label(uint index : SV_VertexID) : SV_Position
{
    float2 at = (dial.label.xy + CORNERS[index + firstVertex] * dial.label.zw) / scene.viewport.xy;
    return float4(at.x * 2.0 - 1.0, 1.0 - at.y * 2.0, 0.0, 1.0);
}

float4 fs_label(float4 position : SV_Position) : SV_Target0
{
    float4 label = dial_label.Load(int3(int2(position.xy - dial.label.xy), 0));
    return float4(srgb_to_linear(label.rgb) * label.a, label.a) * dial.look.y;
}
