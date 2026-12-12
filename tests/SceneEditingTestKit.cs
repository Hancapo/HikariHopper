using HikariHopper.Rendering;

namespace HikariHopper.Tests;

internal static class SceneEditingTestKit
{
    /// <summary>What GTA V lets the viewer edit in a scene of its drawables, which it must have.</summary>
    public static GtaSceneEditing Gta(this DrawableScene scene) => Assert.IsType<GtaSceneEditing>(scene.Editing);
}
