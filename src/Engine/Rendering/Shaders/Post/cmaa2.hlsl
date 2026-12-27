// Conservative Morphological Anti-Aliasing 2 (CMAA2), adapted from Intel's CMAA2.hlsl, version 2.3.
//
// Copyright (c) 2018, Intel Corporation. Author: Filip Strugar. https://github.com/GameTechDev/CMAA2
// Licensed under the Apache License, Version 2.0 (the "License"); you may not use this file except in compliance with
// the License. You may obtain a copy of the License at http://www.apache.org/licenses/LICENSE-2.0. Unless required by
// applicable law or agreed to in writing, software distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the License for the specific language
// governing permissions and limitations under the License.
//
// Changes from the original: the defaults kept (HIGH quality preset, luma edge detection computed in place, no
// extra sharpness, no MSAA, edges packed two pixels to a texel, blend items collected and expanded in workgroup
// memory); loads clamped to the image, where the original read zero past its edges; the list heads are a buffer;
// the edges are an r32uint texture; and the blended pixels go to an overlay texture in
// linear light (rgba16float, alpha one where written), not back into the colour, which the frame then shows over it.
//
// The passes, in one compute pass (ViewportRenderer.Antialiasing.cs): cs_edges finds the edges of the frame's 2x2
// quads and lists the pixels where a shape may start; cs_args_candidates sizes the next dispatch; cs_process_candidates
// works out each candidate's simple shape blend and traces Z shapes along its edges, storing blended colours per quad;
// cs_args_apply sizes the last dispatch; cs_apply averages each pixel's blended colours into the overlay.

static const uint INPUT_KERNEL = 16u;
static const int OUTPUT_KERNEL = 14;
static const uint PROCESS_CANDIDATES_THREADS = 128u;
static const uint DEFERRED_APPLY_THREADS = 32u;
static const uint BLEND_ITEM_SLM_SIZE = 768u;
static const float MAX_LINE_LENGTH = 86.0;
static const float EDGE_THRESHOLD = 0.07;
static const float LOCAL_CONTRAST_ADAPTATION = 0.10;
static const float SIMPLE_SHAPE_BLURINESS = 0.10;
static const float SYMMETRY_CORRECTION_OFFSET = 0.22;
static const float DAMPENING_EFFECT = 0.15;
static const uint NO_ITEM = 0xFFFFFFFFu;

// The control buffer's slots: the count the current indirect dispatch works through, then the three counters.
static const uint CONTROL_COUNT = 3u;
static const uint CONTROL_CANDIDATES = 4u;
static const uint CONTROL_LOCATIONS = 8u;
static const uint CONTROL_ITEMS = 12u;

// The frame, through its sRGB view: linear colour.
Texture2D<float4> color_in : register(t0, space1);
RWTexture2D<uint> edges_out : register(u1, space1);
Texture2D<uint4> edges_in : register(t2, space1);
RWByteAddressBuffer candidates : register(u3, space1);
RWByteAddressBuffer heads : register(u4, space1);
RWByteAddressBuffer control : register(u5, space1);
RWByteAddressBuffer items : register(u6, space1);
RWByteAddressBuffer locations : register(u7, space1);
RWByteAddressBuffer indirect : register(u8, space1);
RWTexture2D<float4> color_out : register(u9, space1);

int2 image_size()
{
    return (int2)(dimensions(color_in));
}

// A pixel's colour, the nearest one in the image for one past its edges.
float3 load_color(int2 position)
{
    int2 size = image_size();
    return color_in.Load(int3(clamp(position, (int2)0, size - 1), 0)).rgb;
}

// How .rgba (bits 1, 2, 4, 8) map to a pixel's edges: right, bottom, left, top.
uint pack_edges(float4 edges)
{
    return uint(dot(edges, float4(1.0, 2.0, 4.0, 8.0)));
}

float4 unpack_edges(uint value)
{
    return float4(float((value & 1u) != 0u), float((value & 2u) != 0u), float((value & 4u) != 0u), float((value & 8u) != 0u));
}

