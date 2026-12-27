// GTA V's cloud hats, as the game draws them (the clouds effects' vertex and
// pixel programs, unlit, scattering and piercing per vertex, the same in Enhanced): the big clouds round the horizon and
// overhead, each layer of the weather's hat one of the game's models, drawn after the world's water and before its
// other blended surfaces, as the game draws them after its sky. The constants are those the game
// sets from the weather's cloud keyframes and the timecycle (GtaCloudHats.cs); the fog is the sky's (Gta5/sky.hlsl).
//   - Each geometry's effect: three animated density layers (clouds_anim, clouds_animsoft, clouds_altitude) or one
//     (clouds_fast, clouds_soft); faded against the scene's depth (the soft ones, which the world hides) or at the far
//     plane, where only the sky is (clouds_fast, clouds_anim, which the game also keeps to the sky with its stencil);
//     clouds_altitude's layers slide against the camera instead.
//   - Alpha blended over the scene; the target's alpha (the sky's cover) is left as it is.
//   - Under the water's level they're cut away, as the game's PS3 path does; elsewhere the game's water, which writes
//     its depth, hides them there, and the viewer's water doesn't write it.
// Put after Scene/scene.hlsl, Scene/sky_system.hlsl and Gta5/sky.hlsl.

struct CloudHatLayer {
    // gSkyColor, gEastMinusWestColor and gWestColor: the fill from the sky, east less west, and west.
    float4 sky_colour;
    float4 east_minus_west;
    float4 west_colour;
    // gSunDirection, gSunColor, gCloudColor, gAmbientColor, gBounceColor.
    float4 sun_direction;
    float4 sun_colour;
    float4 cloud_colour;
    float4 ambient_colour;
    float4 bounce_colour;
    // gDensityShiftScale: the density's shift and scale, whether there's a depth buffer.
    float4 density_shift_scale;
    // gScatterG_GSquared_PhaseMult_Scale.
    float4 scatter;
    // gPiercingLightPower_Strength_NormalStrength_Thickness.
    float4 piercing;
    // gScaleDiffuseFillAmbient, gWrapLighting_MSAARef, gNearFarQMult.
    float4 scale_diffuse_fill_ambient;
    float4 wrap_lighting;
    float4 near_far_q;
    // gAnimCombine, gAnimSculpt, gAnimBlendWeights: each texture layer's mode and weight.
    float4 anim_combine;
    float4 anim_sculpt;
    float4 anim_blend_weights;
    // gUVOffset: the three texture layers' animated offsets; the second's last two, the altitude layers' scroll.
    float4 uv_offset[2];
    // gCameraPos, with the inverted depth flag in w.
    float4 camera;
    // The material's values: gUVOffset1 and 2; gUVOffset3 and gRescaleUV1; gRescaleUV2 and 3; gSoftParticleRange,
    // gEnvMapAlphaScale and cloudLayerAnimScale1; cloudLayerAnimScale2 and 3.
    float4 uv_offset12;
    float4 uv_offset3_rescale1;
    float4 rescale23;
    float4 soft_range;
    float4 anim_scale23;
    // gWorld: the model's axes and its place, relative to the camera.
    float4 world[4];
    // The effect: animated, soft, infinite, camera scroll (one or nought each).
    float4 effect;
    // The water's level.
    float4 water;
};

ConstantBuffer<CloudHatLayer> hat : register(b0, space3);
// DensitySampler and NormalSampler wrap across and clamp along (wrapping both for clouds_altitude); the detail
// layers wrap both ways.
static const SamplerState hat_sampler = samplers[samplerIndices2[1]];
static const SamplerState hat_detail_sampler = samplers[samplerIndices2[2]];
Texture2D<float4> density_map : register(t3, space3);
Texture2D<float4> normal_map : register(t4, space3);
Texture2D<float4> detail_density_map : register(t5, space3);
Texture2D<float4> detail_normal_map : register(t6, space3);
Texture2D<float4> detail_density2_map : register(t7, space3);
Texture2D<float4> detail_normal2_map : register(t8, space3);
// DepthMapTexture: the scene's depth before the blended surfaces.
Texture2D<float> hat_depth : register(t0, space4);

struct CloudHatIn {
    float3 position : LOC0;
    float3 normal : LOC1;
    // Alpha the cloud's alpha, red how much haze it takes, green its density's combine scale, blue its sculpt adjust.
    float4 colour : LOC2;
    float2 uv : LOC3;
    float4 tangent : LOC4;
};

struct CloudHatVarying {
    float4 position : SV_Position;
    // The eye ray, made unit, and its length.
    float4 eye_ray : LOC0;
    // The normal, tangent and binormal in the world, with the cloud's alpha, density combine scale and sculpt adjust.
    float4 normal : LOC1;
    float4 tangent : LOC2;
    float4 binormal : LOC3;
    float2 uv : LOC4;
    float4 uv23 : LOC5;
    // The view depth (ScreenPos.w).
    float view_depth : LOC6;
    float4 piercing : LOC7;
    float3 scattering : LOC8;
    // The fog and haze: the colour added, and what's left of the cloud's.
    float4 fog : LOC9;
};

