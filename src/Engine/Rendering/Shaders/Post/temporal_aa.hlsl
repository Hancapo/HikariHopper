// Temporal anti-aliasing of a world's HDR frame (ViewportRenderer.TemporalAntialiasing.cs), after Red Dead Redemption 2's
// TemporalAA effect (PS_TemporalStatic, and PS_Temporal, which also takes what moves): each frame is drawn a part of a
// pixel off, and blended over the frames before it, found where the camera last saw them. What the game keeps, when, and
// for how long is the game's; what makes its image soft isn't: its frames go through a tent a pixel wide each way, what
// comes into view is blurred, and its sharpening is a plain one.
//   - Where a pixel was: the nearest depth of the 3x3 around it, so an edge moves with what's in front, taken back through
//     the last frame's view. The world stands still, so the camera's movement is all there is; what the user moves
//     (placed) is drawn without the history while it does, rather than smeared.
//   - This frame's colour: the 3x3 through a Catmull-Rom filter over each pixel's own sample's distance from the pixel's
//     middle, kept within the 3x3's own colours.
//   - The history: read with a Catmull-Rom filter, and clipped to the 3x3's mean and deviation (in YCoCg), so what's no
//     longer there goes. Colours are weighed by one over one plus their exposed luminance, so a bright pixel doesn't flicker.
//   - How much of it's kept: by the frame's time over the time the game gives it to settle, longer far away, and nearly
//     all of it where the history and this frame's luminance differ a lot, which holds a flickering pixel still. Less
//     while it moves, and where the history was of something at another distance; none past the frame's edge.
// Water moves, so it settles sooner and isn't weighed; it marks its pixels in the HDR passes' second target. So does grass,
// which sways, less: it's only not held as still as the rest of the world.
// Then fs_temporal_sharpen, from the history back into the HDR target: what the blending softened comes back, as far as the
// pixels around leave room for it, so nothing rings. The history itself stays unsharpened.
// Scene comes from Scene/scene.hlsl.

struct TemporalSettings {
    // From a position relative to the camera to the last frame's clip space.
    float4x4 previous;
    // The HDR target's size, and one over it.
    float4 size;
    // How much of the history is kept: near, far away, and of water near and far.
    float4 kept;
    // From how far, and one over how much farther, it's the far one; the same for water.
    float4 far;
    // How many deviations the history may differ, and for water; the luminance differences a flicker counts from and to.
    float4 variance;
    // How far off another distance is; how much of a flickering pixel's history is kept; whether there is a history; the near plane.
    float4 limits;
    // The 3x3's weights, a row after a row, then how much it's sharpened, still and moving, and the most of the history
    // that's kept while it moves.
    float4 weights[3];
    // Where the view stands still: the least of the history that's kept, how many times as many deviations it may differ,
    // and how much of what's past them goes each frame.
    float4 still;
    // The sphere round what's been moved in the world since the last frame, relative to the camera; no radius, nothing has.
    float4 placed;
};

Texture2D<float4> current_frame : register(t0, space2);
Texture2D<float> current_depth : register(t1, space2);
Texture2D<float4> history_frame : register(t2, space2);
Texture2D<float> moving : register(t3, space2);
ByteAddressBuffer frame_mean : register(t4, space2);
ConstantBuffer<TemporalSettings> temporal : register(b5, space2);
static const SamplerState temporal_sampler = samplers[samplerIndices1[6]];

static const float3 TEMPORAL_LUMA = float3(0.2125, 0.7154, 0.0721);

