using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using CommonFury.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

/// <summary>
/// Draws the 3D viewport into a window's swap chain with Direct3D 12, through the app's GPU layer: the backdrop, a sky and the
/// ground grid, and in front of it a mesh of triangles or a drawable's textured surfaces, seen through the
/// <see cref="Camera"/>.
/// </summary>
/// <remarks>
/// Single-threaded: create, draw, resize and dispose it on one thread, while its window is alive. It draws with the
/// app's <see cref="GpuDevice"/>, whose pipelines it compiles once for every viewport.
/// </remarks>
internal sealed unsafe partial class ViewportRenderer : IDisposable
{
    internal const int SceneBytes = 288;
    internal const TextureFormat DepthFormat = TextureFormat.Depth32Float;

    private readonly GpuDevice gpu;

    /// <summary>The GPU this viewport draws with.</summary>
    internal GpuDevice Gpu => gpu;
    // The device's errors, until this viewport is gone (the device holds it weakly).
    private readonly Action<string> failed;
    private Surface? surface;
    // The window the swap chain shows in, for its surface to be made again (SwapChainRecovery).
    private readonly nint window, module;
    private readonly SwapChainRecovery swapChain = new();
    private readonly Adapter adapter;
    private readonly Device device;
    private readonly Queue queue;
    private Buffer sceneBuffer= null!;
    private BindGroupLayout sceneLayout= null!;
    private BindGroup sceneGroup= null!;
    private RenderPipeline backdrop= null!;
    private RenderPipeline meshes= null!;
    private RenderPipeline lines= null!;
    private RenderPipeline overlayLines = null!;
    private RenderPipeline overlayMeshes = null!;
    private RenderPipeline gizmoMeshes = null!;
    private RenderPipeline boneMeshes = null!;
    private Buffer? boneBuffer;
    private uint boneCount;
    private Buffer? solidBuffer;
    private uint solidCount;
    private Buffer? gizmoBuffer;
    private uint gizmoCount, gizmoSolidCount;

    /// <summary>How much of a drawable's solid collision covers it: enough to read, the model still seen through.</summary>
    private const double SolidOpacity = .75;
    private Buffer? overlayBuffer;
    private uint overlayCount;
    // The swap chain's format, and the sRGB view of it that frames are shown through; frames are drawn to a texture of
    // their own first (ViewportRenderer.Antialiasing.cs), in the frame format every pass's pipeline is made for.
    private readonly TextureFormat surfaceFormat;

    // How the window's surface can present (Fifo always), and whether frames are unlocked.
    private readonly PresentMode[] presentModes = [PresentMode.Fifo];
    private bool unlockedFrameRate;
    private readonly TextureFormat presentFormat;
    private readonly TextureFormat viewFormat = FrameFormat;
    private readonly float[] scene = new float[SceneBytes / sizeof(float)];
    private Texture? depth;
    private TextureView? depthView;
    private Buffer? vertexBuffer;
    private uint vertexCount;
    private Buffer? segmentBuffer;
    private uint segmentCount;
    private Vector3 origin;
    private int width;
    private int height;
    private bool disposed;
    private string? error;

    public ViewportRenderer(nint window, nint module, int width, int height) : this(GpuDevice.Shared, window, module, width, height)
    {
    }

    /// <summary>A viewport with no window: it only compiles the pipelines, for <see cref="GpuDevice.WarmUp"/>.</summary>
    internal ViewportRenderer(GpuDevice gpu) : this(gpu, 0, 0, 1, 1)
    {
    }

    private ViewportRenderer(GpuDevice gpu, nint window, nint module, int width, int height)
    {
        this.gpu = gpu;
        adapter = gpu.Adapter;
        device = gpu.Device;
        queue = gpu.Queue;
        compressedTextures = gpu.CompressedTextures;
        failed = message => error ??= message;
        gpu.Listen(failed);
        // Made while the background warm-up isn't using the device, which then has the pipelines ready.
        lock (gpu.Gate)
        {
            this.window = window;
            this.module = module;
            if (window != 0)
            {
                surface = CreateSurface();
                // Colours are blended in linear light and stored as sRGB. A swap chain that can't be sRGB itself is
                // drawn through an sRGB view of it.
                SurfaceCapabilities capabilities = surface.GetCapabilities(adapter) ?? throw new NotSupportedException("The window's capabilities are unknown.");
                ReadOnlySpan<TextureFormat> formats = capabilities.Formats;
                presentModes = [.. capabilities.PresentModes];
                surfaceFormat = formats.Contains(TextureFormat.BGRA8UnormSrgb) ? TextureFormat.BGRA8UnormSrgb
                    : formats.Contains(TextureFormat.BGRA8Unorm) ? TextureFormat.BGRA8Unorm
                    : formats.Contains(TextureFormat.RGBA8Unorm) ? TextureFormat.RGBA8Unorm
                    : throw new NotSupportedException("The window offers no 8-bit colour format.");
            }
            else
            {
                // A window's usual format, so the pipelines compiled for it are the ones a window needs.
                surfaceFormat = TextureFormat.BGRA8UnormSrgb;
            }
            presentFormat = surfaceFormat switch
            {
                TextureFormat.BGRA8Unorm => TextureFormat.BGRA8UnormSrgb,
                TextureFormat.RGBA8Unorm => TextureFormat.RGBA8UnormSrgb,
                _ => surfaceFormat,
            };
            Create(width, height);
        }
    }

