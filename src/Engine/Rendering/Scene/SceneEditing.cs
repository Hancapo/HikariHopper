namespace HikariHopper.Rendering;

/// <summary>
/// What a game lets the 3D viewer change in a scene it built: its materials' values, each made again once changed, and
/// the scene built again from what was read as it is now. A game's own edits (GTA V's shader entries and vehicle paints,
/// say) are its subclass's.
/// </summary>
internal abstract class SceneEditing
{
    /// <summary>
    /// The scene built again from what was read as it is now (a geometry moved to a material of its own, say), with the
    /// same textures and the same file to write.
    /// </summary>
    public abstract DrawableScene Rebuild();

    /// <summary>
    /// Makes the scene's material <paramref name="index"/> again from what it was read from, after its values changed,
    /// with the same textures; false when it doesn't know it.
    /// </summary>
    public abstract bool Remake(int index);
}
