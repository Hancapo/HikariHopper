// Direct3D 12 bindings shared by all modules. See PipelineLayout in D3D12Pipelines.cs.
// CPU matrices are stored by row. Transform a vector with mul(vector, matrix).
#pragma pack_matrix(row_major)

cbuffer DrawArguments : register(b0, space0)
{
    uint firstVertex;
    uint firstInstance;
    uint groupCountZ;
};

SamplerState samplers[2048] : register(s0, space0);
SamplerComparisonState comparisonSamplers[2048] : register(s2048, space0);
StructuredBuffer<uint> samplerIndices0 : register(t1000, space1);
StructuredBuffer<uint> samplerIndices2 : register(t1000, space3);
StructuredBuffer<uint> samplerIndices3 : register(t1000, space4);

#ifdef HH_INDIRECT
// ExecuteIndirect changes the material base for each draw. The first descriptor holds
// its sampler indices, followed by each material binding at its binding number + 1.
cbuffer DrawMaterial : register(b1, space0) { uint materialBase; };
Texture2D<float4> materialTextures[] : register(t0, space100);
TextureCube<float4> materialCubes[] : register(t0, space102);
StructuredBuffer<uint> materialSamplers[] : register(t0, space105);
#define samplerIndices1 materialSamplers[materialBase]
#define MATERIAL_TEXTURE(name, slot) static const Texture2D<float4> name = materialTextures[materialBase + 1 + slot]
#define MATERIAL_CUBE(name, slot) static const TextureCube<float4> name = materialCubes[materialBase + 1 + slot]
#else
StructuredBuffer<uint> samplerIndices1 : register(t1000, space2);
#define MATERIAL_TEXTURE(name, slot) Texture2D<float4> name : register(t##slot, space2)
#define MATERIAL_CUBE(name, slot) TextureCube<float4> name : register(t##slot, space2)
#endif

uint2 dimensions(Texture2D<float4> image) { uint w, h; image.GetDimensions(w, h); return uint2(w, h); }
uint2 dimensions(Texture2D<float> image) { uint w, h; image.GetDimensions(w, h); return uint2(w, h); }
uint2 dimensions(Texture2DArray<float4> image) { uint w, h, n; image.GetDimensions(w, h, n); return uint2(w, h); }
uint3 dimensions(Texture3D<float4> image) { uint w, h, d; image.GetDimensions(w, h, d); return uint3(w, h, d); }
uint2 dimensions(RWTexture2D<uint> image) { uint w, h; image.GetDimensions(w, h); return uint2(w, h); }
uint2 dimensions(RWTexture2D<float4> image) { uint w, h; image.GetDimensions(w, h); return uint2(w, h); }
uint3 dimensions(RWTexture3D<float4> image) { uint w, h, d; image.GetDimensions(w, h, d); return uint3(w, h, d); }
uint mipCount(Texture2D<float4> image) { uint w, h, levels; image.GetDimensions(0, w, h, levels); return levels; }
uint bufferBytes(RWByteAddressBuffer data) { uint bytes; data.GetDimensions(bytes); return bytes; }
