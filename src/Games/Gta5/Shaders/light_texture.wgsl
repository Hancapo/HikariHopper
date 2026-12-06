// A GTA V light's projected texture into its layer of the light textures (ViewportRenderer.LightTextures): drawn over the
// whole layer, the texture stretched to it and read at the mip its size wants.
@group(0) @binding(0) var source: texture_2d<f32>;
@group(0) @binding(1) var source_sampler: sampler;

struct LightTextureVarying {
    @builtin(position) position: vec4f,
    @location(0) uv: vec2f,
};

@vertex
fn vs_light_texture(@builtin(vertex_index) vertex: u32) -> LightTextureVarying {
    // One triangle over the layer.
    let uv = vec2f(f32((vertex << 1u) & 2u), f32(vertex & 2u));
    var out: LightTextureVarying;
    out.position = vec4f(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
    out.uv = uv;
    return out;
}

@fragment
fn fs_light_texture(in: LightTextureVarying) -> @location(0) vec4f {
    return textureSample(source, source_sampler, in.uv);
}
