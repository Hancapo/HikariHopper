// GTA V's fur grass (grass_fur, grass_fur_mask, grass_fur_tnt), as its programs draw it: eight shells, each the whole
// mesh again, pushed out along the vertex normal by a step per shell, and cut out where that shell's channel of the
// combo height maps is too low for the fur there. The game draws them as eight passes of the cut-out technique, each
// with its own vertex and pixel program (VS_FurTransformD_Zero..Seven, PS_FurDeferredTextured_Zero..Seven); here
// they are eight instances of one draw, the instance being the shell. Each writes what the game writes to its
// G-buffer, for dry weather, and is lit with the game's lighting passes (Gta5/lighting.hlsl's gta_lit), as Gta5/surface.hlsl's
// families are.
// Scene comes from Scene/scene.hlsl, the light from Scene/light.hlsl.
//
// Shell i reads the green (even i) or the alpha (odd i) of combo height map i / 2, at mip bias 1.15 as the game's
// sampler does, times the fur amount (the vertex alpha; for _mask, the mask map's red too), and is cut out where that
// is under its clip (furAlphaClip03/47, by the amount). It is shaded from furLayerParams.w at no fur to its own shade
// (furShadow03/47) at full fur, darker the deeper it is.
//
// The game fades the whole prop out between furAlphaDistance's near and far (15 to 30 m in its props), by a stipple,
// as a LOD takes over: a world does too (Gta5/world_fur.hlsl); the model viewer shows a model on its own, from any
// distance, so it is drawn as if near. Nothing tramples it, and the game's wetness is off.

struct Fur {
    // specularFresnel, specularFalloffMult, specularIntensityMult, bumpiness.
    float4 specular;
    // specMapIntMask.
    float4 mask;
    // furLayerParams: the step between shells in metres, two values no program reads, and the shade with no fur.
    float4 layer;
    // furUvScales: the tiling of the diffuse and specular maps, of the combo height maps, of the bump map, and of the
    // _mask shader's DiffuseHf map.
    float4 uv_scales;
    // Which shader (0 grass_fur, 1 grass_fur_mask, 2 grass_fur_tnt), tintPaletteSelector.
    float4 options;
    // furAlphaClip03 and furAlphaClip47: each shell's clip.
    float4 clip0;
    float4 clip1;
    // furShadow03 and furShadow47: each shell's shade.
    float4 shade0;
    float4 shade1;
    // furAlphaDistance: from the camera, where a world's fur starts fading out and where it's gone; then the shell a
    // world's copy of the material draws (each shell is a draw of its own there).
    float4 fade;
};

#ifdef HH_INDIRECT
ConstantBuffer<Fur> furHeap[] : register(b0, space110);
#define fur furHeap[materialBase + 1]
#else
ConstantBuffer<Fur> fur : register(b0, space2);
#endif
static const SamplerState fur_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(diffuse_map, 2);
MATERIAL_TEXTURE(bump_map, 3);
MATERIAL_TEXTURE(specular_map, 4);
// ComboHeightTexFur01, 23, 45 and 67: two shells each, in green and alpha.
MATERIAL_TEXTURE(height01, 5);
MATERIAL_TEXTURE(height23, 6);
MATERIAL_TEXTURE(height45, 7);
MATERIAL_TEXTURE(height67, 8);
// grass_fur_mask: where there is fur (FurMaskTex, on the second UV set) and a colour over the diffuse map (DiffuseHfTex,
// on the third).
MATERIAL_TEXTURE(fur_mask, 9);
MATERIAL_TEXTURE(diffuse_hf, 10);
// grass_fur_tnt: the tint palette, read per vertex.
MATERIAL_TEXTURE(tint_palette, 11);
static const SamplerState palette_sampler = samplers[samplerIndices1[12]];

// The shells the game draws: eight at its shader quality setting (two), the top one.
static const uint SHELLS = 8u;

struct FurInput {
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float2 uv1 : LOC4;
    float4 colour0 : LOC5;
    float2 uv2 : LOC7;
};

