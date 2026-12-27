// A GTA V light's projected texture into its layer of the light textures (GtaLighting.LightTextures.cs): drawn over the
// whole layer, the texture stretched to it and read at the mip its size wants.
Texture2D<float4> source : register(t0, space1);
static const SamplerState source_sampler = samplers[samplerIndices0[1]];

struct LightTextureVarying {
    float4 position : SV_Position;
    float2 uv : LOC0;
};

LightTextureVarying vs_light_texture(uint vertex : SV_VertexID)
{
    vertex += firstVertex;
    // One triangle over the layer.
    float2 uv = float2(float((vertex << 1u) & 2u), float(vertex & 2u));
    LightTextureVarying result = (LightTextureVarying)0;
    result.position = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
    result.uv = uv;
    return result;
}

float4 fs_light_texture(LightTextureVarying inputData) : SV_Target0
{
    return source.Sample(source_sampler, inputData.uv);
}