// A pixel's four edges, two pixels to a texel; none past the image.
uint load_edge(int2 position)
{
    int2 size = image_size();
    if (any(position < (int2)0) || any(position >= size)) {
        return 0u;
    }
    uint packed = edges_in.Load(int3(int2(position.x / 2, position.y), 0)).x;
    return (packed >> (uint(position.x % 2) * 4u)) & 0xFu;
}

uint f32_to_f16(float value)
{
    return f32tof16(value);
}

float f16_to_f32(uint value)
{
    return f16tof32(value);
}

// R11G11B10 with a four-bit exponent (MiniEngine's PixelPacking_R11G11B10, MIT): enough for 8-bit sRGB in [0, 2).
uint pack_color(float3 rgb)
{
    float3 c = clamp(rgb, (float3)0.0, (float3)(asfloat(0x3FFFFFFFu)));
    uint r = ((f32_to_f16(c.r) + 4u) >> 3u) & 0x000007FFu;
    uint g = ((f32_to_f16(c.g) + 4u) << 8u) & 0x003FF800u;
    uint b = ((f32_to_f16(c.b) + 8u) << 18u) & 0xFFC00000u;
    return r | g | b;
}

float3 unpack_color(uint rgb)
{
    return float3(f16_to_f32((rgb << 3u) & 0x3FF8u), f16_to_f32((rgb >> 8u) & 0x3FF8u), f16_to_f32((rgb >> 18u) & 0x3FF0u));
}

// FXAA's and CMAA2's luma for edges: Rec. 601 weights on roughly gamma-compressed colour.
float luma_for_edges(float3 linear_rgb)
{
    return dot(sqrt(max(linear_rgb, (float3)0.0)), float3(0.299, 0.587, 0.114));
}

// A blended colour for a pixel, kept on its quad's list for the apply pass.
void store_color_sample(int2 pixel, float3 color, bool complex_shape)
{
    int2 size = image_size();
    if (any(pixel < (int2)0) || any(pixel >= size)) {
        return;
    }
    uint counter;
    control.InterlockedAdd(CONTROL_ITEMS * 4, 1u, counter);
    if (counter >= (bufferBytes(items) / 8u) || counter >= (1u << 26u)) {
        return;
    }
    uint2 quad = (uint2)pixel / 2u;
    uint offset_xy = (uint(pixel.y) % 2u) * 2u + (uint(pixel.x) % 2u);
    // {2 bits for the 2x2 quad location}, {3 bits for the MSAA sample, always 0}, {1 bit for complex shapes}, {26 bits of index}
    uint header = (offset_xy << 30u) | (uint(complex_shape) << 26u);
    uint quads_x = (uint(size.x) + 1u) / 2u;
    uint original;
    heads.InterlockedExchange(4 * (quad.y * quads_x + quad.x), counter | header, original);
    items.Store<uint2>(counter * 8, uint2(original, pack_color(color)));
    // The first on its quad: the quad goes on the list of those the apply pass blends.
    if (original == NO_ITEM) {
        uint location;
        control.InterlockedAdd(CONTROL_LOCATIONS * 4, 1u, location);
        if (location < (bufferBytes(locations) / 4u)) {
            locations.Store<uint>(location * 4, (quad.x << 16u) | quad.y);
        }
    }
}

groupshared float4 frac_edges_h[256];
groupshared float4 frac_edges_v[256];

// The quad at addr's horizontal (in y) and vertical (in x) edge strengths: top left, top right, bottom left, bottom right.
typedef float2 QuadHV[4];

QuadHV quad_hv(uint addr)
{
    float4 h = frac_edges_h[addr];
    float4 v = frac_edges_v[addr];
    QuadHV values = { float2(v.x, h.x), float2(v.y, h.y), float2(v.z, h.z), float2(v.w, h.w) };
    return values;
}

float local_contrast_v(int x, int y, float2 n[4][4])
{
    return max(max(n[x + 1][y + 0].y, n[x + 1][y + 1].y), max(n[x + 2][y + 0].y, n[x + 2][y + 1].y)) * LOCAL_CONTRAST_ADAPTATION;
}

float local_contrast_h(int x, int y, float2 n[4][4])
{
    return max(max(n[x + 0][y + 1].x, n[x + 1][y + 1].x), max(n[x + 0][y + 2].x, n[x + 1][y + 2].x)) * LOCAL_CONTRAST_ADAPTATION;
}

