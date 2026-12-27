// GTA V's fog, as the game works it out (checked against Enhanced's shaders): the height fog along a ray
// from the camera, the haze past it, and their colour, towards the sun and the
// moon, of the atmosphere and of the ground. The sky takes it without the haze; the world with it:
// its opaque surfaces by the world's fog pass (Gta5/world_fog_pass.hlsl, as the game's depth effects
// pass), its water and blended surfaces in their own shaders (Gta5/world_fog.hlsl). The constants are
// the game's (GtaSky.Fog).

struct GtaFog {
    // globalFogParams: the fog's start and end; the haze's density (negated), alpha and the horizon tint's scale over
    // the fog's end, the ground fog's density at the camera (negated); the haze's start, the ground fog's alpha and its
    // height falloff, the haze at the far clip; where the sun is and the power its glow in the fog falls off by; the
    // moon's.
    float4 params[5];
    // The fog's colours: towards the sun, the atmosphere, the ground (with the haze's red, green and blue in w),
    // towards the moon.
    float4 sun;
    float4 atmosphere;
    float4 ground;
    float4 moon;
};

// The height fog along a ray from the camera, and how far into the fog it goes.
float2 gta_ground_fog(GtaFog fog, float3 ray)
{
    float full = length(ray);
    float dist = max(0.0, full - fog.params[0].x);
    float delta_z = ray.z * (dist / max(full, 1e-6));
    // Held to what a float can raise e to, looking far down through a thin fog; and its limit, one, where the falloff
    // is all but nought.
    float t = max(fog.params[2].z * delta_z, -80.0);
    float along = (abs(delta_z) > 0.01 && abs(t) > 1e-4 ? (1.0 - exp(-t)) / t : 1.0);
    float value = min(1.0, fog.params[1].w * dist * along);
    return float2(1.0 - saturate(exp(value)), dist);
}

// The fog's colour along a ray from the camera, and how much of it there is; the haze by its scale.
float4 gta_fog(GtaFog fog, float3 ray, float haze_scale)
{
    float2 ground = gta_ground_fog(fog, ray);
    float amount = ground.x * fog.params[2].y;
    float3 d = normalize(ray);
    float moon_amount = pow(saturate(dot(d, fog.params[4].xyz)), fog.params[4].w);
    float sun_amount = pow(saturate(dot(d, fog.params[3].xyz)), fog.params[3].w);
    // The haze where the ground fog isn't, so they don't double up.
    float haze_blend = haze_scale * fog.params[1].y * (1.0 - amount);
    float haze = haze_blend * (1.0 - exp(fog.params[1].x * max(0.0, ground.y - fog.params[2].x)));
    float atmosphere_blend = 1.0 - exp(-fog.params[1].z * ground.y);
    float3 atmosphere = lerp(lerp(fog.atmosphere.rgb, fog.moon.rgb, moon_amount), fog.sun.rgb, sun_amount);
    float3 haze_colour = float3(fog.sun.w, fog.atmosphere.w, fog.ground.w);
    float3 colour = lerp(lerp(fog.ground.rgb, atmosphere, atmosphere_blend), haze_colour, haze_blend);
    return float4(colour, saturate(haze + amount));
}

// How much of a ray from the camera the fog takes, height fog and haze (CalcFogData's alpha), as the coronas and the
// distant lights fade by it.
float gta_fog_amount(GtaFog fog, float3 ray)
{
    float2 ground = gta_ground_fog(fog, ray);
    float amount = ground.x * fog.params[2].y;
    float haze = (1.0 - amount) * fog.params[1].y * (1.0 - exp(fog.params[1].x * max(0.0, ground.y - fog.params[2].x)));
    return saturate(amount + haze);
}

// The fog without its haze, as the sky takes it.
float4 gta_fog_no_haze(GtaFog fog, float3 ray)
{
    return gta_fog(fog, ray, 0.0);
}
