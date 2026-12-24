// The light probes' colours at the hour (lightprobesupdate.fx's ProcessProbe): what the sky and the sun bounce towards
// each probe, what the sky lights it with itself and the static lights' own light, along the probe's four directions.
// Works through the volumes listed, each a slot of the source and of the atlases (WatchDogsLightProbes.cs).

struct WdRelight {
    // The sky's light in spherical harmonics (constant, y, z, x), a colour each: what lights the probes and what bounces.
    sky_direct: array<vec4f, 3>,
    sky_bounce: array<vec4f, 3>,
    // The sun's or the moon's, the way towards it, and the scale of it all.
    sun_bounce: array<vec4f, 3>,
    sun_direction: vec4f,
    // The static lights' multiplier.
    parameters: vec4f,
};

// 64 bytes a probe: its transfer as signed halves over 1024, its static light as unsigned halves over 8192, its sky
// visibility as unsigned halves over 32767.
@group(0) @binding(0) var<uniform> relight: WdRelight;
@group(0) @binding(1) var<storage, read> probe_source: array<u32>;
@group(0) @binding(2) var<storage, read> relit_slots: array<u32>;
@group(0) @binding(3) var probe_red_out: texture_storage_3d<rgba16float, write>;
@group(0) @binding(4) var probe_green_out: texture_storage_3d<rgba16float, write>;
@group(0) @binding(5) var probe_blue_out: texture_storage_3d<rgba16float, write>;

const WD_GRID = vec3u(24u, 24u, 20u);
const WD_ATLAS_ACROSS: u32 = 10u;

fn wd_signed(word: u32) -> vec4f {
    let a = bitcast<vec2i>(vec2u(probe_source[word], probe_source[word + 1u]));
    return vec4f(vec4i(extractBits(a.x, 0u, 16u), extractBits(a.x, 16u, 16u), extractBits(a.y, 0u, 16u), extractBits(a.y, 16u, 16u)));
}

fn wd_unsigned(word: u32) -> vec4f {
    let a = vec2u(probe_source[word], probe_source[word + 1u]);
    return vec4f(vec4u(a.x & 0xffffu, a.x >> 16u, a.y & 0xffffu, a.y >> 16u));
}

fn wd_projected(light: array<vec4f, 3>, onto: vec4f) -> vec3f {
    return max(vec3f(dot(light[0], onto), dot(light[1], onto), dot(light[2], onto)), vec3f(0.0));
}

@compute @workgroup_size(4, 4, 4)
fn cs_relight(@builtin(global_invocation_id) id: vec3u) {
    let slot = relit_slots[id.z / WD_GRID.z];
    let place = vec3u(id.xy, id.z % WD_GRID.z);
    let word = (slot * WD_GRID.x * WD_GRID.y * WD_GRID.z + (place.z * WD_GRID.y + place.y) * WD_GRID.x + place.x) * 16u;
    // The probe's directions in spherical harmonics.
    let directions = array<vec4f, 4>(
        vec4f(0.282095, -0.345495, 0.282095, -0.199471), vec4f(0.282095, 0.345495, 0.282095, -0.199471),
        vec4f(0.282095, 0.0, 0.282095, 0.398943), vec4f(0.282095, 0.0, -0.488603, 0.0));
    let visibility = wd_unsigned(word + 14u) / 32767.0;
    var colours: array<vec3f, 4>;
    for (var i = 0u; i < 4u; i++) {
        let transfer = wd_signed(word + i * 2u) / 1024.0;
        // The sun's bounce kept to the way the light mostly comes from.
        let along = transfer.wyz / max(length(transfer.wyz), 0.000001);
        let tightness = pow(max(dot(relight.sun_direction.xyz, along), 0.0), 4.0);
        colours[i] = wd_projected(relight.sky_bounce, transfer) + wd_projected(relight.sun_bounce, transfer) * tightness
            + wd_projected(relight.sky_direct, directions[i]) * visibility[i];
    }
    let still = relight.parameters.x / 8192.0;
    let scale = relight.sun_direction.w;
    let last = colours[3];
    let texel = vec3i(place + vec3u(slot % WD_ATLAS_ACROSS, slot / WD_ATLAS_ACROSS, 0u) * WD_GRID);
    textureStore(probe_red_out, texel, (vec4f(colours[0], last.r) + wd_unsigned(word + 8u) * still) * scale);
    textureStore(probe_green_out, texel, (vec4f(colours[1], last.g) + wd_unsigned(word + 10u) * still) * scale);
    textureStore(probe_blue_out, texel, (vec4f(colours[2], last.b) + wd_unsigned(word + 12u) * still) * scale);
}