[numthreads(16, 16, 1)]
void cs_edges(uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    // The quad's position in the input kernel, which reaches one quad past the output kernel all round.
    int2 pixel = ((int2)group.xy * OUTPUT_KERNEL + (int2)thread.xy - 1) * 2;
    uint row = INPUT_KERNEL;
    uint center = thread.x + thread.y * row;
    bool in_output = !(thread.x == INPUT_KERNEL - 1u || thread.x == 0u || thread.y == INPUT_KERNEL - 1u || thread.y == 0u);

    float lumas[8] = (float[8])0;
    for (int i = 0; i < 8; i++) {
        lumas[i] = luma_for_edges(load_color(pixel + int2(i % 3, i / 3)));
    }
    float2 qe0 = float2(abs(lumas[0] - lumas[1]), abs(lumas[0] - lumas[3]));
    float2 qe1 = float2(abs(lumas[1] - lumas[2]), abs(lumas[1] - lumas[4]));
    float2 qe2 = float2(abs(lumas[3] - lumas[4]), abs(lumas[3] - lumas[6]));
    float2 qe3 = float2(abs(lumas[4] - lumas[5]), abs(lumas[4] - lumas[7]));
    frac_edges_v[center] = float4(qe0.x, qe1.x, qe2.x, qe3.x);
    frac_edges_h[center] = float4(qe0.y, qe1.y, qe2.y, qe3.y);

    GroupMemoryBarrierWithGroupSync();

    uint4 out_edges = (uint4)0u;
    if (in_output) {
        float2 top_row = frac_edges_h[center - row].zw;
        float2 left_column = frac_edges_v[center - 1u].yw;
        bool some_edges = any((float4(qe0, qe1) + float4(qe2, qe3) + float4(top_row.x, top_row.y, left_column.x, left_column.y)) != (float4)0.0);
        if (some_edges) {
            int2 size = image_size();
            uint quads_x = (uint(size.x) + 1u) / 2u;
            uint2 quad = (uint2)pixel / 2u;
            if (quad.x < quads_x && quad.y < (uint(size.y) + 1u) / 2u) {
                heads.Store<uint>((quad.y * quads_x + quad.x) * 4, NO_ITEM);
            }

            // Local contrast adaptation over the neighbouring quads' edges.
            float2 n[4][4] = (float2[4][4])0;
            QuadHV q0 = quad_hv(center - row - 1u);
            n[0][0] = q0[3];
            QuadHV q1 = quad_hv(center - row);
            n[1][0] = q1[2];
            n[2][0] = q1[3];
            QuadHV q2 = quad_hv(center - row + 1u);
            n[3][0] = q2[2];
            QuadHV q3 = quad_hv(center - 1u);
            n[0][1] = q3[1];
            n[0][2] = q3[3];
            QuadHV q4 = quad_hv(center + 1u);
            n[3][1] = q4[0];
            n[3][2] = q4[2];
            QuadHV q5 = quad_hv(center - 1u + row);
            n[0][3] = q5[1];
            QuadHV q6 = quad_hv(center + row);
            n[1][3] = q6[0];
            n[2][3] = q6[1];
            n[1][0].y = top_row.x;
            n[2][0].y = top_row.y;
            n[0][1].x = left_column.x;
            n[0][2].x = left_column.y;
            n[1][1] = qe0;
            n[2][1] = qe1;
            n[1][2] = qe2;
            n[2][2] = qe3;

            float t = EDGE_THRESHOLD;
            float top0 = float((top_row.x - local_contrast_h(0, -1, n)) > t);
            float top1 = float((top_row.y - local_contrast_h(1, -1, n)) > t);
            float left0 = float((left_column.x - local_contrast_v(-1, 0, n)) > t);
            float left1 = float((left_column.y - local_contrast_v(-1, 1, n)) > t);

            float4 ce[4] = (float4[4])0;
            ce[0].x = float((qe0.x - local_contrast_v(0, 0, n)) > t);
            ce[0].y = float((qe0.y - local_contrast_h(0, 0, n)) > t);
            ce[1].x = float((qe1.x - local_contrast_v(1, 0, n)) > t);
            ce[1].y = float((qe1.y - local_contrast_h(1, 0, n)) > t);
            ce[2].x = float((qe2.x - local_contrast_v(0, 1, n)) > t);
            ce[2].y = float((qe2.y - local_contrast_h(0, 1, n)) > t);
            ce[3].x = float((qe3.x - local_contrast_v(1, 1, n)) > t);
            ce[3].y = float((qe3.y - local_contrast_h(1, 1, n)) > t);

            ce[0].z = left0;
            ce[1].z = ce[0].x;
            ce[2].z = left1;
            ce[3].z = ce[2].x;
            ce[0].w = top0;
            ce[1].w = top1;
            ce[2].w = ce[0].y;
            ce[3].w = ce[1].y;

            int2 offsets[4] = { int2(0, 0), int2(1, 0), int2(0, 1), int2(1, 1) };
            for (int i = 0; i < 4; i++) {
                int2 local = pixel + offsets[i];
                float4 e = ce[i];
                // Two edges meeting at a corner: where a shape may start.
                bool candidate = (e.x * e.y + e.y * e.z + e.z * e.w + e.w * e.x) != 0.0;
                if (candidate && all(local < size)) {
                    uint index;
                    control.InterlockedAdd(CONTROL_CANDIDATES * 4, 1u, index);
                    if (index < (bufferBytes(candidates) / 4u)) {
                        candidates.Store<uint>(index * 4, (uint(local.x) << 18u) | uint(local.y));
                    }
                }
                out_edges[i] = pack_edges(e);
            }
        }
    }

    if (in_output) {
        int2 texel = int2(pixel.x / 2, pixel.y);
        int2 edges_size = (int2)(dimensions(edges_out));
        if (texel.x < edges_size.x && texel.y < edges_size.y) {
            edges_out[texel] = uint4((out_edges[1] << 4u) | out_edges[0], 0u, 0u, 0u).x;
        }
        if (texel.x < edges_size.x && texel.y + 1 < edges_size.y) {
            edges_out[texel + int2(0, 1)] = uint4((out_edges[3] << 4u) | out_edges[2], 0u, 0u, 0u).x;
        }
    }
}

