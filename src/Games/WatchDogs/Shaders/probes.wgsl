// Watch Dogs' ambient light (lightprobes.inc.fx, lightprobes.fx): its light probes around the camera, a window of fine
// volumes within one of coarse ones, and past them the probe the game takes for everywhere else.
// Put after light.wgsl and atmosphere.wgsl.

struct WdProbes {
    // The windows' corners in the world, the fine one's and the coarse one's.
    corners: vec4f,
    // Whether a world's probes light it, rather than a model.
    parameters: vec4f,
    // The probe for everywhere else, along the four directions.
    elsewhere: array<vec4f, 4>,
    // The fine window's cells, then the coarse one's: the slot in the atlases (below nought for none), and the height of
    // the volume's floor and its depth.
    cells: array<vec4f, 106>,
};

// The first three directions' colours, the fourth's in the alphas.
@group(2) @binding(19) var probe_red: texture_3d<f32>;
@group(2) @binding(20) var probe_green: texture_3d<f32>;
@group(2) @binding(21) var probe_blue: texture_3d<f32>;
@group(2) @binding(22) var<uniform> wd_probes: WdProbes;

struct WdProbe {
    red: vec4f,
    green: vec4f,
    blue: vec4f,
};

fn wd_mix_probes(a: WdProbe, b: WdProbe, t: f32) -> WdProbe {
    return WdProbe(mix(a.red, b.red, t), mix(a.green, b.green, t), mix(a.blue, b.blue, t));
}

// EvaluateLightProbeColour: the colours of the directions the normal faces.
fn wd_probe_light(probe: WdProbe, normal: vec3f) -> vec3f {
    let weights = saturate(vec4f(
        dot(normal, vec3f(-0.408248, -0.707107, 0.5773503)), dot(normal, vec3f(-0.408248, 0.707107, 0.5773503)),
        dot(normal, vec3f(0.816497, 0.0, 0.5773503)), -normal.z));
    let sum = weights.x * probe.red.rgb + weights.y * probe.green.rgb + weights.z * probe.blue.rgb
        + weights.w * vec3f(probe.red.a, probe.green.a, probe.blue.a);
    return sum / max(weights.x + weights.y + weights.z + weights.w, 0.0001);
}

// The probe a volume has at a point, and how much of it to take: none past its top, over whose last 30 m it fades out.
fn wd_volume_probe(cell: vec4f, corner: vec2f, size: f32, point: vec3f, normal: vec3f) -> vec4f {
    // Sampled off the surface along its normal, so a wall takes the light in front of it; never downwards near or below the
    // eye, where the probes under a floor are.
    let within = (point.xy - corner) / size;
    let nudge = normal.xy * (0.3 / 23.0) * saturate((0.5 - abs(within - 0.5)) * 500.0);
    let xy = (saturate(within + nudge) + 0.5 / 24.0) * (23.0 / 24.0);
    let bias = mix(1.0, -1.0, saturate((point.z - scene.eye.z) * 0.5 + 0.5));
    let lift = (normal.z + bias) / (1.0 + abs(bias)) * 0.2;
    // Sixteen even layers of 3.5 m, then three that spread out to the top.
    let height = clamp(point.z - cell.y, 0.0, cell.z);
    let spread = max(cell.z - 56.0, 0.001);
    let layer = min(height / 3.5, 16.0) + pow(saturate((height - 56.0) / spread), 0.625) * 3.0;
    let z = clamp(layer + lift, 0.0, 19.0) + 0.5;
    let slot = u32(cell.x);
    let texel = vec3f(xy * 24.0 + vec2f(vec2u(slot % 10u, slot / 10u) * 24u), z);
    return vec4f(texel / vec3f(240.0, 264.0, 20.0), saturate((cell.y + cell.z - point.z) / 30.0));
}

fn wd_probe_at(uvw: vec3f) -> WdProbe {
    return WdProbe(textureSampleLevel(probe_red, reflection_sampler, uvw, 0.0),
        textureSampleLevel(probe_green, reflection_sampler, uvw, 0.0),
        textureSampleLevel(probe_blue, reflection_sampler, uvw, 0.0));
}

// The probes at a point: the fine window's, fading into the coarse one's, fading into everywhere else's.
fn wd_probe(point: vec3f, normal: vec3f) -> WdProbe {
    let other = wd_probes.elsewhere;
    var probe = WdProbe(vec4f(other[0].rgb, other[3].r), vec4f(other[1].rgb, other[3].g), vec4f(other[2].rgb, other[3].b));
    let fine = (point.xy - wd_probes.corners.xy) / 128.0;
    var fine_cell = vec4f(-1.0);
    var fine_weight = 0.0;
    if (all(fine >= vec2f(0.0)) && all(fine < vec2f(5.0))) {
        let at = vec2u(fine);
        fine_cell = wd_probes.cells[at.y * 5u + at.x];
        let edge = min(min(fine.x, fine.y), min(5.0 - fine.x, 5.0 - fine.y));
        fine_weight = select(0.0, saturate(edge * 8.0), fine_cell.x >= 0.0);
    }
    let coarse = (point.xy - wd_probes.corners.zw) / 256.0;
    if (fine_weight < 1.0 && all(coarse >= vec2f(0.0)) && all(coarse < vec2f(9.0))) {
        let at = vec2u(coarse);
        let cell = wd_probes.cells[25u + at.y * 9u + at.x];
        if (cell.x >= 0.0) {
            let place = wd_volume_probe(cell, wd_probes.corners.zw + vec2f(at) * 256.0, 256.0, point, normal);
            let edge = min(min(coarse.x, coarse.y), min(9.0 - coarse.x, 9.0 - coarse.y));
            probe = wd_mix_probes(probe, wd_probe_at(place.xyz), place.w * saturate(edge * 4.0));
        }
    }
    if (fine_weight > 0.0) {
        let place = wd_volume_probe(fine_cell, wd_probes.corners.xy + floor(fine) * 128.0, 128.0, point, normal);
        probe = wd_mix_probes(probe, wd_probe_at(place.xyz), place.w * fine_weight);
    }
    return probe;
}

// Ambient.inc.fx's EvaluateAmbientSkyLight, high contrast: what lights a model in the viewer, which has no probes.
fn wd_ambient_sky_light(normal: vec3f, upper: vec3f, lower: vec3f) -> vec3f {
    var weights = normal.z * vec2f(0.5, -0.5) + vec2f(0.5, 0.5);
    weights *= weights;
    return upper * weights.x + lower * weights.y;
}

// The ambient light on a surface facing the normal, leaning a little towards what the eye sees reflected.
fn wd_ambient(normal: vec3f, to_camera: vec3f, relative: vec3f) -> vec3f {
    if (wd_probes.parameters.x < 0.5) {
        return wd_ambient_sky_light(normal, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb);
    }
    let leaning = normalize(mix(normal, reflect(-to_camera, normal), 0.25));
    return wd_probe_light(wd_probe(relative + scene.origin.xyz, normal), leaning);
}
