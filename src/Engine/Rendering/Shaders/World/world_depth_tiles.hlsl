// The frame's depth in tiles, each its farthest pixel's, read back for the world's placements hidden behind what's drawn
// to be left out of the frames after (World/WorldOcclusion.cs). Reversed depth: the farthest is the least, the sky nought.

struct DepthTiles {
    // The frame's size, how many tiles across and down, and the pixels a tile is across.
    uint2 size;
    uint2 tiles;
    uint pixels;
};

Texture2D<float> frame_depth : register(t0, space1);
ConstantBuffer<DepthTiles> grid : register(b1, space1);
RWByteAddressBuffer farthest : register(u2, space1);

[numthreads(8, 8, 1)]
void cs_depth_tiles(uint3 tile : SV_DispatchThreadID)
{
    if (any(tile.xy >= grid.tiles)) {
        return;
    }
    uint2 first = tile.xy * grid.pixels;
    uint2 end = min(first + grid.pixels, grid.size);
    float least = 1.0;
    for (uint y = first.y; y < end.y; y++) {
        for (uint x = first.x; x < end.x; x++) {
            least = min(least, frame_depth.Load(int3(uint2(x, y), 0)));
        }
    }
    farthest.Store<float>((tile.y * grid.tiles.x + tile.x) * 4, least);
}
