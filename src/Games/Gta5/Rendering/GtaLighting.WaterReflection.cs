using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

// What GTA V's water reflects (Gta5/water.wgsl): its sky and clouds, as the game's water reflection draws them first.
// The camera is mirrored in the water's plane (the water level, where the sky's dome is centred), and the sky (its dome
// with its clouds, the moon and the sun) and the cloud hats are drawn from it into a target twice the reflection
// setting's width and half as tall, as the game's is half as tall as it's wide. The water reads it where its reflected
// view meets it through that mirrored view. The world itself isn't drawn into it.
internal sealed partial class GtaLighting
{
    private Texture? waterReflection, waterReflectionDepth, waterReflectionFar;
    private TextureView? waterReflectionView, waterReflectionDepthView, waterReflectionFarView;
    // The cloud hats' depth layout the far group was made for: the passes' own, made again with them.
    private BindGroupLayout? waterReflectionFarLayout;
    private Texture[] waterReflectionSpares = [];
    private RenderPassColorAttachment[] waterReflectionAttachments = [];
    private Buffer? waterReflectionScene;
    private BindGroup? waterReflectionSceneGroup, waterReflectionFarGroup;
    private Texture? waterReflectionPlaceholder;
    private TextureView? waterReflectionPlaceholderView;
    private readonly float[] waterReflectionValues = new float[ViewportRenderer.SceneBytes / sizeof(float)];

    /// <summary>The water reflection's size: twice the reflection setting's width, half as tall.</summary>
    internal uint WaterReflectionWidth => renderer.ReflectionWidth * 2;

    internal uint WaterReflectionHeight => renderer.ReflectionWidth;

    /// <summary>The water reflection, for tests; null before a GTA V sky has been drawn into it.</summary>
    internal Texture? WaterReflection => waterReflection;

    /// <summary>
    /// The view the water reflection is drawn from, from origin-relative positions to clip space: the scene's, after
    /// a mirror in the water's plane.
    /// </summary>
    private Matrix4x4 WaterReflectionViewProjection()
    {
        float plane = GtaSky.WaterLevel - renderer.Origin.Z;
        return Matrix4x4.CreateReflection(new Plane(Vector3.UnitZ, -plane)) * renderer.SceneViewProjection;
    }

    /// <summary>The water reflection's view for the water to read it by; a placeholder before there's one.</summary>
    private TextureView WaterReflectionView()
    {
        if (waterReflectionView is { } view)
            return view;
        waterReflectionPlaceholder ??= device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(1, 1, 1),
            Format = ViewportRenderer.HdrFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        return waterReflectionPlaceholderView ??= waterReflectionPlaceholder.CreateView();
    }

    // The water reflection's targets at the reflection setting's size: the HDR one, the others the HDR passes' pipelines
    // draw into (left as they are), the depth they test against, and a depth as far as it goes for the soft cloud hats.
    private void CreateWaterReflection()
    {
        DestroyWaterReflection();
        var size = new Extent3D(WaterReflectionWidth, WaterReflectionHeight, 1);
        Texture Target(TextureFormat format, TextureUsage usage) => device.CreateTexture(new TextureDescriptor
        {
            Usage = usage,
            Dimension = TextureDimension.D2,
            Size = size,
            Format = format,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        waterReflection = Target(ViewportRenderer.HdrFormat, TextureUsage.RenderAttachment | TextureUsage.TextureBinding | TextureUsage.CopySrc);
        waterReflectionView = waterReflection.CreateView();
        waterReflectionSpares =
        [
            Target(ViewportRenderer.SubSampledFormat, TextureUsage.RenderAttachment),
            Target(ViewportRenderer.OccludableFormat, TextureUsage.RenderAttachment),
            Target(ViewportRenderer.OccludableFormat, TextureUsage.RenderAttachment),
        ];
        waterReflectionAttachments =
        [
            new RenderPassColorAttachment { View = waterReflectionView, LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store, ClearValue = new Color(0, 0, 0, 0) },
            .. waterReflectionSpares.Select(spare => new RenderPassColorAttachment
            {
                View = spare.CreateView(),
                LoadOp = LoadOp.Clear,
                StoreOp = StoreOp.Discard,
                ClearValue = new Color(0, 0, 0, 0),
            }),
        ];
        waterReflectionDepth = Target(ViewportRenderer.DepthFormat, TextureUsage.RenderAttachment);
        waterReflectionDepthView = waterReflectionDepth.CreateView();
        waterReflectionFar = Target(ViewportRenderer.DepthFormat, TextureUsage.RenderAttachment | TextureUsage.TextureBinding);
        TextureView far = waterReflectionFarView = waterReflectionFar.CreateView();
        // Nought, as far as reversed Z goes: nothing in the reflection is near enough for a cloud to fade against.
        CommandEncoder encoder = device.CreateCommandEncoder();
        RenderPassEncoder clear = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = [],
            DepthStencilAttachment = new RenderPassDepthStencilAttachment { View = far, DepthLoadOp = LoadOp.Clear, DepthStoreOp = StoreOp.Store, DepthClearValue = 0 },
        });
        clear.End();
        queue.Submit(encoder.Finish());
        waterReflectionScene ??= device.CreateBuffer(new BufferDescriptor { Size = ViewportRenderer.SceneBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        waterReflectionSceneGroup ??= device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = renderer.SceneLayout,
            Entries = [new BindGroupEntry { Binding = 0, Buffer = waterReflectionScene, Size = ViewportRenderer.SceneBytes }],
        });
        waterReflectionFarGroup = null;
    }

