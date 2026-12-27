// Drawables' HDR colour to the display, as GTA V's post-process does it: the exposure Post/exposure.wgsl works out
// (PS_CalculateExposure's, eased over the frames towards what the frame's mean luminance asks for), the bloom (Post/bloom.wgsl)
// added as PS_Composite adds it, then PS_Composite's filmic curve (Hable's, visualsettings.dat's bright and dark settings, blended by the exposure) scaled so its white
// point is one. The game's colour correction, shift and desaturation are neutral in clear weather. Then its gamma:
// the game raises the colour to its Gamma itself (one over 2.2 at the brightness slider's middle) for a plain 8-bit
// target. Its dither is the window's, once the frame is done (Post/present.wgsl). The HDR target holds premultiplied colour and coverage, so
// this is blended over what is already drawn (the backdrop) where there is a drawable; past its edges, its glow is
// added over the backdrop.
// A game may grade the frame its own way (GameLighting.ToneMapModule): the module ends with the file that says how, its
// grade_filter before the exposure and its grade after the tone map; the engine's, Post/grade_none.wgsl, grades nothing.
// Scene and the colour helpers come from Scene/scene.wgsl, the light from Scene/light.wgsl.

@group(1) @binding(0) var hdr_texture: texture_2d<f32>;
@group(1) @binding(1) var<storage, read> frame_mean: array<f32, 4>;
@group(1) @binding(2) var bloom_texture: texture_2d<f32>;
@group(1) @binding(3) var bloom_sampler: sampler;

// For a grade that adds the bloom itself: the frame's at the pixel, exposed; and where the pixel is, 0 to 1.
var<private> grade_bloom: vec3f;
var<private> grade_uv: vec2f;

@vertex
fn vs_tonemap(@builtin(vertex_index) index: u32) -> @builtin(position) vec4f {
    let corner = vec2f(f32((index << 1u) & 2u), f32(index & 2u));
    return vec4f(corner * 2.0 - 1.0, 0.0, 1.0);
}

// PS_Composite's gamma: the tone-mapped colour raised to its Gamma, as the game writes it.
fn game_gamma(mapped: vec3f) -> vec3f {
    return pow(mapped, vec3f(light.filmic_bright1.w));
}

// The game's display colour for the frame, which goes to the window in sRGB: the window encodes what it's given with
// the sRGB curve, so it's given the colour that curve turns into the game's.
fn to_target(display: vec3f) -> vec3f {
    return srgb_to_linear(display);
}

// f(x) = (x(Ax + CB) + DE) / (x(Ax + B) + DF) - E/F, with p0 = (A, B, C, D) and p1 = (E, F, W).
fn filmic(x: vec3f, p0: vec4f, p1: vec4f) -> vec3f {
    return (x * (p0.x * x + p0.z * p0.y) + p0.w * p1.x) / (x * (p0.x * x + p0.y) + p0.w * p1.y) - p1.x / p1.y;
}

