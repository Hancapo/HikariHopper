// GTA V's trees, as the game's tree shaders draw them (checked against Enhanced's): what their vertex shaders do to a vertex in its model's space, before its placement's
// matrix, for the main view (Gta5/surface.hlsl) and the sun's shadow (Gta5/shadow_masked.hlsl, Gta5/world_shadow.hlsl). Standalone: the
// material's tree settings, the camera's axes and the placement's are passed in.
//   - trees_lod2's billboards (VS_PropFoliageDeferredLod2): each corner of a quad is stored at its middle, with where it
//     is on the quad in the first UV set; the quad is spread across the camera (or upright and turned to it, as TEXCOORD3.x
//     says) by treeLod2Params times its own size (TEXCOORD2), then turned back by the placement's matrix, which places it
//     again. trees_lod2's middle is turned back with it, so, as in the game, a placement leaves the middle unturned and
//     scales it twice; trees_lod2d's (the drawables' LODs) is turned by the placement first, and the scale taken out. The
//     cascades' version (VS_Cascade_PropFoliageLod2) spreads it across the sun's view, pushed away from the sun by 0.3 of
//     its width.
//   - The cards turned to the camera (VS_PropFoliageDeferred of the _camera_facing and _camera_aligned shaders): _camera_facing turns the card's model X, Z and Y to the
//     camera's right, up and back; _camera_aligned keeps it upright, turned about the vertical towards the camera. The
//     cascades leave the cards as they are, pushed along the sun's back by ShadowFacingOffset (VS_Cascade_Micromovments).

// The axes of the view a tree is drawn for: right, up and back (towards the viewer), as the game's inverse view rows.
struct TreeView {
    float3 right;
    float3 up;
    float3 back;
};

TreeView MakeTreeView(float3 right, float3 up, float3 back)
{
    TreeView value = { right, up, back };
    return value;
}

struct TreeVertex {
    float3 position;
    float3 normal;
    // The UV set the diffuse map is read on: the billboards' second, the others' first.
    float2 uv;
};

// The Material's tree settings (Gta5/surface.hlsl): program (1 foliage, 2 lod, 3 billboard), alignment (1 facing, 2 aligned),
// AlphaScale, AlphaTest; UseTreeNormals, SelfShadowing, ShadowFalloff; treeLod2Params.xy, ShadowFacingOffset, whether the
// billboards are trees_lod2d's; treeLod2Normal.
struct TreeSettings {
    float4 tree;
    float4 shade;
    float4 size;
    float4 lod2_normal;
};

TreeSettings MakeTreeSettings(float4 tree, float4 shade, float4 size, float4 lod2_normal)
{
    TreeSettings value = { tree, shade, size, lod2_normal };
    return value;
}

uint tree_program(TreeSettings settings)
{
    return uint(settings.tree.x + 0.5);
}

// normalize(cross(v, (0, 0, -1))), the game's way across a view kept upright; straight up or down it has none, and the
// view's right stands in.
float3 tree_across(float3 v, float3 fallback)
{
    float3 across = float3(-v.y, v.x, 0.0);
    float length2 = dot(across, across);
    return (length2 > 1e-12 ? across * rsqrt(length2) : fallback);
}

float3 tree_billboard(TreeSettings settings, float3 middle, float2 size, float2 corner, float alignment, float3x3 axes, TreeView view, bool cascade);

// A tree's vertex in its model's space for the main view. tangent and uv2 carry the billboards' size and alignment, uv1
// and uv2.x the cards' centre from the vertex (DrawableScene's VertexReader); axes are the placement's rotation's columns
// (identity in the model viewer).
TreeVertex tree_vertex(TreeSettings settings, float3 position, float3 normal, float4 tangent, float2 uv0, float2 uv1, float2 uv2, float3x3 axes, TreeView view)
{
    TreeVertex result = (TreeVertex)0;
    result.position = position;
    result.normal = normal;
    result.uv = uv0;
    uint program = tree_program(settings);
    if (program == 3u) {
        result.position = tree_billboard(settings, position, tangent.xy, uv0, uv2.x, axes, view, false);
        result.normal = lerp(settings.lod2_normal.xyz, normalize(normal), settings.shade.x);
        result.uv = uv1;
    } else if (program == 1u && settings.tree.y > 0.5) {
        // The cards: the model's offset from the card's centre, its Z up made the game's (x, -z, y), along the
        // view's rows, back at the centre.
        float3x3 rows = (float3x3)0;
        if (settings.tree.y < 1.5) {
            rows = float3x3(view.right, -view.up, view.back);
        } else {
            rows = float3x3(tree_across(view.back, view.right), float3(0.0, 0.0, -1.0), tree_across(view.right, view.back));
        }
        float3 towards = float3(uv1, uv2.x);
        float3 offset = -towards;
        result.position = mul(float3(offset.x, -offset.z, offset.y), rows) + position + towards;
        result.normal = mul(float3(normal.x, -normal.z, normal.y), rows);
    }
    return result;
}

