// What The Witness' surfaces, sky and water share: the frame's values, the lights baked onto its entities, and the fog.
// Put after Scene/light.wgsl, whose group it adds to.

struct WitnessFrame {
    // The fog's colour, and where it starts.
    fog: vec4f,
    // Its colour towards the sun, and its density.
    fog_sun: vec4f,
    // The sky's colour overhead, and how fast it turns into the fog's.
    fog_sky: vec4f,
    // The sun's colour, and one in a world.
    sun: vec4f,
    // What a surface without a lightmap is lit with, and what the viewer's own frame is scaled by.
    default_light: vec4f,
    // Where the island's colour map lies: its scale across and down, then its offset.
    colour_map: vec4f,
    // The wind, and the time in seconds.
    wind: vec4f,
    // How much of the light probe shows, and one over its own mean.
    probe: vec4f,
};

// The lightmap of one placement: where it is in its atlas, in texels; its layer, what it's scaled by, and which atlas
// (none at 0, the compressed one at 1, the plain one at 2); and the colour given to the entity, alpha its own light,
// used where the second w is one.
struct WitnessPlacement {
    rect: vec4f,
    atlas: vec4f,
    colour: vec4f,
};

@group(2) @binding(26) var<uniform> witness: WitnessFrame;
@group(2) @binding(27) var witness_lightmaps: texture_2d_array<f32>;
@group(2) @binding(28) var witness_small_lightmaps: texture_2d_array<f32>;
@group(2) @binding(29) var<storage, read> witness_placements: array<WitnessPlacement>;
@group(2) @binding(30) var witness_colour_map: texture_2d<f32>;
@group(2) @binding(31) var witness_probe: texture_cube<f32>;

fn witness_decode(texel: vec4f) -> vec3f {
    let light = texel.rgb * (0.15 + 0.85 * texel.a);
    return light * light;
}

// The light baked at a point of a placement's lightmap, filtered within its own rectangle.
fn witness_baked(placement: WitnessPlacement, uv: vec2f) -> vec3f {
    if (placement.atlas.z < 0.5) {
        return witness.default_light.rgb;
    }
    let texel = placement.rect.xy + clamp(uv * placement.rect.zw, vec2f(0.5), max(placement.rect.zw - 0.5, vec2f(0.5)));
    let layer = i32(placement.atlas.x);
    if (placement.atlas.z < 1.5) {
        let at = texel / vec2f(textureDimensions(witness_lightmaps));
        return witness_decode(textureSampleLevel(witness_lightmaps, reflection_sampler, at, layer, 0.0)) * placement.atlas.y;
    }
    let at = texel / vec2f(textureDimensions(witness_small_lightmaps));
    return witness_decode(textureSampleLevel(witness_small_lightmaps, reflection_sampler, at, layer, 0.0)) * placement.atlas.y;
}

// The same without a sampler, for the vertex stage.
fn witness_baked_vertex(placement: WitnessPlacement, uv: vec2f) -> vec3f {
    if (placement.atlas.z < 0.5) {
        return witness.default_light.rgb;
    }
    let centred = clamp(uv * placement.rect.zw - 0.5, vec2f(0.0), max(placement.rect.zw - 1.0, vec2f(0.0)));
    let corner = floor(centred);
    let part = centred - corner;
    let layer = i32(placement.atlas.x);
    var sum = vec4f(0.0);
    for (var i = 0; i < 4; i++) {
        let step = vec2f(f32(i & 1), f32(i >> 1u));
        let at = vec2i(placement.rect.xy + min(corner + step, placement.rect.zw - 1.0));
        let weight = mix(1.0 - part, part, step);
        if (placement.atlas.z < 1.5) {
            sum += textureLoad(witness_lightmaps, at, layer, 0) * weight.x * weight.y;
        } else {
            sum += textureLoad(witness_small_lightmaps, at, layer, 0) * weight.x * weight.y;
        }
    }
    return witness_decode(sum) * placement.atlas.y;
}

fn witness_sun() -> vec3f {
    return light.sun_direction.xyz;
}

// The fog between the camera and a point: its light, and how much of what's behind it shows. None in the viewer.
fn witness_fog(point: vec3f) -> vec4f {
    if (witness.sun.w < 0.5) {
        return vec4f(0.0, 0.0, 0.0, 1.0);
    }
    let ray = point - scene.eye.xyz;
    let distance = length(ray);
    let thickness = max(0.0, distance - witness.fog.w) * witness.fog_sun.w;
    let through = exp2(-thickness * thickness);
    let towards = pow(saturate(dot(ray / max(distance, 1e-4), witness_sun())), 8.0);
    return vec4f(mix(witness.fog.rgb, witness.fog_sun.rgb, towards) * (1.0 - through), through);
}

// The sky in a direction, without the sun's disc.
fn witness_sky(ray: vec3f) -> vec3f {
    let towards = pow(saturate(dot(ray, witness_sun())), 8.0);
    let low = mix(witness.fog_sky.rgb, witness.fog.rgb, pow(saturate(1.0 - ray.z), witness.fog_sky.w));
    return mix(low, witness.fog_sun.rgb, towards);
}

// The wind's wave, back and forth between -1 and 1 or 0 and 1.
fn witness_wave(phase: f32) -> f32 {
    let t = abs(fract(phase + 0.5) * 2.0 - 1.0);
    return t * t * (3.0 - 2.0 * t);
}
