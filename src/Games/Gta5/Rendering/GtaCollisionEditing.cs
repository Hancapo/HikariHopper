using System.Numerics;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Bounds;
using FiveFury.Drawables;
using FiveFury.Yft;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// Changes what a GTA V drawable or fragment collides with. A shape changed is another in place of the file's, which
/// stays as it was, so undoing puts back exactly what was there; what the file works out from its shapes (the boxes round
/// them, a fragment's masses) follows.
/// </summary>
internal sealed class GtaCollisionEditing : CollisionEditing
{
    private const float Least = .01f, UsualMargin = .04f;

    // Every material the game has, by name.
    private static readonly (string Name, BoundMaterialType Type)[] Catalogue =
        [.. BoundMaterialLibrary.Default.Entries.Keys.Select(type => (Name: CollisionMesh.Name(type), type)).OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)];

    private static readonly string[] Names = [.. Catalogue.Select(entry => entry.Name)];

    private readonly string name;
    private readonly Drawable? drawable;
    private readonly PhysicsLod? physics;
    private readonly Skeleton? skeleton;
    private readonly GameTarget target;
    private readonly Matrix4x4 placed;
    private readonly Vector3 origin;

    /// <summary>A drawable's own collision, where the drawable is placed.</summary>
    public GtaCollisionEditing(string name, Drawable drawable, GameTarget target, Matrix4x4 placed, Vector3 origin) =>
        (this.name, this.drawable, this.target, this.placed, this.origin) = (name, drawable, target, placed, origin);

    /// <summary>A fragment's, from its physics.</summary>
    public GtaCollisionEditing(string name, PhysicsLod physics, Skeleton? skeleton, GameTarget target, Vector3 origin) =>
        (this.name, this.physics, this.skeleton, this.target, this.origin, placed) = (name, physics, skeleton, target, origin, Matrix4x4.Identity);

    public override IReadOnlyList<string> Materials => Names;

    public override IReadOnlyList<ShapeKind> Kinds { get; } = [ShapeKind.Box, ShapeKind.Sphere, ShapeKind.Capsule, ShapeKind.Cylinder, ShapeKind.Disc];

    // The shapes as they were last drawn, each where it was then, by the file's: one that hasn't changed isn't drawn again,
    // and one that's only moved is moved.
    private Dictionary<Bound, (Matrix4x4 At, SceneShape Shape)> drawn = [], drawing = [];

    // A mesh being stretched by a drag, by how much about its middle, and the size it comes to: the file's is as it was.
    private (Bound Mesh, Matrix4x4 By, Vector3 Size)? stretched;

    public override SceneCollision Read()
    {
        drawing = [];
        SceneCollision collision = physics is not null ? GtaCollisions.Of(name, physics, skeleton, origin, Draw) ?? SceneCollision.Loose(name, [], origin)
            : drawable!.Bound is { } bound ? GtaCollisions.Of(name, bound, placed, origin, Draw) : SceneCollision.Loose(name, [], origin);
        drawn = drawing;
        collision.Editing = this;
        return collision;
    }

    private SceneShape Draw(Bound bound, Matrix4x4 at)
    {
        if (!drawn.TryGetValue(bound, out (Matrix4x4 At, SceneShape Shape) before) && !drawing.TryGetValue(bound, out before))
            before = (at, GtaCollisions.ShapeOf(bound, at, placed, origin));
        drawing[bound] = before;
        Matrix4x4 by = stretched is { } drag && drag.Mesh == bound ? drag.By : Matrix4x4.Identity;
        if ((at, by.IsIdentity) == (before.At, true) || !Matrix4x4.Invert(before.At * placed, out Matrix4x4 back))
            return before.Shape;
        Matrix4x4.Decompose(at, out _, out Quaternion turned, out _);
        return before.Shape.Moved(Matrix4x4.CreateTranslation(origin) * back * by * at * placed * Matrix4x4.CreateTranslation(-origin)) with
        {
            Position = at.Translation, Rotation = turned, Size = by.IsIdentity ? before.Shape.Size : stretched!.Value.Size,
        };
    }

    // Where a shape is kept: a composite's child, or the whole collision (no composite). At is the composite's own place.
    private readonly record struct Place(BoundComposite? In, int Index, Matrix4x4 At);

    private Bound? Root => physics is not null ? physics.CompositeBound : drawable!.Bound;

    // The shapes' places, in the order they're read in.
    private List<Place> Places()
    {
        var places = new List<Place>();
        if (Root is BoundComposite root)
            Add(root, Matrix4x4.Identity);
        else if (Root is not null)
            places.Add(new Place(null, 0, Matrix4x4.Identity));
        return places;

        void Add(BoundComposite composite, Matrix4x4 at)
        {
            for (int i = 0; i < composite.Children.Count; i++)
                if (physics is null && composite.Children[i].Bound is BoundComposite inner)
                    Add(inner, MatrixOf(composite.Children[i]) * at);
                else if (composite.Children[i].Bound is not null)
                    places.Add(new Place(composite, i, at));
        }
    }

    private static Matrix4x4 MatrixOf(BoundChild child) => child.Transform?.Matrix ?? Matrix4x4.Identity;

    // The composites, each before those in it: a fragment's own, and its archetypes', which have the same children.
    private List<BoundComposite> Composites()
    {
        var composites = new List<BoundComposite>();
        void Add(Bound? bound)
        {
            if (bound is not BoundComposite composite || composites.Contains(composite))
                return;
            composites.Add(composite);
            foreach (BoundChild child in composite.Children)
                Add(child.Bound);
        }
        Add(Root);
        Add(physics?.UndamagedArchetype?.Bound);
        Add(physics?.DamagedArchetype?.Bound);
        return composites;
    }

    public override bool Change(int slot, ShapeEdit edit, bool rough = false)
    {
        stretched = null;
        List<Place> places = Places();
        if (slot < 0 || slot >= places.Count)
            return false;
        Place place = places[slot];
        Bound old = place.In is { } composite ? composite.Children[place.Index].Bound! : Root!;
        try
        {
            switch (edit)
            {
                case ShapeEdit.Kind(var kind):
                    if (!Kinds.Contains(kind))
                        return false;
                    Replace(place, old, Made(kind, old.Box.Center, old.Box.Size, -1, old));
                    return true;
                case ShapeEdit.Material(var surface, var to):
                    return to >= 0 && to < Catalogue.Length && Paint(place, old, surface, Catalogue[to].Type);
                case ShapeEdit.Size(var axis, var length):
                    Vector3 size = old.Box.Size;
                    size[axis] = Math.Max(length, Least);
                    if (rough && old is BoundGeometry dragged)
                    {
                        (Vector3 by, Vector3 come) = Stretch(dragged, size);
                        Vector3 middle = dragged.Box.Center;
                        stretched = (dragged, Matrix4x4.CreateTranslation(-middle) * Matrix4x4.CreateScale(by) * Matrix4x4.CreateTranslation(middle), come);
                        return true;
                    }
                    Replace(place, old, old is BoundGeometry mesh ? Scaled(mesh, size) : Made(GtaCollisions.KindOf(old), old.Box.Center, size, axis, old));
                    return true;
                case ShapeEdit.Mass(var mass):
                    return Weigh(place, Math.Max(mass, Least));
                case ShapeEdit.Position or ShapeEdit.Rotation when place.In is not null:
                    Move(place, edit);
                    return true;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or InvalidDataException or CommonFury.ValidationException)
        {
        }
        return false;
    }

    // Another shape, in the box of the one it replaces. A round one takes its width from the side changed, or its widest.
    private Bound Made(ShapeKind kind, Vector3 middle, Vector3 size, int axis, Bound from)
    {
        size = Vector3.Max(size, new Vector3(Least));
        float across = axis is 0 or 2 ? size[axis] : Math.Max(size.X, size.Z);
        Bound made;
        switch (kind)
        {
            case ShapeKind.Sphere:
                made = new BoundSphere(middle, (axis >= 0 ? size[axis] : Math.Max(across, size.Y)) / 2);
                break;
            case ShapeKind.Capsule:
                // Along Y; no shorter than it's wide, whichever of the two was changed.
                if (axis == 1)
                    across = Math.Min(across, size.Y);
                made = new BoundCapsule(middle, across / 2, Math.Max(0, size.Y - across));
                break;
            case ShapeKind.Cylinder:
                made = new BoundCylinder(middle, across / 2, size.Y);
                break;
            case ShapeKind.Disc:
                // A wheel, flat across X, and no thicker than it's tall.
                float tall = axis is 1 or 2 ? size[axis] : Math.Max(size.Y, size.Z), margin = Math.Min(size.X, tall) / 2;
                made = new BoundDisc(middle, tall / 2 - margin, margin);
                break;
            default:
                made = new BoundBox(Aabb3.FromCenterSize(middle, size));
                break;
        }
        if (made is BoundBox or BoundCylinder)
            made.Margin = Math.Min(from is BoundBox or BoundCylinder or BoundGeometry && from.Margin > 0 ? from.Margin : UsualMargin, Math.Min(size.X, Math.Min(size.Y, size.Z)) / 2);
        // Still what it was, only another size: the rest is as the file has it.
        if (made.Type == from.Type)
        {
            Bound same = from.Clone(target);
            (same.Box, same.Centroid, same.CenterOfGravity, same.SphereRadius, same.Margin, same.Volume, same.Inertia) =
                (made.Box, made.Centroid, made.CenterOfGravity, made.SphereRadius, made.Margin, made.Volume, made.Inertia);
            if (same is BoundCapsule capsule)
                capsule.CapsuleHalfHeight = ((BoundCapsule)made).CapsuleHalfHeight;
            return same;
        }
        Copy(from is BoundGeometry mesh ? Most(mesh) ?? from.Material : from.Material, made.Material);
        (made.PartIndex, made.FileUnknown, made.ReferenceCount) = (from.PartIndex, from.FileUnknown, from.ReferenceCount);
        // The file's kind of header, or one that this shape can have where that has none for it (a prop's has no wheel).
        foreach (BoundHeaderProfile profile in (ReadOnlySpan<BoundHeaderProfile>)[from.HeaderProfile, BoundHeaderProfile.FragmentSetPiece, BoundHeaderProfile.Canonical])
        {
            made.HeaderProfile = profile;
            if (profile != BoundHeaderProfile.Preserve && made.Validate(target).IsValid)
                return made;
        }
        throw new NotSupportedException($"No header is known for a {kind}.");
    }

    private static void Copy(BoundMaterial from, BoundMaterial to) =>
        (to.Type, to.ProceduralId, to.RoomId, to.PedDensity, to.Flags, to.ColorIndex, to.Reserved) =
            (from.Type, from.ProceduralId, from.RoomId, from.PedDensity, from.Flags, from.ColorIndex, from.Reserved);

    // The material most of a mesh's faces wear.
    private static BoundMaterial? Most(BoundGeometry mesh) => mesh.Polygons.GroupBy(polygon => polygon.MaterialIndex).OrderByDescending(same => same.Count())
        .Select(same => same.Key < mesh.Materials.Count ? mesh.Materials[same.Key] : null).FirstOrDefault();

    // How much a mesh is stretched along each axis to be of a size, and the size it comes to: its box can be a margin wider
    // than its corners, and a flat one has nothing to stretch that way.
    private static (Vector3 By, Vector3 Size) Stretch(BoundGeometry mesh, Vector3 size)
    {
        Vector3 least = mesh.Vertices.Aggregate(Vector3.Min), across = mesh.Vertices.Aggregate(Vector3.Max) - least, by = Vector3.One;
        for (int i = 0; i < 3; i++)
            if (across[i] > 1e-4f)
                by[i] = Math.Max((size[i] - Math.Max(0, mesh.Box.Size[i] - across[i])) / across[i], 1e-3f);
        return (by, mesh.Box.Size + across * (by - Vector3.One));
    }

    // A mesh stretched to a size about its middle: its corners, and all that's worked out from them, with its faces and
    // the tree over them in the order they were.
    private BoundGeometry Scaled(BoundGeometry old, Vector3 size)
    {
        var mesh = (BoundGeometry)old.Clone(target);
        Vector3 middle = old.Box.Center;
        (Vector3 by, Vector3 come) = Stretch(old, size);
        Vector3 At(Vector3 at) => middle + (at - middle) * by;
        Aabb3 Box(Aabb3 box) => new(At(box.Minimum), At(box.Maximum));
        for (int i = 0; i < mesh.Vertices.Count; i++)
            mesh.Vertices[i] = At(mesh.Vertices[i]);
        for (int i = 0; i < mesh.ShrunkVertices.Count; i++)
            mesh.ShrunkVertices[i] = At(mesh.ShrunkVertices[i]);
        // Each corner is kept as so many steps from the middle: the same ones, longer.
        (mesh.GeometryCenter, mesh.Quantum) = (At(mesh.GeometryCenter), mesh.Quantum * by);
        float round3 = Math.Min(by.X, Math.Min(by.Y, by.Z));
        foreach (BoundPolygon polygon in mesh.Polygons)
            _ = polygon switch
            {
                BoundPolygonSphere sphere => sphere.Radius *= round3,
                BoundPolygonCapsule capsule => capsule.Radius *= round3,
                BoundPolygonCylinder cylinder => cylinder.Radius *= round3,
                _ => 0,
            };
        mesh.RecalculateTriangleAreas();
        if (mesh.Octants is not null)
            mesh.RecalculateOctants();
        if (mesh is BoundGeometryBvh { Bvh: { } tree })
        {
            (tree.Bounds, tree.Center, tree.Quantum, tree.QuantumInverse) = (Box(tree.Bounds), At(tree.Center), tree.Quantum * by, tree.QuantumInverse / by);
            for (int i = 0; i < tree.Nodes.Count; i++)
                tree.Nodes[i] = tree.Nodes[i] with { Bounds = Box(tree.Nodes[i].Bounds) };
            for (int i = 0; i < tree.Trees.Count; i++)
                tree.Trees[i] = tree.Trees[i] with { Bounds = Box(tree.Trees[i].Bounds) };
            Settle(tree);
        }
        Vector3 half = come / 2;
        mesh.Box = new Aabb3(middle - half, middle + half);
        (mesh.Centroid, mesh.CenterOfGravity, mesh.SphereRadius, mesh.Volume) = (At(mesh.Centroid), At(mesh.CenterOfGravity), half.Length(), MathF.Abs(mesh.Volume) * by.X * by.Y * by.Z);
        // How its weight is spread along each axis, from how hard it is to turn about the others.
        Vector3 turn = mesh.Inertia, spread = new Vector3(turn.Y + turn.Z - turn.X, turn.X + turn.Z - turn.Y, turn.X + turn.Y - turn.Z) / 2 * by * by;
        mesh.Inertia = new Vector3(spread.Y + spread.Z, spread.X + spread.Z, spread.X + spread.Y);
        // Far from the middle of the world, rounding can leave a face out of its box in the tree: it's built again.
        if (mesh is BoundGeometryBvh { Bvh: not null } rebuilt && !mesh.Validate(target).IsValid)
        {
            rebuilt.RecalculateBvh();
            Settle(rebuilt.Bvh);
        }
        return mesh;
    }

    // A tree's boxes are kept as so many steps from its middle, as many as a short holds. Far from the middle of the
    // world, rounding can take its ends a hair past the last: its steps are made that much longer.
    private static void Settle(BoundBvh? tree)
    {
        if (tree is null)
            return;
        Vector3 furthest = default;
        foreach (Aabb3 box in tree.Nodes.Select(node => node.Bounds).Concat(tree.Trees.Select(each => each.Bounds)))
            furthest = Vector3.Max(furthest, Vector3.Max(Vector3.Abs(box.Minimum - tree.Center), Vector3.Abs(box.Maximum - tree.Center)));
        Vector3 steps = furthest / tree.Quantum / (short.MaxValue - 1);
        if (Math.Max(steps.X, Math.Max(steps.Y, steps.Z)) <= 1)
            return;
        tree.Quantum *= Vector3.Max(steps, Vector3.One);
        tree.QuantumInverse = Vector3.One / tree.Quantum;
    }

    // One of a shape's materials becomes another, with its flags: every entry of a mesh's list of that kind.
    private bool Paint(Place place, Bound old, int surface, BoundMaterialType to)
    {
        Bound painted = old.Clone(target);
        if (painted is BoundGeometry mesh)
        {
            BoundMaterialType[] worn = [.. GtaCollisions.Surfaces((BoundGeometry)old).Select(each => each.Type)];
            if (surface < 0 || surface >= worn.Length)
                return false;
            foreach (BoundMaterial material in mesh.Materials.Where(material => material.Type == worn[surface]))
                material.Type = to;
        }
        else
            painted.Material.Type = to;
        Replace(place, old, painted, moved: false);
        return true;
    }

    // Puts a shape in another's place, wherever the file has it.
    private void Replace(Place place, Bound old, Bound shape, bool moved = true)
    {
        if (place.In is null)
        {
            if (physics is not null)
            {
                physics.CompositeBound = shape;
                foreach (PhysicsDampArchetype archetype in Archetypes().Where(archetype => archetype.Bound == old))
                    archetype.Bound = shape;
            }
            else
                drawable!.Bound = shape;
        }
        else
            foreach (BoundChild child in Slots(place).Where(child => child.Bound == old))
            {
                child.Bound = shape;
                if (!moved)
                    continue;
                if (child.Bounds is not null)
                    child.Bounds = shape.Box;
                if (child.BoundsMaximumW is not null)
                    child.BoundsMaximumW = shape.Margin;
            }
        // A fragment's piece on its own collides as the same shape.
        if (physics is not null && place.Index < physics.Children.Count)
            foreach (FragmentDrawable piece in new[] { physics.Children[place.Index].UndamagedDrawable, physics.Children[place.Index].DamagedDrawable }.OfType<FragmentDrawable>())
                if (piece.Bound == old)
                    piece.Bound = shape;
        if (!moved)
            return;
        Fit();
        if (physics is null || place.In is null)
            return;
        // What it takes to turn it, by its new form.
        foreach (List<Vector4> inertia in new[] { physics.UndamagedAngularInertia, physics.DamagedAngularInertia })
            if (place.Index < inertia.Count)
                inertia[place.Index] = new Vector4(shape.Inertia * inertia[place.Index].W, inertia[place.Index].W);
    }

    private IEnumerable<PhysicsDampArchetype> Archetypes() => new[] { physics?.UndamagedArchetype, physics?.DamagedArchetype }.OfType<PhysicsDampArchetype>().Distinct();

    // The child in a place, in the fragment's composite and its archetypes'.
    private IEnumerable<BoundChild> Slots(Place place) => physics is null ? [place.In!.Children[place.Index]]
        : Composites().Where(composite => composite.Children.Count == place.In!.Children.Count).Select(composite => composite.Children[place.Index]);

    // The composites' boxes, round what's in them now, the inner ones first. Where a model's weight is stays as its author
    // had it.
    private void Fit()
    {
        foreach (BoundComposite composite in Enumerable.Reverse(Composites()))
        {
            Aabb3? all = null;
            foreach (BoundChild child in composite.Children)
            {
                if (child.Bound is not { } bound)
                    continue;
                if (bound is BoundComposite && child.Bounds is not null)
                    child.Bounds = bound.Box;
                Aabb3 box = Turned(child.Bounds ?? bound.Box, MatrixOf(child));
                all = all is { } so ? new Aabb3(Vector3.Min(so.Minimum, box.Minimum), Vector3.Max(so.Maximum, box.Maximum)) : box;
            }
            if (all is not { } whole)
                continue;
            (composite.Box, composite.Centroid, composite.SphereRadius) = (whole, whole.Center, whole.Size.Length() / 2);
            // Some of the game's meshes, wound inside out, have less than none.
            composite.Volume = composite.Children.Sum(child => Math.Max(0, child.Bound?.Volume ?? 0));
            if (composite.Bvh is not null)
            {
                composite.RecalculateBvh();
                Settle(composite.Bvh);
            }
        }
    }

    private static Aabb3 Turned(Aabb3 box, Matrix4x4 by)
    {
        Vector3 half = box.Size / 2, middle = Vector3.Transform(box.Center, by);
        var reach = new Vector3(
            MathF.Abs(by.M11) * half.X + MathF.Abs(by.M21) * half.Y + MathF.Abs(by.M31) * half.Z,
            MathF.Abs(by.M12) * half.X + MathF.Abs(by.M22) * half.Y + MathF.Abs(by.M32) * half.Z,
            MathF.Abs(by.M13) * half.X + MathF.Abs(by.M23) * half.Y + MathF.Abs(by.M33) * half.Z);
        return new Aabb3(middle - reach, middle + reach);
    }

    private void Move(Place place, ShapeEdit edit)
    {
        Matrix4x4 before = MatrixOf(place.In!.Children[place.Index]), after = before * place.At;
        if (edit is ShapeEdit.Position(var along, var to))
        {
            Vector3 at = after.Translation;
            at[along] = to;
            after.Translation = at;
        }
        else if (edit is ShapeEdit.Rotation(var turned))
            after = Matrix4x4.CreateFromQuaternion(turned) * Matrix4x4.CreateTranslation(after.Translation);
        Matrix4x4.Invert(place.At, out Matrix4x4 from);
        after = Affine(after * from);
        foreach (BoundChild child in Slots(place).Where(child => MatrixOf(child) == before))
        {
            BoundTransform was = child.Transform ?? BoundTransform.Identity;
            child.Transform = new BoundTransform(after, was.W1, was.W2, was.W3, was.W4);
        }
        // What it's joined to its bone by moves with it.
        if (physics?.LinkAttachments is { } links && place.Index < links.Matrices.Count && Matrix4x4.Invert(before, out Matrix4x4 back))
            links.Matrices[place.Index] = Affine(after * back * links.Matrices[place.Index]);
        Fit();
    }

    // Without what rounding leaves where a matrix that only moves and turns has nought and one.
    private static Matrix4x4 Affine(Matrix4x4 matrix) => matrix with { M14 = 0, M24 = 0, M34 = 0, M44 = 1 };

    // A shape's mass, and what's worked out from it: its group's, the whole's, and what it takes to turn them.
    private bool Weigh(Place place, float mass)
    {
        if (physics is null || place.In is null || place.Index >= physics.Children.Count)
            return false;
        PhysicsChild child = physics.Children[place.Index];
        bool damaged = child.DamagedMass == child.UndamagedMass;
        PhysicsGroup? group = child.OwnerGroupIndex < physics.Groups.Count ? physics.Groups[child.OwnerGroupIndex] : null;
        BoundChild slot = place.In.Children[place.Index];
        float more = mass - child.UndamagedMass;
        child.UndamagedMass = mass;
        if (group is not null)
            group.TotalUndamagedMass = Math.Max(0, group.TotalUndamagedMass + more);
        Spread(physics.UndamagedAngularInertia, physics.UndamagedArchetype);
        if (damaged)
        {
            child.DamagedMass = mass;
            if (group is not null)
                group.TotalDamagedMass = Math.Max(0, group.TotalDamagedMass + more);
            if (physics.DamagedArchetype != physics.UndamagedArchetype)
                Spread(physics.DamagedAngularInertia, physics.DamagedArchetype);
        }
        return true;

        void Spread(List<Vector4> inertia, PhysicsDampArchetype? whole)
        {
            var added = new Vector3();
            if (place.Index < inertia.Count)
            {
                Vector4 was = inertia[place.Index];
                Vector4 now = was.W > 0 ? new Vector4(new Vector3(was.X, was.Y, was.Z) * (mass / was.W), mass) : new Vector4(slot.Bound!.Inertia * mass, mass);
                inertia[place.Index] = now;
                added = new Vector3(now.X - was.X, now.Y - was.Y, now.Z - was.Z);
            }
            if (whole is null)
                return;
            // Further from the middle, it's harder to turn.
            Vector3 off = Vector3.Transform(slot.Bound!.CenterOfGravity, MatrixOf(slot)) - (whole.Bound?.CenterOfGravity ?? default);
            added = Vector3.Max(default, whole.AngularInertia + added + more * new Vector3(off.Y * off.Y + off.Z * off.Z, off.X * off.X + off.Z * off.Z, off.X * off.X + off.Y * off.Y));
            whole.AngularInertia = added;
            whole.InverseAngularInertia = new Vector3(Inverse(added.X), Inverse(added.Y), Inverse(added.Z));
            whole.Mass = Math.Max(whole.Mass + more, Least);
            whole.InverseMass = Inverse(whole.Mass);
        }

        static float Inverse(float value) => value > 0 ? 1 / value : 0;
    }

    private sealed record ChildState(Bound? Bound, BoundTransform? Transform, Aabb3? Bounds, float? BoundsMaximumW);

    private sealed record CompositeState(Aabb3 Box, Vector3 Centroid, Vector3 CenterOfGravity, float SphereRadius, float Volume, Vector3 Inertia, BoundBvh? Bvh, ChildState[] Children);

    private sealed record ArchetypeState(Bound? Bound, float Mass, float InverseMass, Vector3 Inertia, Vector3 InverseInertia);

    private sealed record PieceState(float UndamagedMass, float DamagedMass, Bound? Undamaged, Bound? Damaged);

    private sealed record State(Bound? Root, CompositeState[] Composites, PieceState[] Pieces, (float Undamaged, float Damaged)[] Groups,
        Vector4[] Undamaged, Vector4[] Damaged, Matrix4x4[] Links, ArchetypeState[] Archetypes);

    public override object Capture() => new State(Root,
        [.. Composites().Select(composite => new CompositeState(composite.Box, composite.Centroid, composite.CenterOfGravity, composite.SphereRadius, composite.Volume, composite.Inertia, composite.Bvh,
            [.. composite.Children.Select(child => new ChildState(child.Bound, child.Transform, child.Bounds, child.BoundsMaximumW))]))],
        [.. (physics?.Children ?? []).Select(child => new PieceState(child.UndamagedMass, child.DamagedMass, child.UndamagedDrawable?.Bound, child.DamagedDrawable?.Bound))],
        [.. (physics?.Groups ?? []).Select(group => (group.TotalUndamagedMass, group.TotalDamagedMass))],
        [.. physics?.UndamagedAngularInertia ?? []], [.. physics?.DamagedAngularInertia ?? []], [.. physics?.LinkAttachments?.Matrices ?? []],
        [.. Archetypes().Select(archetype => new ArchetypeState(archetype.Bound, archetype.Mass, archetype.InverseMass, archetype.AngularInertia, archetype.InverseAngularInertia))]);

    public override void Restore(object state)
    {
        var was = (State)state;
        stretched = null;
        List<BoundComposite> composites = Composites();
        // One shape on its own is the whole collision; composites stay the file's, with what's in them put back.
        if (was.Root is not BoundComposite)
        {
            if (physics is not null)
                physics.CompositeBound = was.Root;
            else
                drawable!.Bound = was.Root;
        }
        foreach ((PhysicsDampArchetype archetype, ArchetypeState own) in Archetypes().Zip(was.Archetypes))
        {
            if (own.Bound is not BoundComposite)
                archetype.Bound = own.Bound;
            (archetype.Mass, archetype.InverseMass, archetype.AngularInertia, archetype.InverseAngularInertia) = (own.Mass, own.InverseMass, own.Inertia, own.InverseInertia);
        }
        foreach ((BoundComposite composite, CompositeState own) in composites.Zip(was.Composites))
        {
            (composite.Box, composite.Centroid, composite.CenterOfGravity, composite.SphereRadius, composite.Volume, composite.Inertia, composite.Bvh) =
                (own.Box, own.Centroid, own.CenterOfGravity, own.SphereRadius, own.Volume, own.Inertia, own.Bvh);
            foreach ((BoundChild child, ChildState now) in composite.Children.Zip(own.Children))
            {
                if (now.Bound is not BoundComposite)
                    child.Bound = now.Bound;
                (child.Transform, child.Bounds, child.BoundsMaximumW) = (now.Transform, now.Bounds, now.BoundsMaximumW);
            }
        }
        if (physics is null)
            return;
        foreach ((PhysicsChild child, PieceState own) in physics.Children.Zip(was.Pieces))
        {
            (child.UndamagedMass, child.DamagedMass) = (own.UndamagedMass, own.DamagedMass);
            if (child.UndamagedDrawable is { } whole && own.Undamaged is not BoundComposite)
                whole.Bound = own.Undamaged;
            if (child.DamagedDrawable is { } broken && own.Damaged is not BoundComposite)
                broken.Bound = own.Damaged;
        }
        foreach ((PhysicsGroup group, var masses) in physics.Groups.Zip(was.Groups))
            (group.TotalUndamagedMass, group.TotalDamagedMass) = masses;
        Put(physics.UndamagedAngularInertia, was.Undamaged);
        Put(physics.DamagedAngularInertia, was.Damaged);
        if (physics.LinkAttachments is { } links)
            Put(links.Matrices, was.Links);

        static void Put<T>(List<T> into, T[] values)
        {
            for (int i = 0; i < into.Count && i < values.Length; i++)
                into[i] = values[i];
        }
    }
}