    private Surface CreateSurface()
    {
        return gpu.Instance.CreateSurface(window, module) ?? throw new InvalidOperationException("WebGPU can't draw into this window.");
    }

    private void Create(int width, int height)
    {
        gameLighting = [.. Core.GameCatalog.Modules.Select(module => module.CreateLighting(this)).OfType<GameLighting>()];
        textureLayer = gameLighting.Select(lighting => lighting.TextureLayer).FirstOrDefault(layer => layer is not null);
        CheckLightBlocks();
        CreateMaterialFamilies();
        sceneBuffer = device.CreateBuffer(new BufferDescriptor { Size = SceneBytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        BindGroupLayout layout = sceneLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Vertex | ShaderStage.Fragment | ShaderStage.Compute,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = SceneBytes },
                },
            ],
        });
        sceneGroup = device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = layout,
            Entries = [new BindGroupEntry { Binding = 0, Buffer = sceneBuffer, Size = SceneBytes }],
        });
        PipelineLayout pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [layout] });

        // The backdrop goes first and behind everything: it neither tests nor writes depth.
        Lazy<ShaderModule> backdropShader = new(() => device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "scene/backdrop", Code = Module("scene/backdrop") }));
        backdrop = gpu.Pipeline($"backdrop/{viewFormat}", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
        {
            Layout = pipelineLayout,
            Vertex = new VertexState { Module = backdropShader.Value, EntryPoint = "vs_backdrop" },
            Fragment = new FragmentState
            {
                Module = backdropShader.Value,
                EntryPoint = "fs_backdrop",
                Targets = new[] { new ColorTargetState { Format = viewFormat } },
            },
            DepthStencil = new DepthStencilState { Format = DepthFormat, DepthWriteEnabled = OptionalBool.False, DepthCompare = CompareFunction.Always },
        }));
        // Meshes: nearer is greater in reversed Z. Both sides drawn, as collisions aren't wound consistently.
        Lazy<ShaderModule> meshShader = new(() => device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "scene/mesh", Code = Module("scene/mesh") }));
        // Over a drawable, its solid collision blends by a constant, the nearest surface only.
        RenderPipelineDescriptor Meshes(bool blended, string fragment = "fs_mesh") => new()
        {
            Layout = pipelineLayout,
            Vertex = new VertexState
            {
                Module = meshShader.Value,
                EntryPoint = "vs_mesh",
                Buffers = new[]
                {
                    new VertexBufferLayout
                    {
                        ArrayStride = ViewportVertex.Size,
                        Attributes = new[]
                        {
                            new VertexAttribute { ShaderLocation = 0, Offset = 0, Format = VertexFormat.Float32x3 },
                            new VertexAttribute { ShaderLocation = 1, Offset = 12, Format = VertexFormat.Float32x3 },
                            new VertexAttribute { ShaderLocation = 2, Offset = 24, Format = VertexFormat.Unorm8x4 },
                        },
                    },
                },
            },
            Fragment = new FragmentState
            {
                Module = meshShader.Value,
                EntryPoint = fragment,
                Targets = new[]
                {
                    blended
                        ? new ColorTargetState
                        {
                            Format = viewFormat,
                            Blend = new BlendState
                            {
                                Color = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Constant, DstFactor = BlendFactor.OneMinusConstant },
                                Alpha = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.Zero, DstFactor = BlendFactor.One },
                            },
                        }
                        : new ColorTargetState { Format = viewFormat },
                },
            },
            DepthStencil = new DepthStencilState { Format = DepthFormat, DepthWriteEnabled = OptionalBool.True, DepthCompare = CompareFunction.Greater },
        };
        meshes = gpu.Pipeline($"meshes/{viewFormat}", () => device.CreateRenderPipelineSync(Meshes(blended: false)));
        overlayMeshes = gpu.Pipeline($"overlay-meshes/{viewFormat}", () => device.CreateRenderPipelineSync(Meshes(blended: true)));
        // The world's gizmo: the same triangles in flat colours, blended by a constant (its see-through squares).
        gizmoMeshes = gpu.Pipeline($"gizmo-meshes/{viewFormat}", () => device.CreateRenderPipelineSync(Meshes(blended: true, "fs_flat")));
        // A model's bones: flat faces, lit, with light edges.
        boneMeshes = gpu.Pipeline($"bone-meshes/{viewFormat}", () => device.CreateRenderPipelineSync(Meshes(blended: false, "fs_bone")));
        // Lines over the meshes: tested against them, writing no depth. Each segment is one instance of six corners.
        Lazy<ShaderModule> lineShader = new(() => device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "scene/lines", Code = Module("scene/lines") }));
        RenderPipelineDescriptor Lines(bool depth) => new()
        {
            Layout = pipelineLayout,
            Vertex = new VertexState
            {
                Module = lineShader.Value,
                EntryPoint = "vs_line",
                Buffers = new[]
                {
                    new VertexBufferLayout
                    {
                        ArrayStride = ViewportSegment.Size,
                        StepMode = VertexStepMode.Instance,
                        Attributes = new[]
                        {
                            new VertexAttribute { ShaderLocation = 0, Offset = 0, Format = VertexFormat.Float32x3 },
                            new VertexAttribute { ShaderLocation = 1, Offset = 12, Format = VertexFormat.Float32x3 },
                            new VertexAttribute { ShaderLocation = 2, Offset = 24, Format = VertexFormat.Unorm8x4 },
                            new VertexAttribute { ShaderLocation = 3, Offset = 28, Format = VertexFormat.Float32 },
                        },
                    },
                },
            },
            Fragment = new FragmentState
            {
                Module = lineShader.Value,
                EntryPoint = "fs_line",
                Targets = new[] { new ColorTargetState { Format = viewFormat } },
            },
            DepthStencil = depth ? new DepthStencilState { Format = DepthFormat, DepthWriteEnabled = OptionalBool.False, DepthCompare = CompareFunction.GreaterEqual } : null,
        };
        lines = gpu.Pipeline($"lines/{viewFormat}", () => device.CreateRenderPipelineSync(Lines(depth: true)));
        // A drawable's overlays (its skeleton, bounds and lights): over everything, seen through the model.
        overlayLines = gpu.Pipeline($"overlay-lines/{viewFormat}", () => device.CreateRenderPipelineSync(Lines(depth: false)));
        CreateLighting();
        CreateSurfacePipelines();
        CreateAntialiasing();
        CreateOutline();
        Resize(width, height);
        ThrowIfFailed();
    }

    /// <summary>Draws a drawable faded, for what's drawn over it (its bones) to stand out.</summary>
    public bool Faded { get; set; }

    /// <summary>How much of a faded drawable is left.</summary>
    internal const float FadedShare = .5f;

    /// <summary>Draws a skeleton's shapes over a drawable, relative to its origin, in place of any before; none draws none.</summary>
    public void ShowBones(ReadOnlySpan<ViewportVertex> triangles)
    {
        boneBuffer?.Destroy();
        boneBuffer = null;
        boneCount = 0;
        if (triangles.Length == 0)
            return;
        boneBuffer = Upload(triangles, ViewportVertex.Size);
        boneCount = (uint)triangles.Length;
    }

    public OrbitCamera Camera { get; } = new();

    /// <summary>The ground grid's height: the bottom of what is framed.</summary>
    public float Ground { get; private set; }

    /// <summary>The GPU it draws with, as "name (backend)".</summary>
    public string AdapterName
    {
        get
        {
            AdapterInfo info = adapter.GetInfo();
            return $"{info.Device} ({info.BackendType})";
        }
    }

    /// <summary>Points the camera at a box in the world, from a distance that shows it whole, over a grid under it.</summary>
    public void Frame(Aabb3 box)
    {
        // A flat or tiny box still gets room to orbit.
        Camera.Frame(box.Center, Math.Max(box.Size.Length() / 2, .5f));
        Ground = box.Minimum.Z;
    }

    /// <summary>Turns the camera to a box, from a distance that shows it whole, leaving the ground where it is.</summary>
    public void Focus(Aabb3 box) => Camera.Frame(box.Center, Math.Max(box.Size.Length() / 2, .05f));

    /// <summary>Shows these triangles and lines in place of anything before; null shows none.</summary>
    public void Show(ViewportMesh? mesh)
    {
        // The GPU memory goes now, not whenever the handles are collected.
        vertexBuffer?.Destroy();
        segmentBuffer?.Destroy();
        vertexBuffer = segmentBuffer = null;
        vertexCount = segmentCount = 0;
        ClearSurfaces();
        if (mesh is null)
            return;
        origin = mesh.Origin;
        // What the mesh shows: its marks that the parts panel hides are left out.
        ViewportVertex[] vertices = mesh.ToArray();
        if (vertices.Length > 0)
        {
            vertexBuffer = Upload((ReadOnlySpan<ViewportVertex>)vertices, ViewportVertex.Size);
            vertexCount = (uint)vertices.Length;
        }
        ViewportSegment[] segments = mesh.SegmentArray();
        if (segments.Length > 0)
        {
            segmentBuffer = Upload((ReadOnlySpan<ViewportSegment>)segments, ViewportSegment.Size);
            segmentCount = (uint)segments.Length;
        }
    }

    /// <summary>
    /// Draws these triangles over everything in flat colours, as the world's gizmo, relative to the scene's origin (the
    /// eye in the world), in place of any before: the solid ones first, then the see-through ones over them, at
    /// <see cref="GizmoSeeThrough"/>. None draws none.
    /// </summary>
    public void ShowGizmo(ReadOnlySpan<ViewportVertex> solid, ReadOnlySpan<ViewportVertex> seeThrough)
    {
        gizmoBuffer?.Destroy();
        gizmoBuffer = null;
        gizmoCount = gizmoSolidCount = 0;
        if (solid.Length + seeThrough.Length == 0)
            return;
        gizmoBuffer = Upload((ReadOnlySpan<ViewportVertex>)[.. solid, .. seeThrough], ViewportVertex.Size);
        gizmoSolidCount = (uint)solid.Length;
        gizmoCount = (uint)(solid.Length + seeThrough.Length);
    }

    /// <summary>How much of the gizmo's see-through shapes shows over what's behind them.</summary>
    public const float GizmoSeeThrough = 0.5f;

    /// <summary>Draws these triangles over a drawable, its collision, relative to its origin, in place of any before; none draws none.</summary>
    public void ShowSolid(ReadOnlySpan<ViewportVertex> triangles)
    {
        solidBuffer?.Destroy();
        solidBuffer = null;
        solidCount = 0;
        if (triangles.Length == 0)
            return;
        solidBuffer = Upload(triangles, ViewportVertex.Size);
        solidCount = (uint)triangles.Length;
    }

    /// <summary>Draws these lines over a drawable, relative to its origin, in place of any before; none draws none.</summary>
    public void ShowOverlays(ReadOnlySpan<ViewportSegment> segments)
    {
        overlayBuffer?.Destroy();
        overlayBuffer = null;
        overlayCount = 0;
        if (segments.Length == 0)
            return;
        overlayBuffer = Upload(segments, ViewportSegment.Size);
        overlayCount = (uint)segments.Length;
    }

    internal Buffer Upload<T>(ReadOnlySpan<T> items, int size, BufferUsage usage = BufferUsage.Vertex) where T : unmanaged
    {
        Buffer buffer = device.CreateBuffer(new BufferDescriptor
        {
            // Writes go in multiples of four bytes.
            Size = ((ulong)items.Length * (ulong)size + 3) & ~3UL,
            Usage = usage | BufferUsage.CopyDst,
        });
        queue.WriteBuffer(buffer, 0, items);
        return buffer;
    }

    /// <summary>
    /// Whether frames are shown as soon as they're drawn, tearing allowed, rather than at the display's next refresh: the
    /// surface presents immediately where it can, else into a mailbox, else (where it can only wait) as before. Set, the
    /// swap chain is configured again.
    /// </summary>
    public bool UnlockedFrameRate
    {
        get => unlockedFrameRate;
        set
        {
            if (unlockedFrameRate == value)
                return;
            unlockedFrameRate = value;
            if (width > 0 && height > 0)
                Resize(width, height);
        }
    }

    /// <summary>How the window's surface can present.</summary>
    internal IReadOnlyList<PresentMode> SurfacePresentModes => presentModes;

    /// <summary>How the surface presents: in step with the display, or as unlocked as it can.</summary>
    internal PresentMode SurfacePresentMode => !unlockedFrameRate ? PresentMode.Fifo
        : presentModes.Contains(PresentMode.Immediate) ? PresentMode.Immediate
        : presentModes.Contains(PresentMode.Mailbox) ? PresentMode.Mailbox : PresentMode.Fifo;

    /// <summary>Reconfigures the swap chain for a window resized to these pixels; an empty window draws nothing.</summary>
    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            this.width = this.height = 0;
            return;
        }
        this.width = width;
        this.height = height;
        ConfigureSurface();
        depth?.Destroy();
        depth = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.RenderAttachment,
            Dimension = TextureDimension.D2,
            Size = new Extent3D((uint)width, (uint)height),
            Format = DepthFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        depthView = depth.CreateView();
        CreateHdr();
        CreateAntialiasingTargets();
        CreateOutlineTargets();
    }

    // The swap chain at the window's size, as last resized; the frame's own targets stay as they are.
    private void ConfigureSurface() => surface?.Configure(new SurfaceConfiguration
    {
        Device = device,
        Format = surfaceFormat,
        ViewFormats = surfaceFormat == presentFormat ? [] : [presentFormat],
        Width = (uint)width,
        Height = (uint)height,
        PresentMode = SurfacePresentMode,
    });

    // The window's swap chain made anew: let go of, then configured again, which builds a new one. Never a new surface
    // for the window instead: a second surface for a window loses the GPU device, for good.
    internal void RecreateSurface()
    {
        surface?.Unconfigure();
        ConfigureSurface();
    }

    /// <summary>The frames in a row the window's swap chain gave nothing to draw into.</summary>
    internal int MissedFrames => swapChain.Missed;

    /// <summary>
    /// Draws and presents a frame; whether it did. One the swap chain gives no texture for isn't drawn: it sets the
    /// swap chain up again, and makes the window's surface again when that doesn't help (<see cref="SwapChainRecovery"/>).
    /// </summary>
    public bool Draw()
    {
        if (disposed || width == 0 || height == 0 || depthView is null || surface is null)
            return false;
        ThrowIfFailed();
        WriteScene();
        SurfaceTexture frame = surface.GetCurrentTexture();
        SwapChainStep step = swapChain.Next(frame.Status, frame.Texture is not null);
        if (step != SwapChainStep.Draw && frame.Texture is { } unused)
            unused.Dispose();
        switch (step)
        {
            case SwapChainStep.Skip:
                return false;
            case SwapChainStep.Configure:
                ConfigureSurface();
                return false;
            case SwapChainStep.Recreate:
                RecreateSurface();
                return false;
            case SwapChainStep.Fail when frame.Status == SurfaceGetCurrentTextureStatus.Error:
                // Its device lost: every surface of the process gives errors from then on.
                gpu.Lose("the window's swap chain gives errors");
                throw new InvalidOperationException(GpuDevice.LostMessage);
            case SwapChainStep.Fail:
                throw new InvalidOperationException($"The window's swap chain gave nothing to draw into ({frame.Status}) for {swapChain.Missed} frames in a row.");
        }
        Texture texture = frame.Texture!;
        TextureView view = texture.CreateView(new TextureViewDescriptor
        {
            Format = presentFormat,
            Dimension = TextureViewDimension.D2,
            MipLevelCount = 1,
            ArrayLayerCount = 1,
            Aspect = TextureAspect.All,
        });
        Render(view);
        surface.Present();
        (frameBefore, lastFrame) = (lastFrame, device.Submitted);
        // The frame's texture and view go now, not when the collector gets to them.
        view.Dispose();
        texture.Dispose();
        return true;
    }

    // The last submits of the window's last two frames.
    private ulong frameBefore, lastFrame;

    // Since when the screen has had no room for a frame with the GPU done with them all; 0 while it isn't so.
    private long stuck;

    /// <summary>
    /// Waits up to <paramref name="milliseconds"/> for the GPU to be done with the frame before the last one, and for the
    /// screen to have room for the next; whether a frame can be drawn without waiting for either.
    /// </summary>
    internal bool WaitForRoom(int milliseconds)
    {
        if (surface is null)
            return true;
        long began = Stopwatch.GetTimestamp();
        if (!device.WaitFor(frameBefore, milliseconds))
            return false;
        int left = Math.Max(0, milliseconds - (int)Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        if (surface.WaitForRoom(left))
        {
            stuck = 0;
            return true;
        }
        // Frames done but never shown, as of a window the system stopped showing: drawn all the same after a while, or
        // the view would never be drawn again.
        if (!device.WaitFor(lastFrame, 0))
            stuck = 0;
        else if (stuck == 0)
            stuck = began;
        else if (Stopwatch.GetElapsedTime(stuck).TotalSeconds > .5)
        {
            stuck = 0;
            return true;
        }
        return false;
    }

    /// <summary>A colour, in linear light, drawn behind a drawable in place of the sky and the ground's grid; null draws those.</summary>
    internal Vector3? Background { get; set; }

    /// <summary>
    /// Draws a frame to a target in the window's format (the window's own, or a test's), with the scene as last
    /// written.
    /// </summary>
    internal void Render(TextureView target)
    {
        // What the GPU finished since the last frame: its buffer maps call back (the lens flare's counts), and what
        // nothing uses any more is let go.
        device.Poll();
        CommandEncoder encoder = device.CreateCommandEncoder();
        // A drawable's shadow first: the ground under it and the drawable itself both read it. A world's casters into
        // the cascades due this frame, once its visibility has culled them.
        bool drawable = surfaceVertices is not null && surfaceParts.Length > 0;
        bool lit = drawable || worldShown;
        bool worldShadows = worldShown && Shadows && key.Direction.Z > 0;
        if (lit)
        {
            WriteLocalLights(encoder);
            WriteLight(drawable ? Shadows : worldShadows);
            if (drawable && Shadows)
                DrawShadow(encoder);
        }
        if (worldShown)
        {
            worldShadowDraws = worldViewDraws = 0;
            if (!worldShadows)
                SkipWorldShadows();
            UpdateWorldVisibility(worldCascades, worldShadows);
            if (worldShadows)
                DrawWorldShadows(encoder);
            DrawLocalShadows(encoder);
        }
        RenderPassEncoder pass = encoder.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments =
            [
                new RenderPassColorAttachment
                {
                    View = frameView!,
                    LoadOp = LoadOp.Clear,
                    StoreOp = StoreOp.Store,
                    ClearValue = Background is { } colour ? new Color(colour.X, colour.Y, colour.Z, 1) : new Color(0, 0, 0, 1),
                },
            ],
            // Reversed Z: cleared to zero, infinitely far.
            DepthStencilAttachment = new RenderPassDepthStencilAttachment
            {
                View = depthView,
                DepthLoadOp = LoadOp.Clear,
                DepthStoreOp = StoreOp.Discard,
                DepthClearValue = 0,
            },
        });
        pass.SetBindGroup(0, sceneGroup);
        if (Background is null)
        {
            pass.SetPipeline(backdrop);
            pass.Draw(3);
        }
        if (drawable && Shadows)
            DrawGroundShadow(pass);
        if (vertexBuffer is not null)
        {
            pass.SetPipeline(meshes);
            pass.SetVertexBuffer(0, vertexBuffer);
            pass.Draw(vertexCount);
        }
        if (segmentBuffer is not null)
        {
            pass.SetPipeline(lines);
            pass.SetVertexBuffer(0, segmentBuffer);
            pass.Draw(6, segmentCount);
        }
        pass.End();
        // Drawables in HDR, reflecting the scene as it is from the camera, then tone-mapped over the backdrop.
        if (lit)
        {
            DrawSceneReflections(encoder);
            // The world's game's own passes, and its sky (World/WorldPasses.cs).
            WorldPasses? passes = ShownPasses;
            bool sky = passes is not null && passes.Prepare(encoder);
            RenderPassEncoder hdrPass = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = HdrAttachments(clear: true),
                DepthStencilAttachment = new RenderPassDepthStencilAttachment
                {
                    View = hdrDepthView!,
                    DepthLoadOp = LoadOp.Clear,
                    // Kept: the water reads it, after the world's solid surfaces.
                    DepthStoreOp = StoreOp.Store,
                    DepthClearValue = 0,
                },
            });
            hdrPass.SetBindGroup(0, sceneGroup);
            hdrPass.SetBindGroup(2, lightGroup!);
            // A world's sky first, behind it: the frame is then covered.
            if (sky)
                passes!.DrawSky(hdrPass);
            if (drawable)
                hdrPass = DrawSurfaces(hdrPass, encoder: encoder);
            if (worldShown)
                hdrPass = DrawWorld(hdrPass, encoder);
            hdrPass.End();
            if (worldShown)
                CopyOcclusionDepth(encoder);
            // What the game draws over everything before the post-process (GTA V's coronas and lens flare).
            if (sky)
                passes!.DrawOver(encoder);
            // Then the families' sub-sampled cut-outs are blended with what is behind them (GTA V's).
            foreach (MaterialFamily family in Families)
                family.CombineAfterOver(encoder, drawable);
            MeasureFrame(encoder);
            if (Bloom)
                DrawBloom(encoder);
            RenderPassEncoder mapped = encoder.BeginRenderPass(new RenderPassDescriptor
            {
                ColorAttachments = [new RenderPassColorAttachment { View = frameView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
            });
            foreach (GameLighting lighting in gameLighting)
                lighting.WriteToneMap();
            ToneMapPass toneMapPass = ShownToneMap;
            mapped.SetPipeline(toneMapPass.Pipeline);
            mapped.SetBindGroup(0, sceneGroup);
            mapped.SetBindGroup(1, toneMapPass.Group!);
            mapped.SetBindGroup(2, lightGroup!);
            mapped.Draw(3);
            mapped.End();
            DrawOutline(encoder);
            if (worldShown)
                DrawWorldOutline(encoder);
            // The solid collision over the model, its nearest surface only, then the lines over everything.
            if (solidBuffer is not null)
            {
                RenderPassEncoder solid = encoder.BeginRenderPass(new RenderPassDescriptor
                {
                    ColorAttachments = [new RenderPassColorAttachment { View = frameView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
                    DepthStencilAttachment = new RenderPassDepthStencilAttachment
                    {
                        View = depthView,
                        DepthLoadOp = LoadOp.Clear,
                        DepthStoreOp = StoreOp.Discard,
                        DepthClearValue = 0,
                    },
                });
                solid.SetBindGroup(0, sceneGroup);
                solid.SetPipeline(overlayMeshes);
                solid.SetBlendConstant(new Color(SolidOpacity, SolidOpacity, SolidOpacity, SolidOpacity));
                solid.SetVertexBuffer(0, solidBuffer);
                solid.Draw(solidCount);
                solid.End();
            }
            // The gizmo over everything: its own depth, so its parts hide one another but nothing else hides it.
            if (gizmoBuffer is not null)
            {
                RenderPassEncoder gizmo = encoder.BeginRenderPass(new RenderPassDescriptor
                {
                    ColorAttachments = [new RenderPassColorAttachment { View = frameView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
                    DepthStencilAttachment = new RenderPassDepthStencilAttachment
                    {
                        View = depthView,
                        DepthLoadOp = LoadOp.Clear,
                        DepthStoreOp = StoreOp.Discard,
                        DepthClearValue = 0,
                    },
                });
                gizmo.SetBindGroup(0, sceneGroup);
                gizmo.SetPipeline(gizmoMeshes);
                gizmo.SetVertexBuffer(0, gizmoBuffer);
                if (gizmoSolidCount > 0)
                {
                    gizmo.SetBlendConstant(new Color(1, 1, 1, 1));
                    gizmo.Draw(gizmoSolidCount);
                }
                if (gizmoCount > gizmoSolidCount)
                {
                    gizmo.SetBlendConstant(new Color(GizmoSeeThrough, GizmoSeeThrough, GizmoSeeThrough, GizmoSeeThrough));
                    gizmo.Draw(gizmoCount - gizmoSolidCount, 1, gizmoSolidCount);
                }
                gizmo.End();
            }
            if (overlayBuffer is not null)
            {
                RenderPassEncoder lined = encoder.BeginRenderPass(new RenderPassDescriptor
                {
                    ColorAttachments = [new RenderPassColorAttachment { View = frameView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
                });
                lined.SetBindGroup(0, sceneGroup);
                lined.SetPipeline(overlayLines);
                lined.SetVertexBuffer(0, overlayBuffer);
                lined.Draw(6, overlayCount);
                lined.End();
            }
            // The bones over the lines between them: their own depth, so they hide one another and the model none.
            if (boneBuffer is not null)
            {
                RenderPassEncoder bones = encoder.BeginRenderPass(new RenderPassDescriptor
                {
                    ColorAttachments = [new RenderPassColorAttachment { View = frameView!, LoadOp = LoadOp.Load, StoreOp = StoreOp.Store }],
                    DepthStencilAttachment = new RenderPassDepthStencilAttachment
                    {
                        View = depthView,
                        DepthLoadOp = LoadOp.Clear,
                        DepthStoreOp = StoreOp.Discard,
                        DepthClearValue = 0,
                    },
                });
                bones.SetBindGroup(0, sceneGroup);
                bones.SetPipeline(boneMeshes);
                bones.SetVertexBuffer(0, boneBuffer);
                bones.Draw(boneCount);
                bones.End();
            }
        }
        // Anti-aliased, then to the window.
        Antialias(encoder);
        Present(encoder, target);
        queue.Submit(encoder.Finish());
        worldPasses?.Submitted();
        MapOcclusionDepth();
    }

    /// <summary>Draws a frame offscreen, to a target in the window's format: an object's picture, or a test's.</summary>
    internal void RenderTo(TextureView target)
    {
        ThrowIfFailed();
        WriteScene();
        Render(target);
    }

    /// <summary>The view's width over its height.</summary>
    internal float Aspect => (float)width / Math.Max(height, 1);

    /// <summary>The format frames go to the window in: what <see cref="RenderTo"/> needs.</summary>
    internal TextureFormat PresentFormat => presentFormat;

    // The view the last frame was drawn with, from the scene's origin.
    private Matrix4x4 sceneViewProjection;

    // The camera the scene was last written for, which what's drawn beside a frame is drawn from.
    private readonly OrbitCamera sceneCamera = new();

    /// <summary>The view the last frame was drawn with and the origin it's relative to, for tests.</summary>
    internal (Matrix4x4 ViewProjection, Vector3 Origin) SceneView => (sceneViewProjection, origin);

    private void WriteScene()
    {
        float aspect = (float)width / height;
        Span<float> values = scene;
        // The world is drawn relative to the camera: its origin moves to the camera before the view is made from it, or
        // a moving camera's frame would be drawn from where the camera was the frame before.
        if (worldShown)
            origin = Camera.Eye;
        sceneViewProjection = Camera.ViewProjection(aspect, origin);
        sceneCamera.Restore(Camera.Current);
        var matrix = sceneViewProjection;
        MemoryMarshal.Write(MemoryMarshal.AsBytes(values), in matrix);
        Span<Vector4> vectors = MemoryMarshal.Cast<float, Vector4>(values[16..]);
        vectors[0] = new Vector4(Camera.Eye, 0);
        vectors[1] = new Vector4(Camera.Forward, 0);
        vectors[2] = new Vector4(Camera.Right, 0);
        vectors[3] = new Vector4(Camera.Up, 0);
        // The ground under what is framed, its grid a power of ten about a tenth of its size.
        vectors[4] = new Vector4(aspect, OrbitCamera.TanHalf, Ground, GridSpacing(Camera.Radius));
        ViewportPalette.Linear().CopyTo(vectors[5..]);
        vectors[7].W = Faded && !worldShown ? FadedShare : 1;
        if (worldShown)
        {
            // The world stands on its own ground: the grid goes.
            for (int line = 8; line <= 11; line++)
                vectors[line].W = 0;
        }
        vectors[12] = new Vector4(origin, 0);
        // The window's size, then the HDR target's, which the drawables are drawn at.
        vectors[13] = new Vector4(width, height, hdrWidth, hdrHeight);
        queue.WriteBuffer(sceneBuffer, 0, (ReadOnlySpan<float>)values);
    }

    /// <summary>The minor grid's spacing for something of this radius: the power of ten at or under a tenth of its width.</summary>
    internal static float GridSpacing(float radius) => MathF.Pow(10, MathF.Floor(MathF.Log10(Math.Max(radius / 5, .1f))));

    private void ThrowIfFailed()
    {
        if (error is { } message)
        {
            error = null;
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>
    /// A shader module's source, by its name in a modules list (Rendering/Shaders/modules.txt, or a game's
    /// Shaders/modules.txt): the .wgsl files listed there, joined with a newline between each (WGSL has no includes). A
    /// Direct3D 12 build compiles every module of a project's list as that project is built.
    /// </summary>
    internal static string Module(string name) => Listed().TryGetValue(name, out string[]? files)
        ? string.Join("\n", files.Select(Read))
        : throw new KeyNotFoundException($"No shader module is named {name} in the engine's or the games' modules lists.");

    /// <summary>The names of every shader module in the engine's and the games' modules lists.</summary>
    internal static IEnumerable<string> ModuleNames => Listed().Keys;

    private static Dictionary<string, string[]> Listed()
    {
        lock (Modules)
        {
            if (Modules.Count == 0)
                // The engine's list and each game's.
                foreach (System.Reflection.Assembly assembly in ShaderAssemblies)
                {
                    using Stream? stream = assembly.GetManifestResourceStream("HikariHopper.Shaders.modules.txt");
                    if (stream is null)
                        continue;
                    using var reader = new StreamReader(stream);
                    foreach (string line in reader.ReadToEnd().Split('\n'))
                    {
                        string entry = line.Trim();
                        if (entry.Length == 0 || entry[0] == '#')
                            continue;
                        int equals = entry.IndexOf('=');
                        Modules[entry[..equals].Trim()] = entry[(equals + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    }
                }
            return Modules;
        }
    }

    private static readonly Dictionary<string, string[]> Modules = [];

    /// <summary>A shader file (or a file beside the shaders, such as "Scene/timecycle.json") by its folder and name, from the engine or the game that has it.</summary>
    internal static string Read(string name)
    {
        foreach (System.Reflection.Assembly assembly in ShaderAssemblies)
            if (assembly.GetManifestResourceStream("HikariHopper.Shaders." + name) is { } stream)
                using (stream)
                using (var reader = new StreamReader(stream))
                    return reader.ReadToEnd();
        throw new FileNotFoundException(name);
    }

    /// <summary>
    /// The assemblies the shaders are in: the engine's (the shared ones), each registered game's (its own, and its modules
    /// made with the shared ones, Core.GameCatalog), and the one that started the process (the tests' own modules).
    /// </summary>
    internal static IReadOnlyList<System.Reflection.Assembly> ShaderAssemblies => shaderAssemblies ??=
        [.. new[] { typeof(ViewportRenderer).Assembly }
            .Concat(Core.GameCatalog.Modules.Select(module => module.GetType().Assembly))
            .Append(System.Reflection.Assembly.GetEntryAssembly())
            .OfType<System.Reflection.Assembly>().Distinct()];

    private static IReadOnlyList<System.Reflection.Assembly>? shaderAssemblies;

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        // The rest is released with its handles; the swap chain lets go of the window now.
        depth?.Destroy();
        hdr?.Destroy();
        hdrDepth?.Destroy();
        subSampled?.Destroy();
        DestroyAmbientOcclusionTargets();
        bloom?.Destroy();
        bloomUnfiltered?.Destroy();
        cornersBuffer?.Destroy();
        shadowMap?.Destroy();
        DestroyLocalShadows();
        DestroyOcclusion();
        vertexBuffer?.Destroy();
        segmentBuffer?.Destroy();
        DisposeAntialiasing();
        DestroyOutline();
        ClearWorld();
        foreach (GameLighting lighting in gameLighting)
            lighting.Dispose();
        ClearSurfaces();
        if (surface is not null)
        {
            surface.Unconfigure();
            surface.Dispose();
            surface = null;
        }
    }
}
