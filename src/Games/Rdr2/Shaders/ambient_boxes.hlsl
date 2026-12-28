// How open a place of Red Dead Redemption 2's world is to the side it faces, by the game's ambient boxes (its amv_zone_
// files, Rdr2AmbientBoxes.cs): cells round rooms, porches and the streets between houses, over the ground's volumes at 4 m
// steps. As its deferred lighting draws them (ambientMaskVolume_NaturalCuboid): first the insides of the boxes, the later
// over the earlier; then the ground's volumes where there's none; then what each fades out over.
// Put after Rdr2/ambient_light.hlsl.

struct Rdr2AmbientBox {
    // The place, from the list's corner at sea level, to the box: one at its sides.
    float4 to_x; float4 to_y; float4 to_z;
    // Where it's gone, and how its fade goes.
    float4 outer_power;
    // One over how far it fades, then what it is: 1 over the others, 2 for interiors, 4 for the rest, 8 for each plane.
    float4 fade_flags;
    // Where its cells are, and how far off the surface the second sample's taken, in cells.
    float4 cells_offset;
    float4 size;
    // Its middle.
    float4 middle;
    // What cuts it.
    float4 planes[4];
};

ByteAddressBuffer ambient_boxes : register(t43, space3);
Texture3D<float4> box_sides : register(t44, space3);
Texture3D<float4> box_ends : register(t45, space3);

static const uint RDR2_BOX_SQUARES = 64;
static const uint RDR2_BOX_LIST = 32 + 64 * 64 * 4;
static const uint RDR2_BOX_LISTED = RDR2_BOX_LIST + 640 * 192;
static const float3 RDR2_BOX_CELLS = float3(128.0, 128.0, 64.0);

float rdr2_box_cells(Rdr2AmbientBox box, float3 cell, float3 n)
{
    // Not into the next box's cells.
    float3 uvw = (box.cells_offset.xyz + clamp(cell, 0.5, box.size.xyz - 0.5)) / RDR2_BOX_CELLS;
    float3 sides = box_sides.SampleLevel(ambient_clamp, uvw, 0.0).rgb, ends = box_ends.SampleLevel(ambient_clamp, uvw, 0.0).rgb;
    return rdr2_openness(float4(sides, ends.x), ends.yz, n);
}

// How open the box has a place in it (q from -1 to 1): there, and a little off the surface, which its cell may be behind.
float rdr2_box_openness(Rdr2AmbientBox box, float3 q, float3 n)
{
    float3 cell = (q * 0.5 + 0.5) * box.size.xyz;
    return max(rdr2_box_cells(box, cell, n), rdr2_box_cells(box, cell + n * box.cells_offset.w, n));
}

// How much is left of a box past its planes; below nought where it's cut.
float rdr2_box_cut(Rdr2AmbientBox box, float3 at)
{
    uint count = (uint)box.fade_flags.w >> 3;
    float least = 1.0;
    for (uint i = 0; i < count; i++) {
        least = min(least, dot(box.planes[i], float4(at, 1.0)));
    }
    return least < 0.0 ? -1.0 : least * least * least * least;
}

// Where a place, from the list's corner, is in a box: one at its sides.
float3 rdr2_box_place(Rdr2AmbientBox box, float3 at)
{
    float4 place = float4(at, 1.0);
    return float3(dot(box.to_x, place), dot(box.to_y, place), dot(box.to_z, place));
}

// How much of a box is seen from the camera: it's gone 110 m off.
float rdr2_box_seen(Rdr2AmbientBox box, float3 eye)
{
    return saturate((110.0 - distance(box.middle.xyz, eye)) / 20.0);
}