// The process pass's dispatch, from the candidates found.
[numthreads(1, 1, 1)]
void cs_args_candidates()
{
    uint count = min(control.Load<uint>(CONTROL_CANDIDATES * 4), (bufferBytes(candidates) / 4u));
    indirect.Store<uint>(0 * 4, min((count + PROCESS_CANDIDATES_THREADS - 1u) / PROCESS_CANDIDATES_THREADS, 65535u));
    indirect.Store<uint>(1 * 4, 1u);
    indirect.Store<uint>(2 * 4, 1u);
    control.Store<uint>(CONTROL_COUNT * 4, count);
}

// The apply pass's dispatch, from the quads blended; and the counters back to zero for the next frame.
[numthreads(1, 1, 1)]
void cs_args_apply()
{
    uint count = min(control.Load<uint>(CONTROL_LOCATIONS * 4), (bufferBytes(locations) / 4u));
    indirect.Store<uint>(0 * 4, 1u);
    indirect.Store<uint>(1 * 4, min((count + DEFERRED_APPLY_THREADS - 1u) / DEFERRED_APPLY_THREADS, 65535u));
    indirect.Store<uint>(2 * 4, 1u);
    control.Store<uint>(CONTROL_COUNT * 4, count);
    control.Store<uint>(CONTROL_CANDIDATES * 4, 0u);
    control.Store<uint>(CONTROL_LOCATIONS * 4, 0u);
    control.Store<uint>(CONTROL_ITEMS * 4, 0u);
}