@fragment
fn fs_tonemap(@builtin(position) frag: vec4f) -> @location(0) vec4f {
    // The exposure Post/exposure.wgsl eased towards the frame's.
    let stops = frame_mean[1];
    let t = filmic_blend(stops);
    let p0 = mix(light.filmic_bright0, light.filmic_dark0, t);
    let p1 = mix(light.filmic_bright1, light.filmic_dark1, t);
    let white = filmic(vec3f(p1.z), p0, p1).x;
    let exposure = exp2(stops);
    // PS_Composite: the bloom, which the bright pass exposed, back to the scene's light, a quarter of it times the
    // timecycle's intensity.
    let window_size = scene.viewport.xy;
    let uv = frag.xy / window_size;
    let bloom = textureSampleLevel(bloom_texture, bloom_sampler, uv, 0.0).rgb / exposure * 0.25 * light.bloom.y;
    grade_bloom = bloom * exposure;
    grade_uv = uv;
    // Past the drawable, its glow alone, added over the backdrop; where there is no glow either, the backdrop as is.
    let glow = saturate(filmic(bloom * exposure, p0, p1) / white);
    // The HDR target at the window's size is read pixel for pixel. At another render scale it is read across the
    // pixel and each read tone-mapped before they are averaged, so highlights don't blow up as they shrink: two by two
    // reads when it is larger (supersampled; at twice the size, each of its pixels once), one bilinear read when smaller.
    // A read between its pixels tone-maps the four around it and blends those, rather than blend the HDR colour first.
    let size = vec2f(textureDimensions(hdr_texture));
    // The grade's filter before the exposure, at this pixel's height.
    let gradient = grade_filter(uv.y);
    var result = vec4f(0.0);
    if (all(abs(size - window_size) < vec2f(0.5))) {
        result = composite(textureLoad(hdr_texture, vec2i(frag.xy), 0), bloom, glow, exposure, p0, p1, white, gradient);
    } else {
        let n = select(1, 2, size.x > window_size.x + 0.5);
        for (var y = 0; y < n; y++) {
            for (var x = 0; x < n; x++) {
                let at = (floor(frag.xy) + (vec2f(f32(x), f32(y)) + 0.5) / f32(n)) / window_size;
                result += composite_between(at * size, bloom, glow, exposure, p0, p1, white, gradient);
            }
        }
        result /= f32(n * n);
    }
    if (all(result == vec4f(0.0))) {
        discard;
    }
    return faded(result);
}

// A drawable let through by scene.void_colour.a, for its bones over it to stand out: as much of it as that in what the
// eye sees, dark or bright, where the blend over the backdrop is of light. Exact over the void, and near it elsewhere.
fn faded(result: vec4f) -> vec4f {
    let share = scene.void_colour.a;
    if (share >= 1.0 || result.a <= 0.0) {
        return result;
    }
    let behind = scene.void_colour.rgb;
    let shown = srgb_to_linear(mix(linear_to_srgb(behind), linear_to_srgb(saturate(result.rgb / result.a)), share));
    return vec4f(max(shown - behind * (1.0 - share), vec3f(0.0)) * result.a, result.a * share);
}

// The HDR target at a point between its pixels (in its pixels, from its corner): the four pixels around it, each
// tone-mapped, blended by how near the point is to each, as a bilinear read would blend them.
fn composite_between(place: vec2f, bloom: vec3f, glow: vec3f, exposure: f32, p0: vec4f, p1: vec4f, white: f32, gradient: vec3f) -> vec4f {
    let last = vec2i(textureDimensions(hdr_texture)) - 1;
    let centred = place - 0.5;
    let corner = vec2i(floor(centred));
    let weight = centred - floor(centred);
    var sum = vec4f(0.0);
    for (var y = 0; y < 2; y++) {
        for (var x = 0; x < 2; x++) {
            let texel = clamp(corner + vec2i(x, y), vec2i(0), last);
            let w = select(1.0 - weight.x, weight.x, x == 1) * select(1.0 - weight.y, weight.y, y == 1);
            if (w > 0.0) {
                sum += w * composite(textureLoad(hdr_texture, texel, 0), bloom, glow, exposure, p0, p1, white, gradient);
            }
        }
    }
    return sum;
}

// One read of the HDR target, tone-mapped and premultiplied by its coverage over the backdrop, with the glow over the
// part of it the drawable doesn't cover. The grade's filter multiplies the colour before its exposure.
fn composite(stored: vec4f, bloom: vec3f, glow: vec3f, exposure: f32, p0: vec4f, p1: vec4f, white: f32, gradient: vec3f) -> vec4f {
    let coverage = stored.a;
    if (coverage <= 0.0) {
        return vec4f(to_target(game_gamma(glow)), 0.0);
    }
    let hdr = max(stored.rgb / coverage, vec3f(0.0));
    // PS_Composite keeps the scene and its bloom to half-float range, then exposes it.
    let exposed = min(hdr + bloom, vec3f(65504.0)) * gradient * exposure;
    let mapped = saturate(filmic(exposed, p0, p1) / white);
    return vec4f(grade(mapped, hdr) * coverage + to_target(game_gamma(glow)) * (1.0 - coverage), coverage);
}
