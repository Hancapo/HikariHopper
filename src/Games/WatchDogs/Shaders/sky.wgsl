@group(1) @binding(0) var sky_wrap: sampler;
// The clouds' lower and upper layers, overhead and round the horizon.
@group(1) @binding(1) var cloud_dome_lower: texture_2d<f32>;
@group(1) @binding(2) var cloud_dome_upper: texture_2d<f32>;
@group(1) @binding(3) var cloud_ring_lower: texture_2d<f32>;
@group(1) @binding(4) var cloud_ring_upper: texture_2d<f32>;
@group(1) @binding(5) var moon_map: texture_2d<f32>;
@group(1) @binding(6) var water_map: texture_2d<f32>;
@group(1) @binding(7) var halo_map: texture_2d<f32>;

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
    let energy = colour.w * wd_light.parameters.x * fade * (1.0 - wd_fog_factor(-ray));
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

// The height of the dome the clouds overhead lie on, by how far out they are: the engine's spline, before its scale.
const WD_DOME = array<f32, 6>(0.2, 0.18, 0.11, 0.04, 0.01, 0.0);
const WD_DOME_AT = array<f32, 6>(-0.5, 0.0, 0.5, 0.8, 1.0, 1.5);

fn wd_dome_height(r: f32) -> f32 {
    let i = select(select(1u, 2u, r >= 0.5), 3u, r >= 0.8);
    let t = (r - WD_DOME_AT[i]) / (WD_DOME_AT[i + 1u] - WD_DOME_AT[i]);
    let a = WD_DOME[i - 1u];
    let b = WD_DOME[i];
    let c = WD_DOME[i + 1u];
    let d = WD_DOME[i + 2u];
    let bend = 2.0 * a - 5.0 * b + 4.0 * c - d + (3.0 * b - a - 3.0 * c + d) * t;
    return (b + 0.5 * t * (c - a + t * bend)) * wd_light.cloud_shape.x + wd_light.cloud_shape.y - 0.01;
}

// CloudLayer.fx's lighting of a shape's two layers, premultiplied, with what shows through in alpha.
fn wd_cloud_layers(lower_sample: vec4f, upper_sample: vec4f, local: vec3f, intensity: f32, power: f32) -> vec4f {
    let sun = wd_light.sun_hour.xyz;
    let border_scatter = pow(saturate(dot(normalize(sun - local), sun)), power);
    let scatter = border_scatter * border_scatter * border_scatter * border_scatter * 2.0;
    let gap = 1.0 - lower_sample.a;
    let border = saturate(gap * gap * 3.0) * border_scatter * 2.0 * wd_light.cloud_border.rgb;
    let lower = srgb_to_linear(lower_sample.rgb) * (wd_light.cloud_ambient.rgb + scatter * wd_light.cloud_lower.rgb + border);
    let upper = srgb_to_linear(upper_sample.rgb) * (wd_light.cloud_ambient.rgb + scatter * wd_light.cloud_upper.rgb + border);
    let horizon = saturate((local.z - wd_light.cloud_fade.x) * wd_light.cloud_fade.y);
    let alpha = saturate(lower_sample.a + upper_sample.a) * horizon;
    return vec4f(mix(upper, lower, lower_sample.a) * intensity * alpha, 1.0 - alpha);
}

