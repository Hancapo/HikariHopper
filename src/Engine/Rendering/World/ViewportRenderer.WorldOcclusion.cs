using HikariHopper.Gpu;
using HikariHopper.Rendering.World;
using Buffer = HikariHopper.Gpu.Buffer;

namespace HikariHopper.Rendering;

// The world's placements hidden behind what's drawn, left out before they're listed (WorldOcclusion): each frame's depth in
// tiles is copied for the CPU, which has it two or three frames later and never waits for it. A view at rest is culled once
// more, with its own depth, and then no more is copied until something changes.
internal sealed unsafe partial class ViewportRenderer
{
    // The tiles across, near enough: ten pixels each at 2560.
    private const int OcclusionTiles = 256;

    private const int OcclusionReadbacks = 4;

    private enum OcclusionReadback { Free, Copied, Mapping }

    private sealed class OcclusionCopy
    {
        internal Buffer? Buffer;
        internal OcclusionReadback State;
        internal int Width, Height;
        internal float Near;
        internal OcclusionView View;

        // The visibility the frame was drawn with (hidingUpdate), and how its map ended, as its callback says: nought
        // while under way, one mapped, two failed.
        internal long Update;
        internal int Ended;
    }

    private readonly WorldOcclusion hiding = new();
    private readonly OcclusionCopy[] hidingCopies = [.. Enumerable.Range(0, OcclusionReadbacks).Select(_ => new OcclusionCopy())];
    private Buffer? hidingGrid, hidingTiles;
    private BindGroupLayout? hidingLayout;
    private BindGroup? hidingGroup;
    private TextureView? hidingDepth;
    private ComputePipeline? hidingPipeline;

    // The visibility's updates, counted; the one whose frame's depth is held, the one it was last culled with, and the
    // first of the world shown.
    private long hidingUpdate, hidingHeld = -1, hidingCulledWith = -1, hidingFirst;

    /// <summary>Whether the world's placements hidden behind others are left out: the window's view, not a picture's or a test's.</summary>
    public bool OcclusionCulling { get; set; }

    private OcclusionView OcclusionViewNow => new(Camera.Eye, Camera.Forward, Camera.Right, Camera.Up, OrbitCamera.TanHalf * Aspect, OrbitCamera.TanHalf);

    // Whether a view that hasn't changed is to be culled again: with the depth of its own frame, once that's here.
    private bool OcclusionSettles => OcclusionCulling && hidingHeld == hidingUpdate && hidingCulledWith != hidingUpdate;

    // The newest depth that has come back.
    private void ReadOcclusionDepth()
    {
        foreach (OcclusionCopy copy in hidingCopies)
        {
            if (copy.State != OcclusionReadback.Mapping || Volatile.Read(ref copy.Ended) is var ended && ended == 0)
                continue;
            copy.State = OcclusionReadback.Free;
            if (ended != 1)
                continue;
            if (copy.Update >= hidingFirst && copy.Update >= hidingHeld)
            {
                copy.Buffer!.GetConstMappedRange<bool, float>(0, (nuint)(copy.Width * copy.Height), depths =>
                {
                    hiding.Take(depths, copy.Near, copy.Width, copy.Height, copy.View);
                    return true;
                });
                hidingHeld = copy.Update;
            }
            copy.Buffer!.Unmap();
        }
    }