// The cloud's fog: the sky's fog along the ray, at least as much as the cloud's haze, then the haze at the far
// plane over it, as one colour added and one scale.
float4 cloud_fog(float3 eye_ray, float haze_alpha)
{
    float4 fog = gta_fog_no_haze(sky.fog, eye_ray);
    fog.w = max(fog.w, haze_alpha);
    float haze = haze_alpha * sky.fog.params[2].w;
    float3 haze_colour = float3(sky.fog.sun.w, sky.fog.atmosphere.w, sky.fog.ground.w);
    return float4(fog.rgb * fog.a * (1.0 - haze) + haze_colour * haze, (1.0 - fog.w) * (1.0 - haze));
}

// Mie scattering: Henyey-Greenstein's phase.
float cloud_mie(float3 view, float3 light)
{
    float cos_theta = dot(view, light);
    float phase = (1.0 + cos_theta * cos_theta) / pow(abs(1.0 + hat.scatter.y - 2.0 * hat.scatter.x * cos_theta), 1.5);
    return phase * hat.scatter.z;
}

// The light partly piercing the cloud.
float4 cloud_piercing_partial(float3 view)
{
    float3 light = hat.sun_direction.xyz;
    float w = pow(saturate(dot(view, light)), hat.piercing.x);
    float3 p = -view;
    return float4(normalize(p - dot(p, light) * light), w);
}

float3 cloud_world(float3 v)
{
    return v.x * hat.world[0].xyz + v.y * hat.world[1].xyz + v.z * hat.world[2].xyz;
}

// Its vertex program (pulled in from the far plane) or its infinite variant (at it).
CloudHatVarying vs_gta_cloud_hat(CloudHatIn inputData)
{
    CloudHatVarying result = (CloudHatVarying)0;
    // The world matrix is relative to the camera, and the view's origin is the camera.
    float3 eye = cloud_world(inputData.position) + hat.world[3].xyz;
    float length_eye = length(eye);
    float4 clip = mul(float4(eye, 1.0), scene.view_projection);
    bool inverted = hat.camera.w != 0.0;
    if (hat.effect.z != 0.0) {
        clip.z = (inverted ? 0.0 : clip.w);
    } else if (clip.w > 0.0) {
        if (inverted) {
            if (clip.z < 0.0) {
                clip.z = 0.1 / clip.w;
            }
        } else if (clip.z > clip.w) {
            clip.z = clip.w - 0.1;
        }
    }
    result.position = clip;
    result.view_depth = clip.w;
    result.fog = cloud_fog(eye, 1.0 - inputData.colour.r);
    float3 view = eye / length_eye;
    result.eye_ray = float4(view, length_eye);

    float3 binormal = cross(inputData.tangent.xyz, inputData.normal) * inputData.tangent.w;
    result.normal = float4(normalize(cloud_world(inputData.normal)), inputData.colour.a);
    result.tangent = float4(normalize(cloud_world(inputData.tangent.xyz)), inputData.colour.g);
    result.binormal = float4(normalize(cloud_world(binormal)), inputData.colour.b);

    float2 rescale1 = hat.uv_offset3_rescale1.zw;
    float2 rescale2 = hat.rescale23.xy;
    float2 rescale3 = hat.rescale23.zw;
    if (hat.effect.w != 0.0) {
        // With the camera's UV scroll: every layer slides against the camera (the first's saturate keeps gUVOffset[0] in the
        // buffer and is nought).
        float2 scroll = hat.uv_offset[1].zw;
        result.uv = inputData.uv * rescale1 + hat.uv_offset12.xy + scroll + saturate(hat.uv_offset[0].xy - 1000.0);
        result.uv23 = float4(inputData.uv * rescale2 + hat.uv_offset12.zw + scroll, inputData.uv * rescale3 + hat.uv_offset3_rescale1.xy + scroll);
    } else {
        result.uv = inputData.uv * rescale1 + hat.uv_offset12.xy + hat.uv_offset[0].xy * hat.soft_range.zw;
        result.uv23 = float4(inputData.uv * rescale2 + hat.uv_offset12.zw + hat.uv_offset[0].zw * hat.anim_scale23.xy,
            inputData.uv * rescale3 + hat.uv_offset3_rescale1.xy + hat.uv_offset[1].xy * hat.anim_scale23.zw);
    }

    result.scattering = cloud_mie(view, hat.sun_direction.xyz) * hat.sun_colour.rgb * hat.scatter.w;
    result.piercing = cloud_piercing_partial(view);
    return result;
}

