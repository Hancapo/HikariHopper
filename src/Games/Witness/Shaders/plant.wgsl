// A plant swaying in the wind, by its vertices' red, at the same distance offset its middle.
fn witness_vertex(position: vec3f, colour: vec4f, middle: vec3f) -> vec3f {
    let phase = dot(middle.xy + scene.origin.xy, witness.wind.xy) + 0.096 * witness.wind.w;
    let sway = witness_wave(phase) * 4.0 - 1.0;
    let offset = position - middle;
    let reach = length(offset);
    let moved = offset - vec3f(sway * colour.r * witness.wind.xy, 0.0);
    if (reach <= 0.0 || witness.sun.w < 0.5) {
        return position;
    }
    return middle + normalize(moved) * reach;
}
