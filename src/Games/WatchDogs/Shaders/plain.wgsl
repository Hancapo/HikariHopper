// Diffuse fallback for world surfaces and models without a matching material program.
fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let texel = textureSample(wd_t0, wd_sampler, input.uvs.xy);
    var albedo = texel.rgb;
    // The atlas reserves its highest alpha values for elements with baked colours.
    if (input.building_tint.w > 0.5 && texel.a * 255.0 < 246.5) {
        let mask = saturate((texel.a * 255.0 - 16.0) / 222.0);
        albedo *= mix(input.colour.rgb * 2.0, input.building_tint.rgb, mask);
    }
    let normal = normalize(input.normal);
    let sun = max(dot(normal, light.sun_direction.xyz), 0.0) * wd_sun_shadow(input.relative, normal);
    let ambient = wd_ambient_sky_light(normal, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb);
    let local = wd_local_light(normal, wd_to_camera(input.relative), albedo, vec3f(0.0), 1.0, 0.0);
    return vec4f((albedo * (ambient + sun * wd_light.sun_front.rgb) + local) * wd_light.parameters.x, 1.0);
}