// The blend weights of an L-like shape at a pixel, from its edges and its neighbours': from the left, above, right, below.
float4 simple_shape_blend(float4 edges, float4 left, float4 right, float4 top, float4 bottom)
{
    float from_right = edges.r;
    float from_below = edges.g;
    float from_left = edges.b;
    float from_above = edges.a;
    float blur = SIMPLE_SHAPE_BLURINESS;
    float edge_count = dot(edges, (float4)1.0);
    float edges_around = dot(left.bga + right.rga + top.rba + bottom.rgb, (float3)1.0);
    if (edge_count == 2.0) {
        blur *= 0.75;
        float k = 0.9;
        from_right += k * (edges.g * top.r * (1.0 - left.g) + edges.a * bottom.r * (1.0 - left.a));
        from_below += k * (edges.b * right.g * (1.0 - top.b) + edges.r * left.g * (1.0 - top.r));
        from_left += k * (edges.a * bottom.b * (1.0 - right.a) + edges.g * top.b * (1.0 - right.g));
        from_above += k * (edges.r * left.a * (1.0 - bottom.r) + edges.b * right.a * (1.0 - bottom.b));
    }
    // Less blur among many edges: keeps text and texture detail.
    blur *= saturate(1.30 - edges_around / 10.0);
    return float4(from_left, from_above, from_right, from_below) * blur;
}

// How far a Z shape's edges run to the left and right of a pixel, along its line.
float2 find_z_line_lengths(int2 position, bool horizontal, bool inverted, int2 step_right)
{
    uint mask_left = (uint)0;
    uint mask_right = (uint)0;
    if (horizontal) {
        mask_left = 0x08u;
        mask_right = 0x02u;
    } else {
        mask_left = 0x04u;
        mask_right = 0x01u;
    }
    if (inverted) {
        uint swap = mask_left;
        mask_left = mask_right;
        mask_right = swap;
    }
    bool continue_left = true;
    bool continue_right = true;
    float length_left = 1.0;
    float length_right = 1.0;
    while (true) {
        uint edge_left = load_edge(position - step_right * int(length_left));
        uint edge_right = load_edge(position + step_right * (int(length_right) + 1));
        continue_left = continue_left && ((edge_left & mask_left) == mask_left);
        continue_right = continue_right && ((edge_right & mask_right) == mask_right);
        length_left += float(continue_left);
        length_right += float(continue_right);
        float longest = max(length_right, length_left);
        if (!continue_left && !continue_right) {
            longest = MAX_LINE_LENGTH;
        }
        if (longest >= min(MAX_LINE_LENGTH, 1.25 * min(length_right, length_left) - 0.25)) {
            break;
        }
    }
    return float2(length_left, length_right);
}

groupshared uint blend_item_count;
groupshared uint2 blend_items[768];

// A Z shape's blends, for the workgroup to work out together; false where there's no room left for them.
bool collect_blend_zs(int2 position, bool horizontal, bool inverted, float quality, float length_left, float length_right)
{
    float left_odd = SYMMETRY_CORRECTION_OFFSET * (length_left % 2.0);
    float right_odd = SYMMETRY_CORRECTION_OFFSET * (length_right % 2.0);
    float dampen = saturate((length_left + length_right - quality) * DAMPENING_EFFECT);
    float loop_from = -floor((length_left + 1.0) / 2.0) + 1.0;
    float loop_to = floor((length_right + 1.0) / 2.0);
    uint count = uint(loop_to - loop_from + 1.0);
    uint index;
    InterlockedAdd(blend_item_count, count, index);
    if (index + count > BLEND_ITEM_SLM_SIZE) {
        return false;
    }
    float total_length = (loop_to - loop_from) + 1.0 - left_odd - right_odd;
    float lerp_step = 1.0 / total_length;
    float lerp_from_k = (0.5 - left_odd - loop_from) * lerp_step;
    uint header = (uint(position.x) << 18u) | uint(position.y);
    uint value_static = (uint(horizontal) << 31u) | (uint(inverted) << 30u);
    for (float i = loop_from; i <= loop_to; i += 1.0) {
        float second_part = float(i > 0.0);
        float source_offset = 1.0 - second_part * 2.0;
        float lerp_k = (lerp_step * i + lerp_from_k) * source_offset + second_part;
        lerp_k *= dampen;
        uint encoded = value_static | (uint(i + 256.0) << 20u) | (uint(source_offset + 256.0) << 10u) | uint(saturate(lerp_k) * 1023.0 + 0.5);
        blend_items[index] = uint2(header, encoded);
        index++;
    }
    return true;
}