// The clouds over the dome: a shallow dome of them overhead, then a ring round the horizon. How fast the wind takes them
// is approximate.
fn wd_clouds(ray: vec3f, dome: vec3f, lod: f32) -> vec3f {
    let wind = vec2f(wd_light.parameters.w * 0.002, 0.0);
    let across = max(length(ray.xy), 0.0001);
    let slope = ray.z / across;
    var colour = dome;
    if (slope > 0.0) {
        // Where the ray meets the dome, inside its rim.
        var near = 0.0;
        var far = 1.0;
        for (var i = 0; i < 10; i++) {
            let middle = 0.5 * (near + far);
            if (wd_dome_height(middle) > middle * slope) { near = middle; } else { far = middle; }
        }
        let above = wd_dome_height(near) - near * slope;
        let below = far * slope - wd_dome_height(far);
        let r = clamp(mix(near, far, above / max(above + below, 0.000001)), 0.0, 1.0);
        let xy = ray.xy / across * r;
        let uv = vec2f(xy.x, -xy.y) * 0.5 + 0.5;
        // Finer mips overhead than towards the rim, where the dome is seen edge on.
        let mip = lod + clamp(log2(0.35 / max(ray.z, 0.01)), 0.0, 5.0);
        let tiling = wd_light.cloud_dome;
        let rim = saturate((slope - 0.02) * 25.0);
        let layers = wd_cloud_layers(
            textureSampleLevel(cloud_dome_lower, sky_wrap, (uv + wind * tiling.z) * tiling.x, mip),
            textureSampleLevel(cloud_dome_upper, sky_wrap, (uv + wind * tiling.w) * tiling.y, mip),
            vec3f(xy, r * slope), wd_light.cloud_ambient.w, wd_light.cloud_upper.w);
        colour = mix(colour, colour * layers.a + layers.rgb, rim);
    }
    // The ring is a cylinder one across and one high before its scale.
    let v = (slope - wd_light.cloud_shape.w + 0.01) / max(wd_light.cloud_shape.z, 0.001);
    if (v > 0.0 && v < 1.0) {
        let uv = vec2f(atan2(ray.y, ray.x) * 0.15915494, clamp(v, 0.002, 0.998));
        let tiling = wd_light.cloud_ring;
        let layers = wd_cloud_layers(
            textureSampleLevel(cloud_ring_lower, sky_wrap, (uv + wind * tiling.z) * vec2f(tiling.x, 1.0), lod),
            textureSampleLevel(cloud_ring_upper, sky_wrap, (uv + wind * tiling.w) * vec2f(tiling.y, 1.0), lod),
            vec3f(ray.xy / across, slope), wd_light.cloud_lower.w, wd_light.cloud_border.w);
        colour = colour * layers.a + layers.rgb;
    }
    return colour;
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
    return vec4f(wd_clouds(ray, wd_sky_colour(ray) + wd_celestial(ray), 0.0), 1.0);
}

struct SkyMapVertex {
    @builtin(position) position: vec4f,
    @location(0) uv: vec2f,
};

@vertex
fn vs_sky_map(@builtin(vertex_index) index: u32) -> SkyMapVertex {
    let corner = vec2f(f32((index << 1u) & 2u), f32(index & 2u));
    return SkyMapVertex(vec4f(corner * 2.0 - 1.0, 0.0, 1.0), vec2f(corner.x, 1.0 - corner.y));
}

// What the world reflects, before its exposure: its sky and clouds in the map's right half, and in its left, below the
// horizon, a grey ground in the hour's light, as the game's map has its streets there.
@fragment
fn fs_sky_map(input: SkyMapVertex) -> @location(0) vec4f {
    let upper = input.uv.x >= 0.5;
    var p = vec2f(select((0.25 - input.uv.x) * 4.0, (input.uv.x - 0.75) * 4.0, upper), (0.5 - input.uv.y) * 2.0);
    p /= max(length(p), 1.0);
    let q = dot(p, p);
    if (!upper) {
        let sun = wd_light.sun_front.rgb * max(wd_light.sun_hour.z, 0.0);
        return vec4f((sun + wd_light.ambient_sky.rgb) * 0.12, 1.0);
    }
    let ray = vec3f(2.0 * p, 1.0 - q) / (1.0 + q);
    return vec4f(wd_clouds(ray, wd_sky_colour(ray), 3.0) / max(wd_light.parameters.x, 0.0001), 1.0);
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
    let sky = wd_clouds(reflected, wd_sky_colour(reflected), 2.0);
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
    // The plane ends short of the horizon: the sky just above it takes over before that.
    let fogged = mix(colour, wd_fog_colour(ray), wd_fog_factor(input.ray));
    let edge = wd_sky_colour(vec3f(ray.xy, 0.0));
    return vec4f(mix(fogged, edge, smoothstep(2500.0, 9000.0, distance)), 1.0);
}
