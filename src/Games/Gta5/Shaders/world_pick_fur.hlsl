// GTA V's fur grass in the world's picking: its surface, but not past furAlphaDistance's far end, where
// Gta5/world_fur.hlsl draws none of it, so what's behind a lawn faded out is picked.
// Put after World/world_pick.hlsl.

// Gta5/fur.hlsl's Fur, as far as its fade: furAlphaDistance's near and far in x and y of the tenth.
struct FurPickMaterial {
    float4 values[10];
};

#ifdef HH_INDIRECT
ConstantBuffer<FurPickMaterial> fur_pickHeap[] : register(b0, space110);
#define fur_pick fur_pickHeap[materialBase + 1]
#else
ConstantBuffer<FurPickMaterial> fur_pick : register(b0, space2);
#endif

struct FurPickOutput {
    float4 position : SV_Position;
    // Where it is, relative to the camera.
    float3 offset : LOC0;
    nointerpolation uint source : LOC1;
};

FurPickOutput vs_world_pick_fur(float3 position : LOC0, uint source_index : LOC8)
{
    FurPickOutput output = (FurPickOutput)0;
    output.position = placed(position, source_index);
    WorldInstance instance = load_instance(source_index);
    output.offset = (mul(float4(position, 1.0), instance_model(instance))).xyz - scene.eye.xyz;
    output.source = source_index;
    return output;
}

uint4 fs_world_pick_fur(FurPickOutput input) : SV_Target0
{
    float far = fur_pick.values[9].y;
    uint4 hit = picked(input.position, input.source, input.offset);
    if (dot(input.offset, input.offset) >= far * far) {
        discard;
    }
    return hit;
}