// LookUpFullNormal.
float3 cloud_normal(Texture2D<float4> map, SamplerState s, float2 uv)
{
    float2 n = map.Sample(s, uv).xy * 2.0 - 1.0;
    return float3(n, sqrt(saturate(1.0 - dot(n, n))));
}

// Its pixel programs (soft, animated, both): the clouds' common pixel program with no lights of its own.
float4 fs_gta_cloud_hat(CloudHatVarying inputData) : SV_Target0
{
    float3 view = inputData.eye_ray.xyz;
    float world_z = view.z * inputData.eye_ray.w + hat.camera.z;

    // The cloud's density and normal (the effect is the same over the draw, so its reads stay in uniform control flow).
    float d1 = density_map.Sample(hat_sampler, inputData.uv).g;
    float3 n1 = cloud_normal(normal_map, hat_sampler, inputData.uv);
    float density = (float)0;
    float3 normal_map_value = (float3)0;
    if (hat.effect.x != 0.0) {
        float d2 = detail_density_map.Sample(hat_detail_sampler, inputData.uv23.xy).g;
        float d3 = detail_density2_map.Sample(hat_detail_sampler, inputData.uv23.zw).g;
        float3 n2 = cloud_normal(detail_normal_map, hat_detail_sampler, inputData.uv23.xy);
        float3 n3 = cloud_normal(detail_normal2_map, hat_detail_sampler, inputData.uv23.zw);
        float3 anim = (1.0 - float3(d1, d2, d3) * float3(d1, d2, d3)) * hat.anim_blend_weights.xyz;
        float3 combine = anim * hat.anim_combine.xyz;
        float3 sculpt = anim * hat.anim_sculpt.xyz;
        float combined = inputData.tangent.a * max(combine.x, max(combine.y, combine.z));
        float sculpted = inputData.binormal.a + sculpt.x + sculpt.y + sculpt.z;
        density = combined - (1.0 - combined) * sculpted;
        normal_map_value = normalize(n1 * combine.x + n2 * combine.y + n3 * combine.z);
    } else {
        density = 1.0 - d1;
        normal_map_value = n1;
    }
    density = saturate((density - hat.density_shift_scale.x) * hat.density_shift_scale.y);
    float alpha = density * inputData.normal.a;
    // Cut away under the water's level.
    alpha = (world_z < hat.water.x ? 0.0 : alpha);

    float3 normal = normal_map_value.x * inputData.tangent.xyz + normal_map_value.y * inputData.binormal.xyz + normal_map_value.z * inputData.normal.xyz;

    if (hat.effect.y != 0.0) {
        // As the game's soft particles take it: the depth made the game's (one at the far plane) and back to a view depth: with the
        // viewer's infinite projection Q is one, so -near Q / (z - Q) is near over the depth, kept so for precision.
        float depth = hat_depth.Load(int3((int2)inputData.position.xy, 0));
        float z_depth = 1.0 - depth;
        float z_view = -hat.near_far_q.w / max(depth, 1e-30);
        float range = hat.soft_range.x;
        float diff = (z_depth >= 1.0 ? range : z_view - inputData.view_depth) / range;
        alpha *= saturate(diff);
    }

    // The clouds' light: the hemispheric fill (on the normal's x, z, y) and wrap lighting.
    float3 hemi = float3(normal.x, normal.z, normal.y);
    float3 fill = hat.west_colour.rgb + saturate(hemi.x * 0.5 + 0.5) * hat.east_minus_west.rgb;
    fill += hat.bounce_colour.rgb * saturate(-hemi.y / 1.25 + 0.25 / 1.25);
    fill += hat.sky_colour.rgb * saturate(hemi.y / 1.75 + 0.75 / 1.75);
    fill *= hat.scale_diffuse_fill_ambient.y;
    float wrap = saturate(dot(normal, hat.sun_direction.xyz) * hat.wrap_lighting.x + hat.wrap_lighting.y);
    float3 diffuse = fill + hat.sun_colour.rgb * wrap * hat.scale_diffuse_fill_ambient.x;

    float thickness = saturate((1.0 - hat.piercing.w) + (1.0 - density) * hat.piercing.w);
    float3 scattering = inputData.scattering * thickness;
    // The light piercing the cloud.
    float pierce_b = saturate(dot(normal, inputData.piercing.xyz)) * hat.piercing.z;
    float pierce_c = lerp(pierce_b * inputData.piercing.w, inputData.piercing.w, inputData.piercing.w);
    float3 piercing = pierce_c * thickness * hat.sun_colour.rgb * hat.piercing.y;

    float3 colour = hat.cloud_colour.rgb * (diffuse + hat.ambient_colour.rgb * hat.scale_diffuse_fill_ambient.z);
    colour += scattering + piercing;
    colour = colour * inputData.fog.a + inputData.fog.rgb;
    return float4(colour, alpha);
}