    // The frame's depth in tiles into a buffer the CPU reads later, unless the view has been culled with its own already.
    private void CopyOcclusionDepth(CommandEncoder encoder)
    {
        if (!OcclusionCulling || hidingCulledWith == hidingUpdate || Array.Find(hidingCopies, copy => copy.State == OcclusionReadback.Free) is not { } free)
            return;
        int pixels = (hdrWidth + OcclusionTiles - 1) / OcclusionTiles, across = (hdrWidth + pixels - 1) / pixels, down = (hdrHeight + pixels - 1) / pixels;
        ulong bytes = (ulong)(across * down) * sizeof(float);
        if (hidingPipeline is null)
        {
            hidingLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
            {
                Entries =
                [
                    new BindGroupLayoutEntry
                    {
                        Binding = 0,
                        Visibility = ShaderStage.Compute,
                        Texture = new TextureBindingLayout { SampleType = TextureSampleType.Depth, ViewDimension = TextureViewDimension.D2 },
                    },
                    new BindGroupLayoutEntry { Binding = 1, Visibility = ShaderStage.Compute, Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = 32 } },
                    new BindGroupLayoutEntry { Binding = 2, Visibility = ShaderStage.Compute, Buffer = new BufferBindingLayout { Type = BufferBindingType.Storage } },
                ],
            });
            hidingPipeline = gpu.Compute("world/depth-tiles", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [hidingLayout] }),
                Compute = new ComputeState
                {
                    Module = device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "world/depth-tiles", Code = Module("world/depth-tiles") }),
                    EntryPoint = "cs_depth_tiles",
                },
            }));
            hidingGrid = device.CreateBuffer(new BufferDescriptor { Size = 32, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        }
        if (!ReferenceEquals(hidingDepth, hdrDepthView))
        {
            // A new depth target: its size may be another too.
            hidingTiles?.Destroy();
            hidingTiles = device.CreateBuffer(new BufferDescriptor { Size = bytes, Usage = BufferUsage.Storage | BufferUsage.CopySrc });
            hidingGroup = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = hidingLayout!,
                Entries =
                [
                    new BindGroupEntry { Binding = 0, TextureView = hdrDepthView! },
                    new BindGroupEntry { Binding = 1, Buffer = hidingGrid!, Size = 32 },
                    new BindGroupEntry { Binding = 2, Buffer = hidingTiles, Size = bytes },
                ],
            });
            hidingDepth = hdrDepthView;
        }
        if (free.Buffer is null || free.Buffer.GetSize() != bytes)
        {
            free.Buffer?.Destroy();
            free.Buffer = device.CreateBuffer(new BufferDescriptor { Size = bytes, Usage = BufferUsage.CopyDst | BufferUsage.MapRead });
        }
        queue.WriteBuffer(hidingGrid!, 0, (ReadOnlySpan<uint>)[(uint)hdrWidth, (uint)hdrHeight, (uint)across, (uint)down, (uint)pixels, 0, 0, 0]);
        ComputePassEncoder pass = encoder.BeginComputePass();
        pass.SetPipeline(hidingPipeline);
        pass.SetBindGroup(0, hidingGroup!);
        pass.DispatchWorkgroups((uint)(across + 7) / 8, (uint)(down + 7) / 8);
        pass.End();
        encoder.CopyBufferToBuffer(hidingTiles!, 0, free.Buffer, 0, bytes);
        (free.State, free.Width, free.Height, free.Near, free.View, free.Update) = (OcclusionReadback.Copied, across, down, Camera.Near, OcclusionViewNow, hidingUpdate);
    }

    // Asks for the depth copied once its frame is submitted; it's read on a later one, never waited for.
    private void MapOcclusionDepth()
    {
        foreach (OcclusionCopy copy in hidingCopies)
            if (copy.State == OcclusionReadback.Copied)
            {
                copy.State = OcclusionReadback.Mapping;
                Volatile.Write(ref copy.Ended, 0);
                copy.Buffer!.Map(MapMode.Read, (status, _) => Volatile.Write(ref copy.Ended, status == MapAsyncStatus.Success ? 1 : 2));
            }
    }

    // Another world, or none: nothing drawn so far says what hides what.
    private void ForgetOcclusion()
    {
        hiding.Clear();
        hidingFirst = ++hidingUpdate;
        hidingHeld = hidingCulledWith = -1;
    }

    private void DestroyOcclusion()
    {
        hidingTiles?.Destroy();
        hidingGrid?.Destroy();
        foreach (OcclusionCopy copy in hidingCopies)
            copy.Buffer?.Destroy();
    }
}