float4 vs_temporal(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

float3 to_ycocg(float3 c)
{
    return float3(dot(c, float3(0.25, 0.5, 0.25)), dot(c, float3(0.5, 0.0, -0.5)), dot(c, float3(-0.25, 0.5, -0.25)));
}

float3 from_ycocg(float3 c)
{
    return float3(c.x + c.y - c.z, c.x + c.z, c.x - c.y - c.z);
}

// The history between its pixels: a Catmull-Rom filter in five bilinear reads, its corners left out.
float3 history_at(float2 uv)
{
    float2 place = uv * temporal.size.xy;
    float2 middle = floor(place - 0.5) + 0.5;
    float2 f = place - middle;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2;
    float2 at0 = (middle - 1.0) * temporal.size.zw;
    float2 at12 = (middle + w2 / w12) * temporal.size.zw;
    float2 at3 = (middle + 2.0) * temporal.size.zw;
    float4 sum = float4(history_frame.SampleLevel(temporal_sampler, float2(at12.x, at0.y), 0.0).rgb, 1.0) * (w12.x * w0.y);
    sum += float4(history_frame.SampleLevel(temporal_sampler, float2(at0.x, at12.y), 0.0).rgb, 1.0) * (w0.x * w12.y);
    sum += float4(history_frame.SampleLevel(temporal_sampler, at12, 0.0).rgb, 1.0) * (w12.x * w12.y);
    sum += float4(history_frame.SampleLevel(temporal_sampler, float2(at3.x, at12.y), 0.0).rgb, 1.0) * (w3.x * w12.y);
    sum += float4(history_frame.SampleLevel(temporal_sampler, float2(at12.x, at3.y), 0.0).rgb, 1.0) * (w12.x * w3.y);
    return max(sum.rgb / sum.a, (float3)0.0);
}

// A pixel's colour; what isn't a number would stay in the history for good.
float3 frame_at(int2 pixel)
{
    float3 colour = current_frame.Load(int3(clamp(pixel, (int2)0, (int2)temporal.size.xy - 1), 0)).rgb;
    bool3 finite = (colour == colour) & (abs(colour) < (float3)3.0e38);
    return select(finite, clamp(colour, (float3)0.0, (float3)65000.0), (float3)0.0);
}

float distance_at(int2 pixel)
{
    return temporal.limits.w / max(current_depth.Load(int3(clamp(pixel, (int2)0, (int2)temporal.size.xy - 1), 0)), 1.0e-7);
}

// The way to a pixel's middle from the camera, as long as one metre of depth.
float3 pixel_ray(float2 uv)
{
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    return scene.forward.xyz + scene.right.xyz * (ndc.x * scene.projection.x * scene.projection.y)
        + scene.up.xyz * (ndc.y * scene.projection.y);
}

// Whether a pixel is of what's just been moved, or of what's behind it, which it may have covered.
bool just_moved(float2 uv, float away)
{
    if (temporal.placed.w <= 0.0) {
        return false;
    }
    float3 ray = pixel_ray(uv);
    float along = dot(temporal.placed.xyz, ray) / dot(ray, ray);
    float3 off = temporal.placed.xyz - ray * max(along, 0.0);
    return dot(off, off) < temporal.placed.w * temporal.placed.w && away > along - temporal.placed.w;
}

// Where a pixel this far away was in the last frame, from nought to one, and the last frame's clip-space w: along the
// pixel's own ray.
float3 pixel_before(float2 uv, float away)
{
    float4 clip = mul(float4(pixel_ray(uv) * min(away, 1.0e6), 1.0), temporal.previous);
    return float3(clip.x / clip.w * 0.5 + 0.5, 0.5 - clip.y / clip.w * 0.5, clip.w);
}

// How many pixels a pixel moved since the last frame.
float moved_by(float2 uv, float2 before)
{
    return length((before - uv) * temporal.size.xy);
}

// How much a pixel counts as moving: all of it from a pixel a frame.
float motion(float2 uv, float2 before)
{
    return saturate(moved_by(uv, before));
}

// The new history: the colour, and how far away it is.
float4 fs_temporal(float4 position : SV_Position) : SV_Target0
{
    int2 pixel = (int2)position.xy;
    float2 uv = position.xy * temporal.size.zw;
    float marked = moving.Load(int3(pixel, 0));
    bool water = marked > 0.5;
    // Grass sways a little: what's kept for a view that stands still would smear it.
    bool sways = !water && marked > 0.2;
    float exposure = exp2(frame_mean.Load<float>(1 * 4));
    // Water's colours count as they are.
    float weigh = (water ? 0.0 : exposure);

    float here = distance_at(pixel);
    float nearest = here;
    bool edge = false;
    float3 filtered = (float3)0.0;
    float3 low = (float3)3.0e38;
    float3 high = (float3)0.0;
    float3 mean = (float3)0.0;
    float3 squares = (float3)0.0;
    float least = 3.0e38;
    float most = 0.0;
    for (int i = 0; i < 9; i++) {
        int2 offset = int2(i % 3, i / 3) - 1;
        float away = distance_at(pixel + offset);
        nearest = min(nearest, away);
        if (all(offset != (int2)0)) {
            edge = edge || abs(1.0 - here / away) >= temporal.limits.x;
        }
        float3 colour = frame_at(pixel + offset);
        colour /= 1.0 + dot(colour, TEMPORAL_LUMA) * weigh;
        float weight = temporal.weights[i / 4][i % 4];
        filtered += colour * weight;
        low = min(low, colour);
        high = max(high, colour);
        float3 ycocg = to_ycocg(colour);
        mean += ycocg / 9.0;
        squares += ycocg * ycocg / 9.0;
        least = min(least, ycocg.x);
        most = max(most, ycocg.x);
    }
    float3 now = to_ycocg(clamp(filtered, low, high));

    float3 clip = pixel_before(uv, nearest);
    float2 before = clip.xy;

    float3 history = history_at(before);
    history = to_ycocg(history / (1.0 + dot(history, TEMPORAL_LUMA) * weigh));

    float kept = (water ? lerp(temporal.kept.z, temporal.kept.w, saturate(max(nearest - temporal.far.z, 0.0) * temporal.far.w)) : temporal.kept.x);
    kept = lerp(kept, temporal.kept.y, saturate(max(nearest - temporal.far.x, 0.0) * temporal.far.y));
    // A flicker: the history's luminance, as far as this frame's pixels go, against this one's.
    float then = clamp(history.x, least, most) * exposure;
    float flicker = smoothstep(temporal.variance.z, temporal.variance.w, abs(then - now.x * exposure) / max(max(then, now.x * exposure), 0.2));
    kept = lerp(kept, temporal.limits.y, flicker);
    // Every frame it moves, the history is read between its pixels again, and softens: less of it's kept then. The game
    // keeps it all, a second of it far away, and smears.
    // While it doesn't, nothing's lost by keeping more: the game's time would leave the leaves' edges shimmering.
    // What the history holds may be something nearer that has gone by: the sky behind it stands still while the camera
    // passes, and would keep it as a trail. What was there moved, so the pixel did.
    float then_away = history_frame.SampleLevel(temporal_sampler, before, 0.0).a;
    // As far as the history's distances go: the sky is farther.
    float now_away = min(nearest, 65000.0);
    bool another = abs(1.0 - now_away / max(then_away, 1.0e-6)) > temporal.limits.x;
    float travelled = moved_by(uv, before);
    if (another && then_away < now_away) {
        travelled = max(travelled, moved_by(uv, pixel_before(uv, then_away).xy));
    }
    float moves = saturate(travelled);
    float unsteady = saturate(moves * 4.0 + (sways ? 1.0 : 0.0));
    kept = min(kept, lerp(1.0, temporal.weights[2].w, moves));
    if (!water) {
        kept = max(kept, temporal.still.x * (1.0 - unsteady));
    }

    // The history clipped to this frame's pixels, towards their mean.
    float3 deviation = sqrt(abs(squares - mean * mean)) 
        * (water ? temporal.variance.y : temporal.variance.x * lerp(temporal.still.y, 1.0, unsteady));
    float3 off = history - mean;
    float3 ratio = abs(off) / max(deviation, (float3)1.0e-7);
    float over = max(ratio.x, max(ratio.y, ratio.z));
    float3 clipped = (over > 1.0 ? mean + off / over : history);
    // A twig thinner than a pixel is missed by most of the frames: a still view lets go of it slowly, or it flickers.
    if (!water) {
        clipped = lerp(history, clipped, lerp(temporal.still.z, 1.0, unsteady));
    }

    // Of something else, seen through leaves as often as uncovered: half of it, which is within this frame's pixels by now.
    // The game drops it all and blurs the pixel. From past the frame's edge, or none at all, nothing.
    bool moved = !edge && travelled >= 2.0 && another;
    bool outside = any(before < (float2)0.0) || any(before > (float2)1.0) || clip.z <= 0.0;
    kept = (outside || temporal.limits.z < 0.5 || just_moved(uv, here) ? 0.0 : moved ? min(kept, 0.5) : kept);
    float3 result = max(from_ycocg(lerp(now, clipped, kept)), (float3)0.0);
    result /= max(1.0 - dot(result, TEMPORAL_LUMA) * weigh, 1.0e-4);
    bool3 finite = (result == result) & (abs(result) < (float3)3.0e38);
    return float4(select(finite, min(result, (float3)65000.0), (float3)0.0), min(nearest, 65000.0));
}

// Exposed and brought under one by its brightest channel, and back.
float3 temporal_curve(float3 colour, float exposure)
{
    colour *= exposure;
    return colour / (1.0 + max(colour.r, max(colour.g, colour.b)));
}

float3 temporal_uncurve(float3 colour, float exposure)
{
    return colour / (max(1.0 - max(colour.r, max(colour.g, colour.b)), 1.0e-4) * exposure);
}

// The history back into the HDR target, each pixel moved away from the four beside it by as much as keeps it within what
// they leave room for: none on an edge as strong as it gets, most on soft detail. The world covers the frame.
float4 fs_temporal_sharpen(float4 position : SV_Position) : SV_Target0
{
    int2 pixel = (int2)position.xy;
    float exposure = exp2(frame_mean.Load<float>(1 * 4));
    float3 middle = temporal_curve(history_frame.Load(int3(pixel, 0)).rgb, exposure);
    int2 beside[4] = { int2(-1, 0), int2(1, 0), int2(0, -1), int2(0, 1) };
    float3 sum = (float3)0.0;
    float3 low = (float3)1.0;
    float3 high = (float3)0.0;
    for (int i = 0; i < 4; i++) {
        float3 colour = temporal_curve(history_frame.Load(int3(clamp(pixel + beside[i], (int2)0, (int2)temporal.size.xy - 1), 0)).rgb, exposure);
        sum += colour;
        low = min(low, colour);
        high = max(high, colour);
    }
    // The most each channel can take before it leaves nought to one, the least of the three's.
    float3 room = min(min(low, middle) / max(4.0 * high, (float3)1.0e-4), (1.0 - max(high, middle)) / max(4.0 - 4.0 * low, (float3)1.0e-4));
    float2 uv = position.xy * temporal.size.zw;
    float amount = lerp(temporal.weights[2].y, temporal.weights[2].z, motion(uv, pixel_before(uv, distance_at(pixel)).xy));
    float lobe = min(min(room.r, min(room.g, room.b)), 0.1875) * amount;
    float3 sharp = max((middle - lobe * sum) / (1.0 - 4.0 * lobe), (float3)0.0);
    return float4(temporal_uncurve(sharp, exposure), 1.0);
}
