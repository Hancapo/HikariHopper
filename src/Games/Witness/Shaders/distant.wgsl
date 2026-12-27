// A cluster seen from afar: its light is in its vertices' colours.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let light = input.colour.rgb * (0.2 + 0.8 * input.colour.a);
    return vec4f(light * light * 16.0, 1.0);
}