void blend_z_pixel(int2 position, bool horizontal, bool inverted, float step_index, float source_offset, float lerp_k)
{
    int2 step_right = (horizontal ? int2(1, 0) : int2(0, -1));
    int2 blend_dir = (horizontal ? int2(0, -1) : int2(-1, 0));
    if (inverted) {
        blend_dir = -blend_dir;
    }
    int2 pixel = position + step_right * int(step_index);
    float3 center = load_color(pixel);
    float3 source = load_color(pixel + blend_dir * int(source_offset));
    store_color_sample(pixel, lerp(center, source, lerp_k), true);
}

// The same blends, worked out by this thread alone, when the workgroup has no room for them.
void blend_zs(int2 position, bool horizontal, bool inverted, float quality, float length_left, float length_right)
{
    float left_odd = SYMMETRY_CORRECTION_OFFSET * (length_left % 2.0);
    float right_odd = SYMMETRY_CORRECTION_OFFSET * (length_right % 2.0);
    float dampen = saturate((length_left + length_right - quality) * DAMPENING_EFFECT);
    float loop_from = -floor((length_left + 1.0) / 2.0) + 1.0;
    float loop_to = floor((length_right + 1.0) / 2.0);
    float total_length = (loop_to - loop_from) + 1.0 - left_odd - right_odd;
    float lerp_step = 1.0 / total_length;
    float lerp_from_k = (0.5 - left_odd - loop_from) * lerp_step;
    for (float i = loop_from; i <= loop_to; i += 1.0) {
        float second_part = float(i > 0.0);
        float source_offset = 1.0 - second_part * 2.0;
        float lerp_k = ((lerp_step * i + lerp_from_k) * source_offset + second_part) * dampen;
        blend_z_pixel(position, horizontal, inverted, i, source_offset, lerp_k);
    }
}

// How well the edges around a pixel make a horizontal Z shape, inverted (x) or not (y).
float2 detect_zs_horizontal(float4 edges, float4 m1p0, float4 p1p0, float4 p2p0)
{
    float inverted = edges.r * edges.g * p1p0.a;
    inverted *= 2.0 + (m1p0.g + p2p0.a) - (edges.a + p1p0.g) - 0.7 * (p2p0.g + m1p0.a + edges.b + p1p0.r);
    float normal = edges.r * edges.a * p1p0.g;
    normal *= 2.0 + (m1p0.a + p2p0.g) - (edges.g + p1p0.a) - 0.7 * (p2p0.a + m1p0.g + edges.b + p1p0.r);
    return float2(inverted, normal);
}

