@group(1) @binding(0) var sky_wrap: sampler;
@group(1) @binding(1) var cloud_ring: texture_2d<f32>;
@group(1) @binding(2) var cloud_plane: texture_2d<f32>;
@group(1) @binding(3) var moon_map: texture_2d<f32>;
@group(1) @binding(4) var water_map: texture_2d<f32>;
@group(1) @binding(5) var halo_map: texture_2d<f32>;

struct HaloVertex {
    @builtin(position) position: vec4f,
    @location(0) uv: vec2f,
    @location(1) colour: vec3f,
};

@vertex
fn vs_halo(@builtin(vertex_index) index: u32, @location(0) point: vec4f, @location(1) direction: vec4f,
           @location(2) colour: vec4f, @location(3) size: vec4f) -> HaloVertex {
    let ray = scene.eye.xyz - point.xyz;
    let distance = length(ray);
    let facing = dot(direction.xyz, ray) / max(distance, 0.001);
    if (distance >= point.w || distance < 0.2 || facing < direction.w ||
        (size.w > 0.5 && wd_switched_on(point.xyz, vec4f(1.0, 0.0, 0.0, 0.0)) == 0.0)) {
        return HaloVertex(vec4f(2.0, 2.0, 2.0, 1.0), vec2f(0.0), vec3f(0.0));
    }
    let uv = vec2f(f32(index & 1u), f32(index >> 1u));
    // Bring the sprite just clear of its lamp housing. Depth still hides it behind intervening surfaces.
    let centre = point.xyz - scene.origin.xyz + ray * (0.12 / distance);
    let offset = (uv * 2.0 - 1.0) * size.xy * (1.0 + distance * 0.025);
    let vertex = centre + scene.right.xyz * offset.x + scene.up.xyz * offset.y;
    let fade = saturate((point.w - distance) / max(size.z, 0.001)) * smoothstep(direction.w, direction.w + 0.1, facing);
    let energy = colour.w * wd_light.parameters.x * fade * (1.0 - wd_fog_factor(distance, point.z));
    return HaloVertex(scene.view_projection * vec4f(vertex, 1.0), uv, colour.rgb * energy);
}

@fragment
fn fs_halo(input: HaloVertex) -> @location(0) vec4f {
    return vec4f(textureSample(halo_map, sky_wrap, input.uv).rgb * input.colour, 0.0);
}

struct SkyVertex {
    @builtin(position) position: vec4f,
    @location(0) ray: vec3f,
};

@vertex
fn vs_sky(@builtin(vertex_index) index: u32) -> SkyVertex {
    let p = vec2f(f32((index << 1u) & 2u), f32(index & 2u)) * 2.0 - 1.0;
    let ray = scene.forward.xyz + (scene.right.xyz * p.x * scene.projection.x + scene.up.xyz * p.y) * scene.projection.y;
    return SkyVertex(vec4f(p, 0.0, 1.0), ray);
}

// CloudLayer's two shapes. Project the ring around the horizon and the plane above the eye.
fn wd_clouds(ray: vec3f, dome: vec3f, lod: f32) -> vec3f {
    let time = wd_light.parameters.w;
    let azimuth = atan2(ray.y, ray.x) * 0.15915494;
    let ring_uv = vec2f(azimuth + time * 0.00012, clamp(0.94 * ray.z, 0.005, 0.995));
    let plane_uv = ray.xy * 0.28 / max(ray.z, 0.08) + vec2f(0.001, -0.0004) * time;
    let ring = textureSampleLevel(cloud_ring, sky_wrap, ring_uv, lod);
    let plane = textureSampleLevel(cloud_plane, sky_wrap, plane_uv, lod + 1.0);
    let altitude = smoothstep(0.22, 0.65, ray.z);
    let lower = ring.a * (1.0 - altitude);
    let upper = smoothstep(0.52, 1.0, plane.a) * altitude * 0.58;
    let density = saturate(lower + upper);
    let scattering = pow(saturate(dot(ray, wd_light.sun_hour.xyz)), 150.0);
    let rim = 3.0 * density * (1.0 - density);
    let tint = wd_light.cloud_ambient.rgb + wd_light.cloud_border.rgb * scattering * rim;
    let intensity = mix(wd_light.cloud_ambient.w, wd_light.cloud_border.w, altitude);
    let cloud = srgb_to_linear(mix(ring.rgb, plane.rgb, altitude)) * tint * intensity * 0.24;
    return mix(dome, cloud, density * smoothstep(0.015, 0.24, ray.z) * 0.72);
}

