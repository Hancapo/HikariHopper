// The frame's depth in tiles, each its farthest pixel's, read back for the world's placements hidden behind what's drawn
// to be left out of the frames after (World/WorldOcclusion.cs). Reversed depth: the farthest is the least, the sky nought.

struct DepthTiles {
    // The frame's size, how many tiles across and down, and the pixels a tile is across.
    size: vec2u,
    tiles: vec2u,
    pixels: u32,
}

@group(0) @binding(0) var frame_depth: texture_depth_2d;
@group(0) @binding(1) var<uniform> grid: DepthTiles;
@group(0) @binding(2) var<storage, read_write> farthest: array<f32>;

@compute @workgroup_size(8, 8)
fn cs_depth_tiles(@builtin(global_invocation_id) tile: vec3u) {
    if (any(tile.xy >= grid.tiles)) {
        return;
    }
    let first = tile.xy * grid.pixels;
    let end = min(first + grid.pixels, grid.size);
    var least = 1.0;
    for (var y = first.y; y < end.y; y++) {
        for (var x = first.x; x < end.x; x++) {
            least = min(least, textureLoad(frame_depth, vec2u(x, y), 0));
        }
    }
    farthest[tile.y * grid.tiles.x + tile.x] = least;
}
