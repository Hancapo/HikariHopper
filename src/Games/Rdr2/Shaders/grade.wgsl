// Red Dead Redemption 2's grading of its world's frame in Post/tonemap.wgsl (rdr2/tonemap, while its world is shown):
// its gradient filter before the exposure, as its PS_Composite has it, the HDR colour times a colour blended down the
// screen from the timecycle's top, middle and bottom bands (rdr2_gradient). It is graded after its tone map as
// PS_Composite grades it (Rdr2Grading.cs): the colour to the display's sRGB (the game's own transform, not GTA V's
// gamma); the scotopic shift, the colour's scotopic luminance (from its XYZ: Y (1.33 (1 + (Y + Z) / X) - 1.68)) times
// the timecycle's scotopic colour and intensity, mixed in by saturate(0.04 / (L + 0.04) scale + bias) for the scene's
// luminance L before its exposure; then its levels table and its weather's, each a 16 by 16 by 16 table read as the game
// reads it. Put after Post/tonemap.wgsl.

// Its constants (Rdr2Lighting.Grading.cs): the scotopic colour and its intensity; the scotopic weight's scale and bias;
// the gradient filter's top colour and one less twice the top-middle midpoint, its middle colour and where it sits, its
// bottom colour and one less twice the middle-bottom midpoint, and one over one less where the middle sits and one
// over where it sits (Rdr2Gradient).
struct Rdr2Grade {
    scotopic: vec4f,
    scotopic_weight: vec4f,
    gradient_top: vec4f,
    gradient_middle: vec4f,
    gradient_bottom: vec4f,
    gradient_extra: vec4f,
};
@group(1) @binding(4) var<uniform> rdr2_grade: Rdr2Grade;
@group(1) @binding(5) var rdr2_levels: texture_2d<f32>;
@group(1) @binding(6) var rdr2_weather: texture_2d<f32>;

// A colour through one of RDR2's tables: blue picks the two slices either side, red across and green down each.
fn rdr2_table(table: texture_2d<f32>, colour: vec3f) -> vec3f {
    let c = saturate(colour);
    let slice = floor(c.b * 14.9999);
    let along = c.b * 15.0 - slice;
    let at = vec2f(slice * 0.0625 + c.r * 0.058594 + 0.001953, c.g * 0.9375 + 0.03125);
    let below = textureSampleLevel(table, bloom_sampler, at, 0.0).rgb;
    let above = textureSampleLevel(table, bloom_sampler, at + vec2f(0.0625, 0.0), 0.0).rgb;
    return mix(below, above, along);
}

// RDR2's gradient filter at a height down the screen (0 at its top, 1 at its bottom), as PS_Composite works it out: the
// top colour blended into the middle's from the top-middle midpoint, the middle's into the bottom's from the
// middle-bottom midpoint, then those two blended by the height.
fn rdr2_gradient(y: f32) -> vec3f {
    let g = rdr2_grade;
    let upper = saturate(saturate(y * g.gradient_extra.y) + g.gradient_top.w);
    let lower = saturate(saturate(saturate(y - g.gradient_middle.w) * g.gradient_extra.x) - g.gradient_bottom.w);
    return mix(mix(g.gradient_top.rgb, g.gradient_middle.rgb, upper), mix(g.gradient_middle.rgb, g.gradient_bottom.rgb, lower), y);
}

// RDR2's display colour for a tone-mapped one, at the scene's luminance before its exposure, as the window takes it.
fn rdr2_display(mapped: vec3f, luminance: f32) -> vec3f {
    var display = linear_to_srgb(saturate(mapped));
    let x = max(dot(display, vec3f(0.5149, 0.3244, 0.1607)), 0.01);
    let y = max(dot(display, vec3f(0.2654, 0.6704, 0.0642)), 0.0);
    let z = max(dot(display, vec3f(0.0248, 0.1248, 0.8504)), 0.0);
    let scotopic = y * (1.33 * (1.0 + (y + z) / x) - 1.68);
    let night = saturate(scotopic * rdr2_grade.scotopic.rgb * rdr2_grade.scotopic.w);
    let weight = saturate(0.04 / (luminance + 0.04) * rdr2_grade.scotopic_weight.x + rdr2_grade.scotopic_weight.y);
    display = mix(display, night, weight);
    display = rdr2_table(rdr2_levels, display);
    display = rdr2_table(rdr2_weather, display);
    return srgb_to_linear(display);
}

// The gradient filter, at a height down the screen.
fn grade_filter(y: f32) -> vec3f {
    return rdr2_gradient(y);
}

// The display colour for a tone-mapped one, from the scene's HDR colour.
fn grade(mapped: vec3f, hdr: vec3f) -> vec3f {
    return rdr2_display(mapped, dot(hdr, vec3f(0.3, 0.59, 0.11)));
}