struct FurOutput {
    float4 position : SV_Position;
    // Relative to the scene's origin, pushed out to the shell.
    float3 place : LOC0;
    float3 normal : LOC1;
    float3 tangent : LOC2;
    float3 binormal : LOC3;
    // The diffuse and specular maps' UVs, then the combo height maps'.
    float4 uv : LOC4;
    // The bump map's UVs, then the _mask shader's mask map's (the second UV set).
    float4 uv_bump : LOC5;
    // The _mask shader's DiffuseHf map's UVs, and the shell.
    float2 uv_hf : LOC6;
    nointerpolation uint shell : LOC7;
    float4 colour0 : LOC8;
    // The tint palette's colour, white for the shaders that aren't tinted.
    float3 tint : LOC9;
    // Drawn into the reflection map: how far into the hemisphere being drawn the point is; behind it below zero.
    float hemisphere : LOC10;
    // In a world: the interior room it's in (Gta5/lighting.hlsl's use_room), and its level of detail fade.
    nointerpolation float4 room : LOC11;
    float2 lod_fade : LOC12;
};

struct ReflectionView {
    float4 eye;
    float4 side;
};

ConstantBuffer<ReflectionView> reflection_view : register(b0, space4);

FurOutput fur_vertex(FurInput input, uint shell);

FurOutput vs_fur(FurInput input, uint shell : SV_InstanceID)
{
    shell += firstInstance;
    FurOutput output = fur_vertex(input, shell);
    output.position = mul(float4(output.place, 1.0), scene.view_projection);
    return output;
}

// Into the reflection map, as Gta5/surface.hlsl's vs_surface_paraboloid.
FurOutput vs_fur_paraboloid(FurInput input, uint shell : SV_InstanceID)
{
    shell += firstInstance;
    FurOutput output = fur_vertex(input, shell);
    float3 offset = output.place - reflection_view.eye.xyz;
    float distance = max(length(offset), 1e-5);
    float3 d = offset / distance;
    float side = reflection_view.side.x;
    float z = d.z * side;
    float2 p = d.xy / max(1.0 + z, 1e-3);
    output.position = float4(p.x * side, p.y, saturate(distance / reflection_view.eye.w), 1.0);
    output.hemisphere = z;
    return output;
}

// VS_FurTransformD: the shell pushed out along the normal as stored (not normalised), the first not at all; the
// tangent frame as VS_Transform's; each map's UVs at its tiling.
FurOutput fur_vertex(FurInput input, uint shell)
{
    FurOutput output = (FurOutput)0;
    output.hemisphere = 1.0;
    output.room = (float4)0.0;
    output.lod_fade = (float2)0.0;
    output.shell = min(shell, SHELLS - 1u);
    output.place = input.position + float(output.shell) * fur.layer.x * input.normal;
    output.normal = normalize(input.normal);
    output.tangent = input.tangent.xyz;
    output.binormal = cross(input.tangent.xyz, output.normal) * input.tangent.w;
    output.uv = float4(input.uv0 * fur.uv_scales.x, input.uv0 * fur.uv_scales.y);
    output.uv_bump = float4(input.uv0 * fur.uv_scales.z, input.uv1);
    output.uv_hf = input.uv2 * fur.uv_scales.w;
    output.colour0 = input.colour0;
    // grass_fur_tnt: the palette read at the vertex blue's column, the selector's row.
    output.tint = (float3)1.0;
    if (uint(fur.options.x + 0.5) == 2u) {
        output.tint = tint_palette.SampleLevel(palette_sampler, float2(input.colour0.b, fur.options.y), 0.0).rgb;
    }
    return output;
}

float4 shade_fur(FurOutput input, bool front, float fade);

float4 fs_fur(FurOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    return shade_fur(input, front, 1.0);
}

// Into the reflection map: the paraboloid mirrors the winding, and what is behind the hemisphere is left out.
float4 fs_fur_reflected(FurOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    float4 colour = shade_fur(input, !front, 1.0);
    if (input.hemisphere < 0.0) {
        discard;
    }
    return colour;
}

