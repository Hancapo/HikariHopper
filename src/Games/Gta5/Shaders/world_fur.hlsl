// GTA V's fur grass in its world: Gta5/fur.hlsl's shells, each drawn on its own (the instances here are the placements),
// its material's copy saying which (fur.fade.z), and moved by its placement's matrix once pushed out. Faded out between
// furAlphaDistance's near and far as PS_FurDeferredTextured does: by the squared distance from the camera, its shade
// towards furLayerParams.w and its pixels left out as the fade falls, by a noise (the game's stipple texture read at a
// scrambled place). It writes what the world's other solid surfaces do.
// Put after Scene/scene.hlsl, Scene/light.hlsl, Gta5/fur.hlsl and World/world_instances.hlsl.

struct FurTargets {
    float4 colour : SV_Target0;
    float sub_sampled : SV_Target1;
    // And what the world's ambient occlusion takes back out (Scene/light.hlsl's occludable).
    float4 ambient : SV_Target2;
    float4 normal : SV_Target3;
};

FurTargets MakeFurTargets(float4 colour, float sub_sampled, float4 ambient, float4 normal)
{
    FurTargets value = { colour, sub_sampled, ambient, normal };
    return value;
}

FurOutput vs_fur_world(FurInput input, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    float4x4 model = instance_model(instance);
    FurOutput output = fur_vertex(input, uint(fur.fade.z + 0.5));
    output.place = (mul(float4(output.place, 1.0), model)).xyz - scene.origin.xyz;
    output.normal = normalize((mul(float4(output.normal, 0.0), instance_normal_matrix(instance))).xyz);
    output.tangent = (mul(float4(output.tangent, 0.0), model)).xyz;
    // Built before the placement (Gta5/fur.hlsl's fur_vertex), the binormal mirrors with it: no handedness again.
    output.binormal = (mul(float4(output.binormal, 0.0), model)).xyz;
    output.room = instance_room(instance);
    output.lod_fade = instance_lod_fade(instance);
    output.position = mul(float4(output.place, 1.0), scene.view_projection);
    return output;
}

// Interleaved gradient noise over the frame's pixels, from nought to one.
float fur_stipple(float2 pixel)
{
    return frac(52.9829189 * frac(dot(floor(pixel), float2(0.06711056, 0.00583715))));
}

FurTargets fs_fur_world(FurOutput input, bool front : SV_IsFrontFace)
{
    use_local_lights(input.position.xy, input.place);
    use_room(input.room);
    float3 offset = input.place - (scene.eye.xyz - scene.origin.xyz);
    float near = fur.fade.x * fur.fade.x;
    float far = fur.fade.y * fur.fade.y;
    float fade = saturate((far - dot(offset, offset)) / max(far - near, 1e-4));
    // Left out after shading, which needs uniform control flow.
    float4 colour = shade_fur(input, front, fade);
    if (fade <= fur_stipple(input.position.xy) || !lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    return MakeFurTargets(colour, 0.0, occludable_ambient, occludable_normal);
}