    private void DestroyWaterReflection()
    {
        waterReflection?.Destroy();
        waterReflectionDepth?.Destroy();
        waterReflectionFar?.Destroy();
        foreach (Texture spare in waterReflectionSpares)
            spare.Destroy();
        waterReflection = waterReflectionDepth = waterReflectionFar = null;
        waterReflectionView = waterReflectionDepthView = waterReflectionFarView = null;
        waterReflectionSpares = [];
        waterReflectionAttachments = [];
        waterReflectionFarGroup = null;
    }

    /// <summary>
    /// The water reflection for this frame: the sky and the cloud hats from the mirrored camera, after the sky's
    /// constants and cloud noise are made for the frame.
    /// </summary>
    internal void DrawWaterReflection(CommandEncoder encoder)
    {
        if (Gta is not { WorldSky: not null } gta)
            return;
        gta.CreateCloudHatLayouts();
        if (waterReflection is null || waterReflection.GetWidth() != WaterReflectionWidth)
        {
            CreateWaterReflection();
            renderer.CreateLightGroups();
        }
        if (waterReflectionFarGroup is null || !ReferenceEquals(waterReflectionFarLayout, gta.CloudHatDepthLayout))
        {
            waterReflectionFarLayout = gta.CloudHatDepthLayout!;
            waterReflectionFarGroup = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = waterReflectionFarLayout,
                Entries = [new BindGroupEntry { Binding = 0, TextureView = waterReflectionFarView! }],
            });
        }
        // The scene's constants but for the view, mirrored, and the target's size.
        renderer.Scene.AsSpan().CopyTo(waterReflectionValues);
        Matrix4x4 mirrored = WaterReflectionViewProjection();
        MemoryMarshal.Write(MemoryMarshal.AsBytes(waterReflectionValues.AsSpan()), in mirrored);
        Span<Vector4> vectors = MemoryMarshal.Cast<float, Vector4>(waterReflectionValues.AsSpan(16));
        vectors[13] = new Vector4(WaterReflectionWidth, WaterReflectionHeight, WaterReflectionWidth, WaterReflectionHeight);
        queue.WriteBuffer(waterReflectionScene!, 0, (ReadOnlySpan<float>)waterReflectionValues);
        RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments = waterReflectionAttachments,
            DepthStencilAttachment = new RenderPassDepthStencilAttachment
            {
                View = waterReflectionDepthView!,
                DepthLoadOp = LoadOp.Clear,
                DepthStoreOp = StoreOp.Discard,
                DepthClearValue = 0,
            },
        });
        gta.DrawWorldSky(pass, waterReflectionSceneGroup);
        if (gta.PrepareCloudHats() && gta.CloudHatMirrored is { } mirroredHats)
            gta.DrawCloudHatMeshes(pass, mirroredHats, waterReflectionSceneGroup!, waterReflectionFarGroup!);
        pass.End();
    }
}