// A billboard's corner: its middle, plus where it is on the quad across the view (or upright, as alignment says), by
// treeLod2Params and its size; in the cascades, by the same and pushed away from the sun by 0.3 of its width. Then turned
// back by the placement's matrix (dot with each axis), which its matrix applies again. trees_lod2d's middle is turned by
// the placement's matrix with its diagonal unscaled first, as the game's, and the scale taken out after; its cascades
// turn back by that matrix too.
float3 tree_billboard(TreeSettings settings, float3 middle, float2 size, float2 corner, float alignment, float3x3 axes, TreeView view, bool cascade)
{
    float2 extent = settings.size.xy * size;
    float2 uvs = (corner - 0.5) * extent;
    float3 across = lerp(view.right, tree_across(view.back, view.right), alignment);
    float3 down = lerp(-view.up, float3(0.0, 0.0, -1.0), alignment);
    float3 offset = uvs.x * across + uvs.y * down;
    if (cascade) {
        offset -= 0.3 * extent.x * view.back;
    }
    if (settings.size.w > 0.5) {
        // The placement's scale across and up: its axes' lengths, as the entity's scaleXY and scaleZ.
        float3 unscale = float3((float2)(1.0 / max(length(axes[0]), 1e-6)), 1.0 / max(length(axes[2]), 1e-6));
        float3x3 turned = axes;
        turned[0].x *= unscale.x;
        turned[1].y *= unscale.y;
        turned[2].z *= unscale.z;
        offset += mul(middle, turned);
        float3x3 back = axes;
        if (cascade) {
            back = turned;
        }
        return float3(dot(offset, back[0]), dot(offset, back[1]), dot(offset, back[2])) * unscale;
    }
    offset += middle;
    return float3(dot(offset, axes[0]), dot(offset, axes[1]), dot(offset, axes[2]));
}

// A tree's vertex in its model's space for the sun's shadow, seen along view (the sun's): the billboards spread across it,
// the cards as they are, pushed along its back by ShadowFacingOffset; the rest as they are.
TreeVertex tree_caster(TreeSettings settings, float3 position, float4 tangent, float2 uv0, float2 uv1, float2 uv2, float3x3 axes, TreeView view)
{
    TreeVertex result = (TreeVertex)0;
    result.position = position;
    result.normal = float3(0.0, 0.0, 1.0);
    result.uv = uv0;
    uint program = tree_program(settings);
    if (program == 3u) {
        result.position = tree_billboard(settings, position, tangent.xy, uv0, uv2.x, axes, view, true);
        result.uv = uv1;
    } else if (program == 1u && settings.tree.y > 0.5) {
        result.position = position + view.back * settings.size.z;
    }
    return result;
}

// The sun's view's axes from a cascade's matrix: its clip X and Y rows across, its Z row (depth grows away from the
// sun) behind.
TreeView tree_shadow_view(float4x4 transformMatrix)
{
    TreeView view = (TreeView)0;
    view.right = normalize(float3(transformMatrix[0].x, transformMatrix[1].x, transformMatrix[2].x));
    view.up = normalize(float3(transformMatrix[0].y, transformMatrix[1].y, transformMatrix[2].y));
    view.back = -normalize(float3(transformMatrix[0].z, transformMatrix[1].z, transformMatrix[2].z));
    return view;
}

// The game's sub-sampled alpha dither, as Enhanced's _SubSampleAlpha tree programs read it without their TAA's frame
// offset: a 3x3 pattern over the frame's pixels, a pixel dropped where its value is above the coverage.
float tree_dither(float2 pixel)
{
    float pattern[9] = { 0.9, 0.2, 0.5, 0.3, 0.6, 0.7, 0.4, 0.8, 0.1 };
    uint2 cell = (uint2)(max(pixel, (float2)0.0)) % (uint2)3u;
    return pattern[cell.x + 3u * cell.y];
}

// The cascades' alpha test for cut-outs (PS_CascadeShadows_texture): the diffuse alpha less 90/255, kept from the
// cascades' cut-out reference, (128 - 90)/255: with no sub-sampled alpha, a cut-out casts where at least about half of
// it covers.
bool cut_out_casts(float alpha)
{
    return alpha - 90.0 / 255.0 >= (128.0 - 90.0) / 255.0;
}

// The cascades' alpha test for trees (PS_CascadeShadows_texture with its tree boost): twice the diffuse alpha, less
// 90/255, kept from nought.
bool tree_casts(float alpha)
{
    return alpha * 2.0 - 90.0 / 255.0 >= 0.0;
}