// PS_FurDeferredTextured, shell by shell, at a fade from whole (one) to gone (nought).
float4 shade_fur(FurOutput input, bool front, float fade)
{
    // Every map is sampled before anything is decided, as derivatives need uniform control flow. The combo height
    // maps' sampler has a mip bias of 1.15, the mask's and DiffuseHf's of -1.
    float4 diffuse = diffuse_map.Sample(fur_sampler, input.uv.xy);
    float4 bump = bump_map.Sample(fur_sampler, input.uv_bump.xy);
    float4 specular_sample = specular_map.Sample(fur_sampler, input.uv.xy);
    float4 h01 = height01.SampleBias(fur_sampler, input.uv.zw, 1.15);
    float4 h23 = height23.SampleBias(fur_sampler, input.uv.zw, 1.15);
    float4 h45 = height45.SampleBias(fur_sampler, input.uv.zw, 1.15);
    float4 h67 = height67.SampleBias(fur_sampler, input.uv.zw, 1.15);
    float4 mask = fur_mask.SampleBias(fur_sampler, input.uv_bump.zw, -1.0);
    float4 hf = diffuse_hf.SampleBias(fur_sampler, input.uv_hf, -1.0);

    uint shader = uint(fur.options.x + 0.5);
    uint shell = input.shell;
    // This shell's channel: green for the first of a map's two, alpha for the second.
    float4 heights[4] = { h01, h23, h45, h67 };
    float4 height = heights[shell / 2u];
    float channel = ((shell & 1u) == 1u ? height.a : height.g);
    float clips[8] = { fur.clip0.x, fur.clip0.y, fur.clip0.z, fur.clip0.w, fur.clip1.x, fur.clip1.y, fur.clip1.z, fur.clip1.w };
    float shades[8] = { fur.shade0.x, fur.shade0.y, fur.shade0.z, fur.shade0.w, fur.shade1.x, fur.shade1.y, fur.shade1.z,
        fur.shade1.w };

    // How much fur there is: the vertex alpha, for _mask by the mask's red. Its height here is cut out under the
    // shell's clip, which is drawn towards a hundredth where there is little fur.
    float amount = input.colour0.a * (shader == 1u ? mask.x : 1.0);
    float threshold = 0.01 + saturate(2.0 * amount) * (clips[shell] - 0.01);
    if (channel * amount < threshold) {
        discard;
    }

    // The albedo: the diffuse map by the shell's shade, from furLayerParams.w where there is no fur or as it fades; for
    // _mask by DiffuseHf's colour, for _tnt by the palette's.
    float3 base = lerp(fur.layer.w, lerp(fur.layer.w, shades[shell], fade), amount) * diffuse.rgb * input.tint;
    if (shader == 1u) {
        base *= hf.rgb;
    }

    // The normal: the bump map's XY by bumpiness (at least 0.001) in the tangent frame, Z rebuilt; the back of a shell
    // seen from below faces the other way.
    float2 xy = bump.xy * 2.0 - 1.0;
    float scale = max(0.001, fur.specular.w);
    float3 normal = normalize(scale * xy.x * input.tangent + scale * xy.y * input.binormal + sqrt(abs(1.0 - dot(xy, xy))) * input.normal);
    normal = (front ? normal : -normal);

    // Specular: the map's red squared (by specMapIntMask) times specularIntensityMult; the power is its alpha times
    // specularFalloffMult; specularFresnel.
    float3 weighed = float3(specular_sample.r * specular_sample.r, specular_sample.g * specular_sample.g, specular_sample.b);
    float intensity = fur.specular.z * dot(weighed, fur.mask.xyz);
    float power = specular_sample.a * fur.specular.y;

    // The natural ambient: the vertex red is its occlusion, with no dynamic bake (the fur programs write none).
    float ambient = clamp(1.0 - gta_occlusion().x * (1.0 - saturate(input.colour0.r * room_scales().x)), 0.0, 2.0);
    float3 view = normalize(scene.eye.xyz - (input.place + scene.origin.xyz));
    float shadow = sun_shadow(input.place, (front ? 1.0 : -1.0) * normalize(input.normal));
    return float4(gta_lit(base, normal, view, intensity, power, fur.specular.x, ambient * ambient, shadow, 1.0, 0.0), 1.0);
}