[numthreads(128, 1, 1)]
void cs_process_candidates(uint3 id : SV_DispatchThreadID, uint3 thread : SV_GroupThreadID)
{
    if (thread.x == 0u) {
        blend_item_count = 0u;
    }
    GroupMemoryBarrierWithGroupSync();

    uint candidate_count = control.Load<uint>(CONTROL_COUNT * 4);
    if (id.x < candidate_count) {
        uint pixel_id = candidates.Load<uint>(id.x * 4);
        int2 pixel = int2(int(pixel_id >> 18u), int(pixel_id & 0x3FFFu));

        float4 edges = unpack_edges(load_edge(pixel));
        float4 edges_left = unpack_edges(load_edge(pixel + int2(-1, 0)));
        float4 edges_right = unpack_edges(load_edge(pixel + int2(1, 0)));
        float4 edges_bottom = unpack_edges(load_edge(pixel + int2(0, 1)));
        float4 edges_top = unpack_edges(load_edge(pixel + int2(0, -1)));

        // The simple shape blend.
        {
            float4 blend = simple_shape_blend(edges, edges_left, edges_right, edges_top, edges_bottom);
            float center_weight = 1.0 - dot(blend, (float4)1.0);
            float3 color = load_color(pixel) * center_weight;
            if (blend.x > 0.0) {
                color += blend.x * load_color(pixel + int2(-1, 0));
            }
            if (blend.y > 0.0) {
                color += blend.y * load_color(pixel + int2(0, -1));
            }
            if (blend.z > 0.0) {
                color += blend.z * load_color(pixel + int2(1, 0));
            }
            if (blend.w > 0.0) {
                color += blend.w * load_color(pixel + int2(0, 1));
            }
            store_color_sample(pixel, color, false);
        }

        // Z shapes, horizontal or vertical.
        {
            bool horizontal = true;
            bool inverted = false;
            float2 h = detect_zs_horizontal(edges, edges_left, edges_right, unpack_edges(load_edge(pixel + int2(2, 0))));
            float max_score = max(h.x, h.y);
            if (max_score > 0.0) {
                inverted = h.x > h.y;
            }
            float2 v = detect_zs_horizontal(edges.argb, edges_bottom.argb, edges_top.argb, unpack_edges(load_edge(pixel + int2(0, -2))).argb);
            float vertical_score = max(v.x, v.y);
            if (vertical_score > max_score) {
                max_score = vertical_score;
                horizontal = false;
                inverted = v.x > v.y;
            }
            if (max_score > 0.0) {
                // 0: the best; 1: some edges missing but fine; 2 and 3: dubious but better than nothing.
                float quality = floor(clamp(4.0 - max_score, 0.0, 3.0));
                int2 step_right = (horizontal ? int2(1, 0) : int2(0, -1));
                float2 lengths = find_z_line_lengths(pixel, horizontal, inverted, step_right);
                lengths -= (float2)quality;
                if (lengths.x + lengths.y >= 5.0) {
                    if (!collect_blend_zs(pixel, horizontal, inverted, quality, lengths.x, lengths.y)) {
                        blend_zs(pixel, horizontal, inverted, quality, lengths.x, lengths.y);
                    }
                }
            }
        }
    }

    // The Z shapes' blends, spread over the whole workgroup.
    GroupMemoryBarrierWithGroupSync();
    uint total = min(BLEND_ITEM_SLM_SIZE, blend_item_count);
    uint loops = (total + (PROCESS_CANDIDATES_THREADS - 1u) - thread.x) / PROCESS_CANDIDATES_THREADS;
    for (uint l = 0u; l < loops; l++) {
        uint2 item = blend_items[l * PROCESS_CANDIDATES_THREADS + thread.x];
        int2 start = int2(int(item.x >> 18u), int(item.x & 0x3FFFu));
        bool horizontal = ((item.y >> 31u) & 1u) != 0u;
        bool inverted = ((item.y >> 30u) & 1u) != 0u;
        float step_index = float((item.y >> 20u) & 0x3FFu) - 256.0;
        float source_offset = float((item.y >> 10u) & 0x3FFu) - 256.0;
        float lerp_k = float(item.y & 0x3FFu) / 1023.0;
        blend_z_pixel(start, horizontal, inverted, step_index, source_offset, lerp_k);
    }
}

[numthreads(4, 32, 1)]
void cs_apply(uint3 id : SV_DispatchThreadID, uint3 thread : SV_GroupThreadID)
{
    uint count = control.Load<uint>(CONTROL_COUNT * 4);
    uint current = id.y;
    uint quad_offset = thread.x;
    if (current >= count) {
        return;
    }
    uint location = locations.Load<uint>(current * 4);
    uint2 quad = uint2(location >> 16u, location & 0xFFFFu);
    uint2 offsets[4] = { uint2(0u, 0u), uint2(1u, 0u), uint2(0u, 1u), uint2(1u, 1u) };
    uint2 pixel = quad * 2u + offsets[quad_offset];
    uint2 size = dimensions(color_out);
    uint quads_x = (size.x + 1u) / 2u;
    uint link = heads.Load<uint>((quad.y * quads_x + quad.x) * 4);

    float4 sum = (float4)0.0;
    // Bounded, so bad data can't hang the GPU.
    for (uint i = 0u; link != NO_ITEM && i < 32u; i++) {
        uint offset_xy = (link >> 30u) & 0x03u;
        bool complex_shape = ((link >> 26u) & 0x01u) != 0u;
        uint index = link & ((1u << 26u) - 1u);
        if (index >= (bufferBytes(items) / 8u)) {
            break;
        }
        uint2 value = items.Load<uint2>(index * 8);
        link = value.x;
        if (offset_xy == quad_offset) {
            float weight = 0.8 + float(complex_shape);
            sum += float4(unpack_color(value.y) * weight, weight);
        }
    }
    if (sum.a == 0.0 || any(pixel >= size)) {
        return;
    }
    color_out[(int2)pixel] = float4(sum.rgb / sum.a, 1.0);
}