fn wd_celestial(ray: vec3f) -> vec3f {
    let sun = wd_light.sun_hour.xyz;
    let moon = wd_light.moon_night.xyz;
    let radius = length(ray - sun);
    let disc = 1.0 - smoothstep(0.009, 0.012, radius);
    let halo = 0.15 * exp(-radius * 12.0) + 0.65 * exp(-radius * 62.0);
    let tint = mix(vec3f(1.0, 0.4, 0.12), vec3f(1.0, 0.95, 0.85), smoothstep(0.0, 0.45, sun.z));
    var light = tint * (disc + halo) * wd_light.sprites.x * smoothstep(-0.02, 0.05, sun.z);
    if (dot(ray, moon) > 0.99) {
        let right = normalize(cross(moon, vec3f(0, 0, 1)));
        let uv = vec2f(dot(ray, right), dot(ray, cross(moon, right))) * 10.0 + 0.5;
        let sprite = textureSampleLevel(moon_map, sky_wrap, clamp(uv, vec2f(0.002), vec2f(0.998)), 2.0);
        light += srgb_to_linear(sprite.rgb) * sprite.a * wd_light.sprites.y * wd_light.moon_night.w;
    }
    return light;
}

@fragment
fn fs_sky(input: SkyVertex) -> @location(0) vec4f {
    let ray = normalize(input.ray);
    let dome = wd_sky_colour(ray) + wd_celestial(ray);
    let sky = wd_clouds(ray, dome, 0.0);
    let haze = 1.0 - smoothstep(-0.04, 0.17, ray.z);
    return vec4f(mix(sky, wd_fog_colour(ray), haze * 0.75), 1.0);
}

// InfiniteWaterSystem.fWaterLevel in windy_city.game.xml. Draw over the opaque scene after copying
// its colour and depth, so banks and piers can appear in the reflection.
@vertex
fn vs_water(@builtin(vertex_index) index: u32) -> SkyVertex {
    let corners = array<vec2f, 6>(vec2f(-1, -1), vec2f(1, -1), vec2f(1, 1),
        vec2f(-1, -1), vec2f(1, 1), vec2f(-1, 1));
    let point = vec3f(scene.eye.xy + corners[index] * 12000.0, 59.0);
    return SkyVertex(scene.view_projection * vec4f(point - scene.origin.xyz, 1.0), point - scene.eye.xyz);
}

@fragment
fn fs_water(input: SkyVertex) -> @location(0) vec4f {
    if (input.ray.z >= 0.0) { discard; }
    let xy = input.ray.xy + scene.eye.xy;
    let distance = length(input.ray);
    let ray = input.ray / distance;
    // DriverWater combines three scrolling normal samples with a larger wave in the other direction.
    let uv = xy.yx * 0.06;
    let speed = wd_light.parameters.w * 0.55;
    let lod = max(0.0, log2(distance * 0.045));
    let a = textureSampleLevel(water_map, sky_wrap, uv + vec2f(0.001, 0.03) * speed, lod).ag;
    let b = textureSampleLevel(water_map, sky_wrap, uv + vec2f(0.0015, -0.03) * speed, lod).ag;
    let c = textureSampleLevel(water_map, sky_wrap, uv + vec2f(0.03, 0.0) * speed, lod).ag;
    let swell = textureSampleLevel(water_map, sky_wrap, uv.yx * 0.2 + vec2f(0.005, 0.0) * speed, max(0.0, lod - 2.0)).ag;
    let slope = ((a + b + c - 1.5) * 0.09 + (swell - 0.5) * 0.12) * (1.0 - smoothstep(65.0, 460.0, distance));
    let normal = normalize(vec3f(slope.yx, 1.0));
    let reflected = reflect(ray, normal);
    let sky = mix(wd_fog_colour(reflected), wd_clouds(reflected, wd_sky_colour(reflected), 2.0), smoothstep(0.0, 0.48, reflected.z));
    let fresnel = 0.025 + 0.975 * pow(1.0 - saturate(-dot(ray, normal)), 5.0);
    let water = wd_light.ambient_sky.rgb * vec3f(0.08, 0.29, 0.32) * wd_light.parameters.x;
    let glint = pow(saturate(dot(reflected, light.sun_direction.xyz)), 600.0);
    let point = input.ray + (scene.eye.xyz - scene.origin.xyz);
    let reflection = water_scene_reflection(point, vec3f(0.0, 0.0, 1.0), reflected, sky);
    let pixel = vec2i(input.position.xy);
    let depth = max(0.0, water_view_distance(water_depth_at(pixel)) - water_view_distance(input.position.z));
    let offset = vec2i(slope * min(depth, 2.0) * 40.0);
    let bed = select(pixel, pixel + offset, water_depth_at(pixel + offset) < input.position.z);
    let absorption = exp(-depth * vec3f(1.6, 0.85, 0.65));
    let base = mix(water, water_background_at(bed), absorption);
    let colour = mix(base, reflection, fresnel) + glint * wd_light.sun_front.rgb * wd_light.parameters.x;
    let fog = mix(wd_fog_factor(distance, 59.0), 1.0, smoothstep(1000.0, 4200.0, distance));
    return vec4f(mix(colour, wd_fog_colour(ray), fog), 1.0);
}
