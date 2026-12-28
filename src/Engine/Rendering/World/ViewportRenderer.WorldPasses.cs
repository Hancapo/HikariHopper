using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

// A game's own passes in its world's frame (World/WorldPasses.cs), and what of the renderer they draw with.
internal sealed unsafe partial class ViewportRenderer
{
    private WorldPasses? worldPasses;

    /// <summary>The game's passes shown in the world's frame, if any.</summary>
    internal WorldPasses? WorldPasses => worldPasses;

    /// <summary>Its passes, while the world's shown.</summary>
    internal WorldPasses? ShownPasses => worldShown ? worldPasses : null;

    /// <summary>Shows a game's passes in the world's frame, letting go of any before; null shows none.</summary>
    internal void ShowWorldPasses(WorldPasses? passes)
    {
        if (ReferenceEquals(passes, worldPasses))
            return;
        bool own = (worldPasses?.KeyAt(Hours, Sky) ?? passes?.KeyAt(Hours, Sky)) is not null;
        worldPasses?.Dispose();
        worldPasses = passes;
        // Its light comes from another way.
        if (own)
            SetTime(Hours);
    }

    internal Device Device => device;

    /// <summary>The HDR target the frame is drawn into.</summary>
    internal Texture? Hdr => hdr;

    /// <summary>The copy of the HDR target the water refracts, which the sub-sampled cut-outs' combines copy the frame to too.</summary>
    internal Texture? WaterBackgroundCopy => waterBackground;

    internal TextureView? WaterBackgroundCopyView => waterBackgroundView;

    /// <summary>The sub-sampled alpha the solid surfaces leave beside the HDR target (ViewportRenderer.HdrTargets.cs).</summary>
    internal TextureView? SubSampledView => subSampledView;

    /// <summary>Whether any of the world's assets in view holds a cut-out drawn sub-sampled (WorldMeshStyle.SubSampled).</summary>
    internal bool WorldSubSampled()
    {
        foreach (WorldGpuAsset asset in listedAssets)
            if (asset.SubSampled)
                return true;
        return false;
    }

    /// <summary>
    /// Whether the model shown has a cut-out part drawn by <paramref name="family"/> (of those shown, with
    /// <paramref name="shownOnly"/>) whose material passes <paramref name="material"/>.
    /// </summary>
    internal bool ViewerCutOut(MaterialFamily family, bool shownOnly, Func<SceneMaterial, bool>? material = null)
    {
        for (int i = 0; i < surfaceParts.Length; i++)
        {
            var part = surfaceParts[i];
            if (part.Family == family && part.Mode == AlphaMode.Mask && (!shownOnly || partsShown[i] && part.Part.Shown)
                && (material is null || shownMaterials is { } materials && material(materials[part.Part.Material])))
                return true;
        }
        return false;
    }

    internal Queue Queue => queue;

    internal GpuDevice GpuDevice => gpu;

    internal BindGroupLayout SceneLayout => sceneLayout;

    internal BindGroup SceneGroup => sceneGroup;

    /// <summary>
    /// The light the world's drawn with (LightBytes), a game's block of it written by the GPU
    /// (GameLighting.LightBlockOnGpu).
    /// </summary>
    internal Buffer? LightBuffer => lightBuffer;

    internal TextureView? ShadowView => shadowView;

    internal Sampler? ShadowCompare => shadowCompare;

    internal TextureView? HdrDepthView => hdrDepthView;

    /// <summary>A clear texture's view, for what has no texture of its own.</summary>
    internal TextureView Clear => clear!;

    internal KeyLight Key => key;

    /// <summary>Where the world's drawn from: the camera, while it's shown.</summary>
    internal Vector3 Origin => origin;

    /// <summary>The scene's clock, which what moves on its own goes by.</summary>
    internal TimeSpan SceneTime => sceneClock.Elapsed;

    /// <summary>The timecycle's light at the hour and place shown.</summary>
    internal TimecycleLight Cycle => cycle;

    internal int HdrWidth => hdrWidth;

    internal int HdrHeight => hdrHeight;

    internal TextureView? HdrView => hdrView;

    internal HikariHopper.Gpu.Texture? HdrDepth => hdrDepth;

    /// <summary>The copy of the HDR depth the water and what's after it read.</summary>
    internal HikariHopper.Gpu.Texture? WaterDepth => waterDepth;

    /// <summary>The flat normal's view (a half), and a white texture's.</summary>
    internal TextureView Flat => flat!;

    internal TextureView White => white!;

    /// <summary>The frame's mean luminance and its exposure, as last measured.</summary>
    internal Buffer? Measured => measured;

    internal BindGroup? LightGroup => lightGroup;

    // The light group's layout, which the game's lit passes are made with.
    internal BindGroupLayout? LightLayout => lightLayout;

    // The scene's constants as written for the frame (SceneBytes), and the view they're drawn from.
    internal float[] Scene => scene;

    internal Matrix4x4 SceneViewProjection => sceneViewProjection;

    // The reflections' sampler, linear and clamped, which the game's passes read their targets with.
    internal Sampler? ReflectionSampler => reflectionSampler;

    // The frame's colour format, which the post-process's pipelines are cached by.
    internal TextureFormat ViewFormat => viewFormat;
}