// How open a place (in the world) is to the side n faces, by the boxes round it, and by the ground's volumes past them.
float rdr2_place_openness(float3 place, float3 n)
{
    float4 head = ambient_boxes.Load<float4>(0);
    float3 corner = float3(head.xy, 0.0), at = place - corner, eye = scene.origin.xyz - corner;
    int2 square = int2(floor(at.xy * head.z));
    uint listed = 0u;
    if (head.w > 0.5 && all(square >= 0) && all(square < (int)RDR2_BOX_SQUARES)) {
        listed = ambient_boxes.Load(32 + (square.y * RDR2_BOX_SQUARES + square.x) * 4);
    }
    uint first = listed >> 8, last = first + (listed & 255u), i;

    // The box whose inside the place is in, of both layers, and whether it's in one of each: for a place outside, then for
    // one in an interior, as some boxes are for one of them alone. The game knows an interior's pixels by its rooms; here
    // it's what faces into a box only interiors take.
    static const uint NONE = ~0u;
    uint2 core = NONE;
    bool2 lower = false, upper = false;
    bool held = false, inside = false;
    for (i = first; i < last; i++) {
        uint index = ambient_boxes.Load(RDR2_BOX_LISTED + i * 4);
        Rdr2AmbientBox box = ambient_boxes.Load<Rdr2AmbientBox>(RDR2_BOX_LIST + index * 192);
        uint flags = (uint)box.fade_flags.w;
        float3 inner = box.outer_power.xyz - 1.0 / box.fade_flags.xyz;
        if ((flags & 6u) == 2u) {
            inside = inside || all(abs(rdr2_box_place(box, at + n * 0.25)) <= inner);
        }
        if (any(abs(rdr2_box_place(box, at)) > inner) || rdr2_box_cut(box, at) < 0.0) {
            continue;
        }
        bool over = (flags & 1u) != 0u, both = (flags & 6u) == 6u;
        // Of the upper ones for inside and out alike, the first stays.
        if (over && both && held) {
            continue;
        }
        held = held || (over && both);
        bool2 takes = bool2((flags & 4u) != 0u, (flags & 2u) != 0u);
        core = select(takes, index, core);
        lower = or(lower, and(takes, !over));
        upper = or(upper, and(takes, over));
    }
    uint side = inside ? 1u : 0u, chosen = core[side];
    bool in_lower = lower[side], in_upper = upper[side];

    float open = 1.0, seen = 0.0;
    if (chosen != NONE) {
        Rdr2AmbientBox box = ambient_boxes.Load<Rdr2AmbientBox>(RDR2_BOX_LIST + chosen * 192);
        open = lerp(1.0, rdr2_box_openness(box, rdr2_box_place(box, at), n), rdr2_box_cut(box, at));
        seen = rdr2_box_seen(box, eye);
    }
    if (seen < 1.0 && !inside) {
        open = lerp(rdr2_volume_openness(place, n), open, seen);
    }

    // The game blends the fourth roots, which is what its buffer holds.
    float root = sqrt(sqrt(max(open, 0.0)));
    for (i = first; i < last; i++) {
        uint index = ambient_boxes.Load(RDR2_BOX_LISTED + i * 4);
        Rdr2AmbientBox box = ambient_boxes.Load<Rdr2AmbientBox>(RDR2_BOX_LIST + index * 192);
        uint flags = (uint)box.fade_flags.w;
        bool over = (flags & 1u) != 0u, both = (flags & 6u) == 6u;
        if ((flags & (inside ? 2u : 4u)) == 0u || (over ? in_upper : (both ? in_lower : chosen != NONE))) {
            continue;
        }
        float3 q = rdr2_box_place(box, at), left = saturate((box.outer_power.xyz - abs(q)) * box.fade_flags.xyz);
        float weight = min(left.x, min(left.y, left.z)), cut = rdr2_box_cut(box, at);
        if (weight <= 0.0 || cut <= 0.0) {
            continue;
        }
        weight = pow(weight, box.outer_power.w * 0.25) * sqrt(sqrt(cut)) * rdr2_box_seen(box, eye);
        root = lerp(root, sqrt(sqrt(max(rdr2_box_openness(box, q, n), 0.0))), weight);
    }
    root *= root;
    return root * root;
}
