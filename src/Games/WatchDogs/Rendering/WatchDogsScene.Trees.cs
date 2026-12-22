using System.Numerics;
using CommonFury.Numerics;
using DogsFury.Models;
using HikariHopper.Rendering;

namespace HikariHopper.Games.WatchDogs;

internal static partial class WatchDogsScene
{
    public static DrawableScene ReadTree(string name, RealTreeFile tree, Func<string, byte[]?> files, WatchDogsShaderFiles shaders)
    {
        var box = new Aabb3(tree.BoundsMin, tree.BoundsMax);
        var plain = new HashSet<string>();
        WatchDogsSurface Surface(string path) => ReadMaterial(path, files(path), shaders, plain, (tree.BoundsMin, tree.BoundsMax), ported: true);
        WatchDogsSurface[] materials = [Surface(tree.TrunkMaterial), Surface(tree.LeafMaterial)];
        const int Sides = 6;
        int trunk = tree.Joints.Length * (Sides + 1);
        if (trunk > ushort.MaxValue || tree.Leaves.Length > ushort.MaxValue / 4)
            throw new NotSupportedException("Tree exceeds the mesh index range.");
        var built = new SceneGeometry(trunk + tree.Leaves.Length * 4, tree.Joints.Length * Sides * 6 + tree.Leaves.Length * 6);
        var parts = new List<SurfacePart>();
        var indices = new List<ushort>();
        void Quad(int a, int b, int c, int d)
        {
            indices.Add((ushort)a);
            indices.Add((ushort)b);
            indices.Add((ushort)c);
            indices.Add((ushort)a);
            indices.Add((ushort)c);
            indices.Add((ushort)d);
        }

        // Transport a radial direction along the branch so the rings do not twist at a change of axis.
        var radial = new Vector3[tree.Joints.Length];
        for (int i = 0; i < tree.Joints.Length; i++)
        {
            TreeJoint joint = tree.Joints[i];
            int parent = joint.Parent;
            Vector3 segment = parent < 0 ? Vector3.Zero : joint.Position - tree.Joints[parent].Position;
            Vector3 axis = Normalized(joint.Direction, Vector3.UnitZ);
            Vector3 previous = parent < 0 ? Vector3.UnitX : radial[parent];
            Vector3 side = Vector3.Cross(axis, previous);
            if (side.LengthSquared() < 1e-6f)
                side = Vector3.Cross(axis, Math.Abs(axis.Z) > .9f ? Vector3.UnitY : Vector3.UnitZ);
            side = Vector3.Normalize(side);
            radial[i] = Vector3.Cross(side, axis);
            uint colour = SurfaceVertex.Pack(new(joint.Occlusion, joint.TextureBlend, 0, 1));
            for (int j = 0; j <= Sides; j++)
            {
                float u = (float)j / Sides;
                var (sin, cos) = MathF.SinCos(MathF.Tau * u);
                Vector3 normal = cos * radial[i] + sin * side;
                Vector3 position = joint.Position + normal * joint.Radius;
                Vector2 layerU = joint.UOffset + u * joint.URepeats;
                // The trunk shader's binormal runs along the branch.
                built.Add(new SurfaceVertex(position - box.Center, normal, new Vector4(Vector3.Cross(axis, normal), -1),
                    new Vector2(layerU.X, joint.V.X), new Vector2(layerU.Y, joint.V.Y), uint.MaxValue, colour));
                if (j == Sides || segment.LengthSquared() < 1e-8f)
                    continue;
                int a = parent * (Sides + 1) + j, b = i * (Sides + 1) + j;
                Quad(a, a + 1, b + 1, b);
            }
        }
        AddPart(built, parts, [.. indices], 0, trunk, 0, 0, true, ScenePasses.Main | ScenePasses.Shadow, clockwise: false);

        indices.Clear();
        foreach (TreeLeaf leaf in tree.Leaves)
        {
            int first = built.VertexCount - trunk;
            uint colour = 0xFF00FFFF | (uint)(Math.Clamp(leaf.Variation, 0, 1) * 255) << 16;
            Vector3 normal = Normalized(leaf.Center - box.Center, Vector3.UnitZ);
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = i switch { 0 => leaf.First, 1 => leaf.Second, 2 => -leaf.First, _ => -leaf.Second };
                built.Add(new SurfaceVertex(leaf.Center + corner - box.Center, normal, new Vector4(1, 0, 0, 1),
                    tree.TexCoords[4 * leaf.Tile + i], new Vector2(leaf.Center.X, leaf.Center.Y), uint.MaxValue, colour,
                    new Vector2(0, leaf.Center.Z)));
            }
            Quad(first, first + 1, first + 2, first + 3);
        }
        AddPart(built, parts, [.. indices], trunk, tree.Leaves.Length * 4, 1, 0, true, ScenePasses.Main, clockwise: false);
        return Finished(name, box, box.Center, built, parts, materials, []);
    }
}
