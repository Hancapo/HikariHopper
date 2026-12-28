// A test's stand-in for what the HDR pass draws before RDR2's sub-sampled alpha is put together: a rectangle of one
// colour at one depth, either solid or a cut-out kept and marked on the checkerboard as Rdr2/material.hlsl's
// fs_main does it, by Rdr2/cutout.hlsl's own functions (put before this).

struct Probe {
    // Its colour, and the frame's number for a cut-out anti-aliased over time.
    float4 colour;
    // The pixels it covers: x0, y0, x1, y1, the far ones excluded.
    float4 rect;
    float depth;
    float alpha;
    uint flags;
    // 0 a solid surface, 1 a sub-sampled cut-out, 2 one anti-aliased over time.
    uint cutout;
};

ConstantBuffer<Probe> probe : register(b0, space1);

float4 vs_probe(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, probe.depth, 1.0);
}

float4 fs_probe(float4 position : SV_Position) : SV_Target0
{
    if (any(position.xy < probe.rect.xy) || any(position.xy >= probe.rect.zw)) {
        discard;
    }
    if (probe.cutout == 0u) {
        return float4(probe.colour.rgb, 1.0);
    }
    if (probe.cutout == 2u) {
        if (rdr2_dither_drops(position.xy, 0.0, probe.alpha, (uint)probe.colour.a)) {
            discard;
        }
        return float4(probe.colour.rgb, 1.0);
    }
    if (rdr2_sub_sample_drops(position.xy, probe.alpha, probe.flags)) {
        discard;
    }
    return float4(probe.colour.rgb, rdr2_sub_sample_mark(rdr2_cutout_coverage(probe.alpha, probe.flags)));
}
