using System.Numerics;
using FiveFury.Drawables;
using FiveFury.Extensions;
using HikariHopper.Rendering.World;
using RedFury.World;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// The lights GTA V's drawables carry, in the scene's coordinates: each at the bone it moves with, then where its drawable
/// is placed, as DrawableOverlays draws them; a fragment's own lights move with its main drawable. What the 3D viewer
/// lights a model with, and what a world's placements of it shine.
/// </summary>
internal static class DrawableLights
{
    public static IReadOnlyList<WorldLightDefinition> Of(IReadOnlyList<SceneModel> models, IReadOnlyList<DrawableLight>? fragmentLights = null)
    {
        var lights = new List<WorldLightDefinition>();
        foreach (SceneModel model in models)
        {
            if (model.Drawable.Lights.Count == 0)
                continue;
            Matrix4x4[]? bones = model.Drawable.Skeleton?.DeriveAbsoluteTransforms();
            foreach (DrawableLight light in model.Drawable.Lights)
                lights.Add(Placed(light.Attributes, GtaOverlays.BoneOf(model.Drawable, bones, light.Attributes.BoneTag) * model.Transform));
        }
        if (fragmentLights is { Count: > 0 } && models.Count > 0)
        {
            SceneModel main = models[0];
            Matrix4x4[]? bones = main.Drawable.Skeleton?.DeriveAbsoluteTransforms();
            foreach (DrawableLight light in fragmentLights)
                lights.Add(Placed(light.Attributes, GtaOverlays.BoneOf(main.Drawable, bones, light.Attributes.BoneTag) * main.Transform));
        }
        return lights;
    }

    /// <summary>
    /// GTA V's rules on the lights, with each one's values (its culling plane, fade distances and projected texture, found
    /// through <paramref name="lookup"/>), in the order <see cref="Of"/> gives the lights.
    /// </summary>
    public static GtaDrawableLightRules RulesOf(IReadOnlyList<SceneModel> models, IReadOnlyList<DrawableLight>? fragmentLights = null,
        TextureLookup? lookup = null)
    {
        var values = new List<GtaLightValues>();
        foreach (SceneModel model in models)
            foreach (DrawableLight light in model.Drawable.Lights)
                values.Add(GtaLightValues.From(light.Attributes, lookup));
        if (fragmentLights is { Count: > 0 } && models.Count > 0)
            foreach (DrawableLight light in fragmentLights)
                values.Add(GtaLightValues.From(light.Attributes, lookup));
        return new GtaDrawableLightRules(values);
    }

    /// <summary>Each light's corona values, in the order <see cref="Of"/> gives the lights.</summary>
    public static IReadOnlyList<DrawableLightCorona> CoronasOf(IReadOnlyList<SceneModel> models, IReadOnlyList<DrawableLight>? fragmentLights = null)
    {
        var coronas = new List<DrawableLightCorona>();
        foreach (SceneModel model in models)
            foreach (DrawableLight light in model.Drawable.Lights)
                coronas.Add(CoronaOf(light.Attributes));
        if (fragmentLights is { Count: > 0 } && models.Count > 0)
            foreach (DrawableLight light in fragmentLights)
                coronas.Add(CoronaOf(light.Attributes));
        return coronas;
    }

    // A light's corona values.
    private static DrawableLightCorona CoronaOf(LightAttrDef light) => new(light.CoronaSize, light.CoronaIntensity, light.LightFadeDistance);

    // The light's values, its position and directions placed; at no bone now (-1), as it is where its bone puts it.
    private static WorldLightDefinition Placed(LightAttrDef light, Matrix4x4 transform) =>
        new(Vector3.Transform(light.Position, transform), Vector3.TransformNormal(light.Direction, transform),
            Vector3.TransformNormal(light.Tangent, transform), new Vector3(light.Color.R, light.Color.G, light.Color.B) / 255f,
            light.Intensity, light.Falloff, light.FalloffExponent, light.LightType, -1, light.TimeFlags, light.Flags,
            light.ConeInnerAngle, light.ConeOuterAngle, light.Extents, Vector3.Zero, light.LightHash, light.Flashiness, light.GroupId);
}
