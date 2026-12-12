using FiveFury.Drawables;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// What the 3D viewer can change in a scene of GTA V's drawables: their shader entries' values, and the colours its
/// vehicle's paint slots are drawn in.
/// </summary>
/// <param name="scene">The scene built from the drawables, whose materials are made again here.</param>
/// <param name="sources">The shader entry each of the scene's materials is made from, in the drawables read: what its values edit.</param>
/// <param name="sourceLists">The list of shader entries each of <paramref name="sources"/> is in: its drawable's, or its owner's.</param>
/// <param name="geometries">The geometry each of the scene's parts is drawn from: a geometry split by bone is several parts.</param>
/// <param name="rebuild">Builds the scene again from the drawables as they are now, with the same textures.</param>
/// <param name="remake">Makes a shader entry ready to draw, with the textures the scene found for it, in a vehicle's paint.</param>
internal sealed class GtaSceneEditing(DrawableScene scene, IReadOnlyList<DrawableMaterial> sources, IReadOnlyList<List<DrawableMaterial>> sourceLists,
    IReadOnlyList<DrawableGeometry> geometries, Func<DrawableScene> rebuild, Func<DrawableMaterial, VehiclePaint, SurfaceMaterial> remake) : SceneEditing
{
    /// <summary>The shader entry each of the scene's materials is made from, in the drawables read: what its values edit.</summary>
    public IReadOnlyList<DrawableMaterial> Sources => sources;

    /// <summary>The list of shader entries each of <see cref="Sources"/> is in: its drawable's, or its owner's.</summary>
    public IReadOnlyList<List<DrawableMaterial>> SourceLists => sourceLists;

    /// <summary>The geometry each of the scene's parts is drawn from: a geometry split by bone is several parts.</summary>
    public IReadOnlyList<DrawableGeometry> Geometries => geometries;

    /// <summary>The colours its vehicle's paint slots are drawn in; the game's grey until <see cref="Repaint"/>.</summary>
    public VehiclePaint Paint { get; private set; } = VehiclePaint.Unset;

    /// <summary>Whether a material reads a vehicle's paint slots, so <see cref="Paint"/> shows on it.</summary>
    public bool Paintable => scene.Materials.Any(material => material is SurfaceMaterial { Vehicle: true });

    /// <summary>How many geometries are drawn with a shader entry: what an edit of it changes.</summary>
    public int GeometriesUsing(DrawableMaterial material)
    {
        var used = new HashSet<DrawableGeometry>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < scene.Parts.Count && i < geometries.Count; i++)
            if (scene.Parts[i].Material < sources.Count && sources[scene.Parts[i].Material] == material)
                used.Add(geometries[i]);
        return used.Count;
    }

    /// <summary>Draws its vehicle's paint slots in <paramref name="paint"/>'s colours: the vehicle materials made again, whose indices it gives.</summary>
    public IReadOnlyList<int> Repaint(VehiclePaint paint)
    {
        Paint = paint;
        var changed = new List<int>();
        for (int i = 0; i < scene.Materials.Count && i < sources.Count; i++)
            if (scene.Materials[i] is SurfaceMaterial { Vehicle: true })
            {
                scene.Replace(i, remake(sources[i], paint));
                changed.Add(i);
            }
        return changed;
    }

    public override bool Remake(int index)
    {
        if (index < 0 || index >= scene.Materials.Count || index >= sources.Count)
            return false;
        scene.Replace(index, remake(sources[index], Paint));
        return true;
    }

    public override DrawableScene Rebuild()
    {
        DrawableScene again = rebuild();
        again.Saving = scene.Saving;
        return again;
    }
}
