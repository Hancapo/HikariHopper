// The self-shadow softened as Enhanced's directional light softens the G-buffer's before it multiplies the sun by it
// (PS_directional_standard): a pixel's own and those of the pixels two to its left, right, above and below, averaged,
// each of those four only where its depth is within 0.2% of the pixel's, on the same surface. HikariHopper shades the
// terrain as it draws it, with no G-buffer to read the neighbours from, so the terrain works theirs out where they lie
// on the surface, two pixels off along the screen's derivatives (Gta5/terrain.wgsl's shade_terrain).

// Where neighbour i is, in pixels from the one shaded.
fn soft_self_shadow_offset(i: i32) -> vec2f {
    switch i {
        case 0: { return vec2f(-2.0, 0.0); }
        case 1: { return vec2f(2.0, 0.0); }
        case 2: { return vec2f(0.0, -2.0); }
        default: { return vec2f(0.0, 2.0); }
    }
}

// Whether a neighbour as far from the eye as `depth` is on the surface of a pixel `centre` away, as the light pass
// tells: its depth within 0.2% of the pixel's.
fn soft_self_shadow_takes(centre: f32, depth: f32) -> bool {
    return abs(depth - centre) < centre * 0.002;
}

// The pixel's self-shadow averaged with those of the neighbours on its surface; `depths` are how far each is from the
// eye, `centre` how far the pixel is.
fn soft_self_shadow(own: f32, centre: f32, neighbours: array<f32, 4>, depths: array<f32, 4>) -> f32 {
    var sum = own;
    var count = 1.0;
    for (var i = 0; i < 4; i++) {
        if (soft_self_shadow_takes(centre, depths[i])) {
            sum += neighbours[i];
            count += 1.0;
        }
    }
    return sum / count;
}
