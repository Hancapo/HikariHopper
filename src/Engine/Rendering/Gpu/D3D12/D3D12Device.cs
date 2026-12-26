using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.D3D12MemoryAllocator;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;
using Vortice.DXGI;
using D3DAllocation = Vortice.D3D12MemoryAllocator.Allocation;
using DxgiFormat = Vortice.DXGI.Format;

namespace HikariHopper.Gpu;

/// <summary>
/// An object of the GPU layer this app holds: let go of once, when disposed, or by its finalizer when it's no longer
/// reachable. What the GPU may still be using isn't freed then but retired to its device, which frees it once the GPU is
/// done with it (see <see cref="D3D12Life"/>).
/// </summary>
public abstract class GpuObject : IDisposable
{
    private int released;

    private protected GpuObject()
    {
    }

    private protected abstract void Release();

    public void Dispose()
    {
        Free();
        GC.SuppressFinalize(this);
    }

    ~GpuObject() => Free();

    private void Free()
    {
        if (Interlocked.Exchange(ref released, 1) == 0)
            Release();
    }
}

/// <summary>
/// Something the GPU may use, freed only when nothing can any more: it's been let go of, no command list still being
/// recorded (or recorded and not yet submitted) uses it, and the GPU has finished the last submit that did.
/// </summary>
internal abstract class D3D12Life
{
    // Every life not yet freed, held here so the COM wrappers it frees aren't left to their own finalizers: an app
    // object let go of without being disposed is finalized along with them, in no order, and would retire a life
    // whose resource was already released.
    private static readonly ConcurrentDictionary<D3D12Life, byte> Alive = new();

    private protected D3D12Life() => Alive.TryAdd(this, 0);

    /// <summary>Frees it now (the GPU is done with it).</summary>
    internal void FreeNow()
    {
        Free();
        Alive.TryRemove(this, out _);
    }

    /// <summary>The serial of the last submit that used it.</summary>
    internal ulong LastUse;

    /// <summary>The command list that last held it (<see cref="Recorder"/>'s id): held again by it at no cost.</summary>
    internal int Holder;

    /// <summary>Command lists that use it and haven't been submitted.</summary>
    internal int Recording;

    internal bool Released;

    private protected abstract void Free();
}

/// <summary>A COM object kept until the GPU is done with it.</summary>
internal sealed class ComLife(IDisposable item) : D3D12Life
{
    private protected override void Free() => item.Dispose();
}

public sealed class Instance : GpuObject
{
    private static int pixLoaded;
    private readonly ConcurrentDictionary<string, int> live = new();
    private readonly List<Device> devices = [];

    private Instance(IDXGIFactory6 factory, bool debug)
    {
        Factory = factory;
        Debug = debug;
        Tearing = factory.PresentAllowTearing;
    }

    internal IDXGIFactory6 Factory { get; }

    /// <summary>Whether Direct3D 12's debug layer checks what's done (HIKARI_D3D12_DEBUG=1).</summary>
    internal bool Debug { get; }

    /// <summary>Whether the display can show frames as soon as they're presented, tearing.</summary>
    internal bool Tearing { get; }

    /// <summary>
    /// An instance of Direct3D 12. With <paramref name="dred"/>, or HIKARI_D3D12_DRED=1, Direct3D 12's Device Removed
    /// Extended Data is kept, for a lost device to say what the GPU was doing. HIKARI_D3D12_DEBUG=1 turns on the debug
    /// layer (HIKARI_D3D12_GBV=1 its GPU-based validation too), and HIKARI_PIX=1 loads PIX's GPU capturer, so PIX for
    /// Windows can capture frames of a running app.
    /// </summary>
    public static Instance Create(bool dred = false)
    {
        bool debug = Environment.GetEnvironmentVariable("HIKARI_D3D12_DEBUG") == "1";
        if (Environment.GetEnvironmentVariable("HIKARI_PIX") == "1")
            LoadPix();
        if (debug && D3D12.D3D12GetDebugInterface(out ID3D12Debug1? layer).Success && layer is not null)
        {
            layer.EnableDebugLayer();
            if (Environment.GetEnvironmentVariable("HIKARI_D3D12_GBV") == "1")
                layer.SetEnableGPUBasedValidation(true);
            layer.Dispose();
        }
        if ((dred || Environment.GetEnvironmentVariable("HIKARI_D3D12_DRED") == "1")
            && D3D12.D3D12GetDebugInterface(out ID3D12DeviceRemovedExtendedDataSettings? settings).Success && settings is not null)
        {
            settings.SetAutoBreadcrumbsEnablement(DredEnablement.ForcedOn);
            settings.SetPageFaultEnablement(DredEnablement.ForcedOn);
            settings.Dispose();
        }
        // DXGI's own debug layer comes with Windows' Graphics Tools, which may not be installed.
        IDXGIFactory6 factory = debug && DXGI.CreateDXGIFactory2(true, out IDXGIFactory6? checking).Success ? checking! : DXGI.CreateDXGIFactory2<IDXGIFactory6>(false);
        return new Instance(factory, debug);
    }

    // PIX attaches to a process that loaded its capturer before making its device: the newest PIX installed.
    private static void LoadPix()
    {
        if (Interlocked.Exchange(ref pixLoaded, 1) != 0)
            return;
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft PIX");
        if (!Directory.Exists(root))
            return;
        string? newest = Directory.GetDirectories(root)
            .Select(folder => Path.Combine(folder, "WinPixGpuCapturer.dll"))
            .Where(File.Exists)
            .OrderByDescending(path => Version.TryParse(Path.GetFileName(Path.GetDirectoryName(path)), out Version? version) ? version : new Version())
            .FirstOrDefault();
        if (newest is not null)
            NativeLibrary.TryLoad(newest, out _);
    }

    private protected override void Release() => Factory.Dispose();

    /// <summary>
    /// How many objects of a kind made from this instance are alive ("render bundles", "buffers", "textures"...): those
    /// let go of and still used by the GPU included until it's done with them.
    /// </summary>
    public int LiveObjects(string type) => live.TryGetValue(type, out int count) ? count : 0;

    internal void Count(string type, int change) => live.AddOrUpdate(type, change, (_, count) => count + change);

    /// <summary>Runs the callbacks of what has completed: buffer maps.</summary>
    public void ProcessEvents()
    {
        Device[] now;
        lock (devices)
            now = [.. devices];
        foreach (Device device in now)
            device.Poll();
    }

    internal void Add(Device device)
    {
        lock (devices)
            devices.Add(device);
    }

    internal void Remove(Device device)
    {
        lock (devices)
            devices.Remove(device);
    }

    public Adapter? RequestAdapterSync(RequestAdapterOptions options)
    {
        try
        {
            if (options.ForceFallbackAdapter)
                return Factory.EnumWarpAdapter(out IDXGIAdapter1? warp).Success && warp is not null ? new Adapter(warp, this) : null;
            GpuPreference preference = options.PowerPreference switch
            {
                PowerPreference.LowPower => GpuPreference.MinimumPower,
                PowerPreference.HighPerformance => GpuPreference.HighPerformance,
                _ => GpuPreference.Unspecified,
            };
            for (uint index = 0; Factory.EnumAdapterByGpuPreference(index, preference, out IDXGIAdapter1? adapter).Success && adapter is not null; index++)
            {
                if ((adapter.Description1.Flags & AdapterFlags.Software) == 0 && D3D12.IsSupported(adapter, FeatureLevel.Level_11_0))
                    return new Adapter(adapter, this);
                adapter.Dispose();
            }
            return null;
        }
        catch (SharpGenException)
        {
            return null;
        }
    }

    /// <summary>A surface for a window, by its HWND (the module isn't needed).</summary>
    public Surface? CreateSurface(nint window, nint module) => window == 0 ? null : new Surface(this, window);
}

public sealed class Adapter : GpuObject
{
    private readonly Instance instance;
    private ID3D12Device? device;

    internal Adapter(IDXGIAdapter1 native, Instance instance)
    {
        Native = native;
        this.instance = instance;
    }

    internal IDXGIAdapter1 Native { get; }

    // For the video memory it reports (Windows 10 and later have it).
    private IDXGIAdapter3? memory;
    private bool memoryAsked;

    private protected override void Release()
    {
        memory?.Dispose();
        Native.Dispose();
    }

    /// <summary>
    /// The video memory the process holds on the card, and the budget Windows gives it there, in bytes; none where the
    /// adapter doesn't report them.
    /// </summary>
    public (ulong Used, ulong Budget)? VideoMemory()
    {
        if (!memoryAsked)
        {
            memoryAsked = true;
            memory = Native.QueryInterfaceOrNull<IDXGIAdapter3>();
        }
        if (memory is null)
            return null;
        QueryVideoMemoryInfo info = memory.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local);
        return (info.CurrentUsage, info.Budget);
    }

    /// <summary>
    /// How much of the adapter's own memory Windows lets this process use now (its budget), or its dedicated memory where
    /// that can't be asked; nought for an adapter without any (WARP).
    /// </summary>
    internal ulong LocalMemoryBudget()
    {
        try
        {
            using IDXGIAdapter3? third = Native.QueryInterfaceOrNull<IDXGIAdapter3>();
            if (third is not null && third.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local).Budget is var budget and > 0)
                return budget;
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
        }
        return (ulong)Native.Description1.DedicatedVideoMemory;
    }

    /// <summary>
    /// The adapter's device, made once: Direct3D 12 gives one device an adapter in a process, so every <see cref="Device"/>
    /// of this adapter draws with it.
    /// </summary>
    internal ID3D12Device NativeDevice()
    {
        if (device is null)
        {
            D3D12.D3D12CreateDevice(Native, FeatureLevel.Level_11_0, out ID3D12Device? made).CheckError();
            device = made!;
        }
        return device;
    }

    public bool HasFeature(FeatureName feature) => feature switch
    {
        FeatureName.CoreFeaturesAndLimits or FeatureName.DepthClipControl or FeatureName.Depth32FloatStencil8
            or FeatureName.TextureCompressionBC or FeatureName.TextureCompressionBCSliced3D or FeatureName.TimestampQuery
            or FeatureName.IndirectFirstInstance or FeatureName.RG11B10UfloatRenderable or FeatureName.Float32Filterable
            or FeatureName.Float32Blendable or FeatureName.ClipDistances or FeatureName.DualSourceBlending => true,
        _ => false,
    };

    public void GetLimits(out Limits limits)
    {
        // Bind groups are descriptor tables in one shader-visible heap: as many textures and buffers as the hardware's
        // binding tier lets a table hold, and samplers in tables of their own.
        ResourceBindingTier tier = NativeDevice().Options.ResourceBindingTier;
        limits = new Limits
        {
            MaxSampledTexturesPerShaderStage = tier >= ResourceBindingTier.Tier2 ? 1_000_000u : 128u,
            MaxSamplersPerShaderStage = tier >= ResourceBindingTier.Tier2 ? 2048u : 16u,
            MaxStorageBuffersPerShaderStage = tier >= ResourceBindingTier.Tier3 ? 1_000_000u : 64u,
            MaxBindGroups = 8,
            MaxBufferSize = 1ul << 31,
            MaxTextureDimension2D = 16384,
        };
    }

    public AdapterInfo GetInfo()
    {
        AdapterDescription1 description = Native.Description1;
        string vendor = description.VendorId switch
        {
            0x10DE => "nvidia",
            0x1002 => "amd",
            0x8086 => "intel",
            0x1414 => "microsoft",
            0x5143 => "qualcomm",
            _ => $"0x{description.VendorId:x4}",
        };
        return new AdapterInfo(vendor, "", description.Description, description.Description, BackendType.D3D12, description.VendorId, description.DeviceId);
    }

    public Device? RequestDeviceSync(DeviceDescriptor descriptor)
    {
        try
        {
            return new Device(this, instance, descriptor);
        }
        catch (SharpGenException)
        {
            return null;
        }
    }
}

public sealed unsafe class Device : GpuObject
{
    private const ulong UploadPage = 8 << 20;

    // How many submits the CPU may be ahead of the GPU before a submit waits for it. Nothing else holds it back where
    // nothing presents, or a present doesn't block (a minimized window's): left to run ahead, hundreds of submits queue
    // up with their uploads and retired memory, and Direct3D 12 removes the device. Past what two frames of a window
    // submit (a world's is some seven each): a window waits for its frames itself, where it can give up (WaitFor).
    internal const ulong MostAhead = 24;

    private readonly Instance instance;
    private readonly Adapter adapter;
    private readonly HashSet<FeatureName> features;
    private readonly Action<DeviceLostReason, string>? lostCallback;
    private readonly Action<ErrorType, string>? uncaptured;
    private readonly ID3D12Fence fence;
    private readonly ID3D12InfoQueue? messages;
    private readonly List<D3D12Life> retired = [];
    private readonly List<(Buffer Buffer, Action<MapAsyncStatus, string> Mapped)> maps = [];
    private readonly Stack<ID3D12GraphicsCommandList> lists = new();
    private readonly Queue<(ID3D12CommandAllocator Allocator, ulong Serial)> allocators = new();
    private readonly List<(ErrorFilter Filter, ErrorType Type, string Message)> scopes = [];
    private readonly List<UploadPageLife> freePages = [];
    private readonly List<UploadPageLife> dirtyPages = [];
    private UploadPageLife? page;
    private ulong pageOffset;
    private Recorder? pending;
    private ulong submitted;
    private int lost;
    private long bufferBytes, textureBytes, allocations;

    // What the GPU is done with, freed on a thread of its own: giving memory back to the system can take tens of
    // milliseconds (a 64 MB page the world let go of took 40 ms of a frame), which mustn't be a frame's. Everything it
    // frees takes its own locks; nothing waits for it while holding Sync, which a bundle's free takes.
    private readonly BlockingCollection<D3D12Life> frees = new();
    private readonly object freesIdle = new();
    private int freesPending;

    internal Device(Adapter adapter, Instance instance, in DeviceDescriptor descriptor)
    {
        this.instance = instance;
        this.adapter = adapter;
        Native = adapter.NativeDevice();
        features = [.. descriptor.RequiredFeatures ?? []];
        lostCallback = descriptor.DeviceLostCallback;
        uncaptured = descriptor.UncapturedErrorCallback;
        Direct = Native.CreateCommandQueue(CommandListType.Direct);
        Direct.Name = "HikariHopper";
        fence = Native.CreateFence<ID3D12Fence>(0);
        Memory = D3D12MA.CreateAllocator(new AllocatorDescription(Native, adapter.Native));
        Rtv = new CpuDescriptors(Native, DescriptorHeapType.RenderTargetView);
        Dsv = new CpuDescriptors(Native, DescriptorHeapType.DepthStencilView);
        if (instance.Debug)
        {
            messages = Native.QueryInterfaceOrNull<ID3D12InfoQueue>();
            // Each message written to the GPU log as the debug layer raises it, so a refused list or a removed device
            // leaves its account behind even when the app goes down with it (Windows 11's info queue; Drain logs them
            // on older ones).
            liveMessages = Native.QueryInterfaceOrNull<ID3D12InfoQueue1>();
            try
            {
                liveMessages?.RegisterMessageCallback(Said);
            }
            catch (SharpGen.Runtime.SharpGenException)
            {
                // Refused, the messages are taken from the queue as on older Windows (Drain).
                liveMessages?.Dispose();
                liveMessages = null;
            }
        }
        new Thread(FreeLoop) { IsBackground = true, Name = "GPU frees" }.Start();
        Zeros = CreateUpload(1 << 20, "zeros", out byte* zeros);
        NativeMemory.Clear(zeros, 1 << 20);
        Queue = new Queue(this);
        instance.Add(this);
    }

    internal ID3D12Device Native { get; }

    internal ID3D12CommandQueue Direct { get; }

    internal Allocator Memory { get; }

    internal CpuDescriptors Rtv { get; }

    internal CpuDescriptors Dsv { get; }

    /// <summary>A megabyte of zeros, copied into what's made to clear it.</summary>
    internal BufferLife Zeros { get; }

    internal Instance Instance => instance;

    /// <summary>The shader-visible heaps bind groups and samplers go into, made with the first that does.</summary>
    internal ShaderHeaps Heaps => heaps ?? MakeHeaps();

    private ShaderHeaps MakeHeaps()
    {
        lock (Sync)
            return heaps ??= new ShaderHeaps(this);
    }

    private ShaderHeaps? heaps;

    /// <summary>How indirect draws and dispatches read their arguments.</summary>
    internal CommandSignatures Signatures => signatures ?? MakeSignatures();

    private CommandSignatures MakeSignatures()
    {
        lock (Sync)
            return signatures ??= new CommandSignatures(Native);
    }

    private CommandSignatures? signatures;

    /// <summary>What submits and retires hold.</summary>
    internal object Sync { get; } = new();

    internal bool IsLost => Volatile.Read(ref lost) != 0;

    private protected override void Release()
    {
        instance.Remove(this);
        liveMessages?.Dispose();
        // Lost to a refused list, the GPU still runs what was submitted before it: that's waited out like any device's.
        if (Removed)
            return;
        WaitQueue();
        lock (Sync)
            FreeRetired(fence.CompletedValue);
        WaitForFrees();
        frees.CompleteAdding();
        lock (Sync)
            while (spareArenas.TryPop(out BundleArena? spare))
                spare.FreeNow();
    }

    public Queue Queue { get; }

    public Queue GetQueue() => Queue;

    public void GetLimits(out Limits limits) => adapter.GetLimits(out limits);

    public bool HasFeature(FeatureName feature) => features.Contains(feature);

    /// <summary>Lets go of the device: everything submitted is waited out, and it reports itself lost as destroyed.</summary>
    public void Destroy()
    {
        WaitQueue();
        if (Interlocked.Exchange(ref lost, 1) != 0)
            return;
        Report(() => lostCallback?.Invoke(DeviceLostReason.Destroyed, "The device was destroyed."));
    }

    /// <summary>The GPU memory the device's buffers and textures take, and how many allocations hold them.</summary>
    public (long Buffers, long Textures, long Allocations) MemoryCounters() =>
        (Interlocked.Read(ref bufferBytes), Interlocked.Read(ref textureBytes), Interlocked.Read(ref allocations));

    internal void Counted(long buffer, long texture)
    {
        Interlocked.Add(ref bufferBytes, buffer);
        Interlocked.Add(ref textureBytes, texture);
        Interlocked.Add(ref allocations, Math.Sign(buffer + texture));
    }

    /// <summary>
    /// Frees what the GPU is done with and calls back the buffer maps that are ready. With <paramref name="wait"/>, until
    /// the GPU has done everything submitted. False when the device is lost.
    /// </summary>
    public bool Poll(bool wait = false)
    {
        if (IsLost)
            return false;
        if (wait)
            WaitIdle();
        List<(Action<MapAsyncStatus, string> Mapped, MapAsyncStatus Status)>? ready = null;
        lock (Sync)
        {
            ulong completed = fence.CompletedValue;
            FreeRetired(completed);
            for (int i = maps.Count - 1; i >= 0; i--)
            {
                (Buffer buffer, Action<MapAsyncStatus, string> mapped) = maps[i];
                if (buffer.Life.LastUse > completed)
                    continue;
                maps.RemoveAt(i);
                buffer.Mapped = true;
                (ready ??= []).Add((mapped, MapAsyncStatus.Success));
            }
        }
        // Waited for, what it freed is gone too, as a caller waiting means to let it go now.
        if (wait)
            WaitForFrees();
        if (ready is not null)
            foreach ((Action<MapAsyncStatus, string> mapped, MapAsyncStatus status) in ready)
                Report(() => mapped(status, ""));
        Drain(uncaughtOnly: true);
        return !CheckLost();
    }

    internal ulong Completed => fence.CompletedValue;

    /// <summary>The serial of the last submit.</summary>
    internal ulong Submitted => Volatile.Read(ref submitted);

    /// <summary>Waits for the GPU to finish the submit of the given serial (all submitted, by default).</summary>
    internal void WaitFor(ulong serial)
    {
        // Removed while waiting, the device is told lost rather than the wait throw: every submit waits here (MostAhead).
        if (fence.CompletedValue < serial && fence.SetEventOnCompletion(serial, 0).Failure)
            CheckLost();
    }

    // What WaitFor's own wait is woken by, made once: Direct3D 12 may still signal it after a wait was given up. The UI
    // thread's alone.
    private readonly AutoResetEvent reached = new(false);

    /// <summary>
    /// Waits up to <paramref name="milliseconds"/> for the GPU to finish the submit of the given serial; whether it has.
    /// On the UI thread only.
    /// </summary>
    internal bool WaitFor(ulong serial, int milliseconds)
    {
        if (fence.CompletedValue >= serial)
            return true;
        if (milliseconds <= 0)
            return false;
        nint handle = reached.SafeWaitHandle.DangerousGetHandle();
        if (fence.SetEventOnCompletion(serial, handle).Failure)
            return true;
        // It can be woken for an earlier wait, given up: the fence says whether it's this one's.
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        while (fence.CompletedValue < serial)
        {
            double left = milliseconds - System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            if (left <= 0)
                return false;
            HandleWait.For(handle, (int)Math.Ceiling(left));
        }
        return true;
    }

    internal void WaitIdle() => WaitFor(Volatile.Read(ref submitted));

    /// <summary>
    /// Waits for everything on the queue, presents included: they're queued after the last submit's signal, so the
    /// queue is signalled once more and that waited for.
    /// </summary>
    internal void WaitQueue()
    {
        // Only a device Direct3D 12 removed has nothing left to wait for; one lost to a refused list (Refuse) still runs
        // what was submitted before it, which is waited out before what it uses is let go.
        if (Removed)
            return;
        ulong serial;
        lock (Sync)
        {
            serial = ++submitted;
            if (Direct.Signal(fence, serial).Failure)
            {
                CheckLost();
                return;
            }
        }
        WaitFor(serial);
    }

    // Whether Direct3D 12 removed the device, so its queue runs no more.
    private bool Removed => Native.DeviceRemovedReason.Failure;

    /// <summary>Hands the device something the GPU may be using, to free once it's done with it.</summary>
    internal void Retire(D3D12Life life)
    {
        lock (Sync)
        {
            life.Released = true;
            // What no list holds and the GPU is done with (or never used) goes now; the rest once it's done.
            if (Volatile.Read(ref life.Recording) == 0 && life.LastUse <= fence.CompletedValue)
                FreeLater(life);
            else
                retired.Add(life);
        }
    }

    private void FreeRetired(ulong completed)
    {
        for (int i = retired.Count - 1; i >= 0; i--)
        {
            D3D12Life life = retired[i];
            if (Volatile.Read(ref life.Recording) != 0 || life.LastUse > completed)
                continue;
            retired[i] = retired[^1];
            retired.RemoveAt(retired.Count - 1);
            FreeLater(life);
        }
    }

    // Freed on the frees' thread; at once once the device has let go of it.
    private void FreeLater(D3D12Life life)
    {
        Interlocked.Increment(ref freesPending);
        if (!frees.TryAdd(life))
            Freed(life);
    }

    private void FreeLoop()
    {
        foreach (D3D12Life life in frees.GetConsumingEnumerable())
            Freed(life);
    }

    private void Freed(D3D12Life life)
    {
        try
        {
            life.FreeNow();
        }
        catch (Exception error)
        {
            // On this thread, an exception would end the app: it's written to the GPU log instead.
            D3D12Log.Write($"Freeing {life.GetType().Name} failed: {error.Message}");
        }
        finally
        {
            if (Interlocked.Decrement(ref freesPending) == 0)
                lock (freesIdle)
                    Monitor.PulseAll(freesIdle);
        }
    }

    /// <summary>Waits until everything handed to the frees' thread is freed. Not under <see cref="Sync"/>.</summary>
    internal void WaitForFrees()
    {
        lock (freesIdle)
            while (Volatile.Read(ref freesPending) != 0)
                Monitor.Wait(freesIdle, 100);
    }

    public Buffer CreateBuffer(in BufferDescriptor descriptor) => new(this, descriptor);

    public Texture CreateTexture(in TextureDescriptor descriptor) => new(this, descriptor);

    public Sampler CreateSampler() => CreateSampler(new SamplerDescriptor());

    public Sampler CreateSampler(in SamplerDescriptor descriptor) => new(this, descriptor);

    public BindGroupLayout CreateBindGroupLayout(in BindGroupLayoutDescriptor descriptor) => new(descriptor);

    public BindGroup CreateBindGroup(in BindGroupDescriptor descriptor) => new(this, descriptor);

    public PipelineLayout CreatePipelineLayout(in PipelineLayoutDescriptor descriptor) => new(this, descriptor);

    public ShaderModule CreateShaderModuleWGSL(in ShaderModuleWGSLDescriptor descriptor) => new(this, descriptor);

    public RenderPipeline CreateRenderPipelineSync(in RenderPipelineDescriptor descriptor) => new(this, descriptor);

    public Task<RenderPipeline> CreateRenderPipelineAsync(RenderPipelineDescriptor descriptor) => Task.Run(() => CreateRenderPipelineSync(descriptor));

    public ComputePipeline CreateComputePipelineSync(in ComputePipelineDescriptor descriptor) => new(this, descriptor);

    public CommandEncoder CreateCommandEncoder() => new(TakeRecorder());

    private readonly Stack<Recorder> recorders = new();

    /// <summary>A recorder for a new list: one given back before, with the room it kept, or a new one.</summary>
    internal Recorder TakeRecorder()
    {
        Recorder? recorder;
        lock (Sync)
            recorders.TryPop(out recorder);
        if (recorder is null)
            return new Recorder(this);
        recorder.Reopen();
        return recorder;
    }

    internal void GiveRecorder(Recorder recorder)
    {
        lock (Sync)
            recorders.Push(recorder);
    }

    public RenderBundleEncoder CreateRenderBundleEncoder(in RenderBundleEncoderDescriptor descriptor) => new(new BundleRecorder(this), instance);

    private BundleArena? bundleArena;
    private bool bundleOpen;

    // Arenas whose bundles are all freed, reset for the bundles recorded next. Releasing one gives back what 128 bundles
    // were recorded into, which takes the driver 35-50 ms, and recording a bundle meanwhile waits for it: the world's
    // bundles, recorded again as it streams, would let go of and make arenas all the time. Only those over the spares
    // kept are released.
    private readonly Stack<BundleArena> spareArenas = new();
    private const int SpareArenas = 32;

    /// <summary>
    /// A bundle's command list, from the arena bundles are recorded from now: a new arena once it's full, or while the
    /// last bundle from it is still being recorded (an allocator records one list at a time).
    /// </summary>
    internal (BundleArena Arena, ID3D12GraphicsCommandList List) OpenBundle()
    {
        BundleArena? done = null;
        try
        {
            lock (Sync)
            {
                if (bundleArena is null || bundleOpen || bundleArena.Recorded >= BundleArena.Bundles)
                {
                    if (bundleArena is { } old)
                    {
                        old.Recorded = BundleArena.Bundles;
                        if (old.Alive == 0 && !bundleOpen)
                            done = old;
                    }
                    bundleArena = spareArenas.TryPop(out BundleArena? spare) ? spare
                        : new BundleArena(Native.CreateCommandAllocator(CommandListType.Bundle));
                }
                BundleArena arena = bundleArena;
                arena.Recorded++;
                arena.Alive++;
                bundleOpen = true;
                return (arena, Native.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Bundle, arena.Allocator, null));
            }
        }
        finally
        {
            if (done is not null)
                SpareArena(done);
        }
    }

    /// <summary>A bundle recorded: its arena records the next one.</summary>
    internal void BundleClosed(BundleArena arena)
    {
        lock (Sync)
            if (arena == bundleArena)
                bundleOpen = false;
    }

    /// <summary>A bundle freed (the GPU done with it): its arena is reset once it's full and none of its bundles is left.</summary>
    internal void BundleFreed(BundleArena arena)
    {
        bool last;
        lock (Sync)
            last = --arena.Alive == 0 && arena.Recorded >= BundleArena.Bundles && arena != bundleArena;
        if (last)
            SpareArena(arena);
    }

    // An arena none of whose bundles is left, reset (not under Sync: nothing else holds it) and kept for the next bundles;
    // released on the frees' thread when enough are kept.
    private void SpareArena(BundleArena arena)
    {
        if (Reset(arena))
            lock (Sync)
                if (spareArenas.Count < SpareArenas)
                {
                    arena.Recorded = arena.Alive = 0;
                    spareArenas.Push(arena);
                    return;
                }
        FreeLater(arena);

        static bool Reset(BundleArena arena)
        {
            try
            {
                arena.Allocator.Reset();
                return true;
            }
            catch (SharpGen.Runtime.SharpGenException)
            {
                return false;
            }
        }
    }

    public void PushErrorScope(ErrorFilter filter)
    {
        lock (scopes)
            scopes.Add((filter, ErrorType.NoError, ""));
    }

    /// <summary>The first error the innermost scope caught (NoError if none).</summary>
    public (ErrorType Type, string Message) PopErrorScopeSync(ulong timeoutNanoseconds = ulong.MaxValue)
    {
        Drain(uncaughtOnly: false);
        lock (scopes)
        {
            if (scopes.Count == 0)
                return (ErrorType.Unknown, "There's no error scope to pop.");
            (_, ErrorType type, string message) = scopes[^1];
            scopes.RemoveAt(scopes.Count - 1);
            return (type, message);
        }
    }

    /// <summary>
    /// An error the GPU layer met, as WebGPU's validation would report it: caught by the innermost scope that filters it,
    /// or the uncaptured error callback's.
    /// </summary>
    internal void Error(ErrorType type, string message)
    {
        ErrorFilter filter = type switch
        {
            ErrorType.OutOfMemory => ErrorFilter.OutOfMemory,
            ErrorType.Internal => ErrorFilter.Internal,
            _ => ErrorFilter.Validation,
        };
        lock (scopes)
        {
            for (int i = scopes.Count - 1; i >= 0; i--)
            {
                if (scopes[i].Filter != filter)
                    continue;
                if (scopes[i].Type == ErrorType.NoError)
                    scopes[i] = (filter, type, message);
                return;
            }
        }
        Report(() => uncaptured?.Invoke(type, message));
    }

    // What the debug layer found wrong, as validation errors.
    private void Drain(bool uncaughtOnly)
    {
        if (messages is null)
            return;
        List<string>? errors = null;
        lock (messages)
        {
            ulong count = messages.NumStoredMessages;
            for (ulong i = 0; i < count; i++)
            {
                Message message = messages.GetMessage(i);
                if (message.Severity is MessageSeverity.Corruption or MessageSeverity.Error)
                    (errors ??= []).Add(message.Description);
                if (!messagesLive && message.Severity is MessageSeverity.Corruption or MessageSeverity.Error or MessageSeverity.Warning)
                    D3D12Log.Write($"Debug layer {message.Severity} {message.Id}: {message.Description}");
            }
            messages.ClearStoredMessages();
        }
        if (errors is null)
            return;
        foreach (string error in errors)
        {
            if (uncaughtOnly)
                Report(() => uncaptured?.Invoke(ErrorType.Validation, error));
            else
                Error(ErrorType.Validation, error);
        }
    }

    /// <summary>Whether the device is lost, telling the lost callback the first time it's found to be.</summary>
    internal bool CheckLost()
    {
        if (IsLost)
            return true;
        Result reason = Native.DeviceRemovedReason;
        if (reason.Success || Interlocked.Exchange(ref lost, 1) != 0)
            return IsLost;
        string message = $"Direct3D 12 removed the device ({reason.Description.Trim()}, 0x{reason.Code:X8}).{D3D12Dred.Describe(Native)}";
        D3D12Log.Write(message);
        Report(() => lostCallback?.Invoke(DeviceLostReason.Unknown, message));
        return true;
    }

    /// <summary>
    /// A list Direct3D 12 refused: nothing more is run, and the device is told lost with why (and what the debug layer
    /// said, when it's on), written to the GPU log, rather than the refusal ending the app.
    /// </summary>
    internal void Refuse(string why)
    {
        string said = Said();
        string message = said.Length > 0 ? $"{why}\nThe debug layer said:{said}" : why + "\n(Run with HIKARI_D3D12_DEBUG=1 for the debug layer's account.)";
        D3D12Log.Write(message);
        if (D3D12Log.Path is { } path)
            message += $"\nWritten to {path}.";
        if (Interlocked.Exchange(ref lost, 1) != 0)
            return;
        Report(() => lostCallback?.Invoke(DeviceLostReason.Unknown, message));
    }

    // The info queue that tells Said each message as it's raised, kept while the device is (letting it go unregisters
    // the callback); null without the debug layer or on Windows before 11.
    private ID3D12InfoQueue1? liveMessages;

    private bool messagesLive => liveMessages is not null;

    private static void Said(MessageCategory category, MessageSeverity severity, MessageId id, string description)
    {
        if (severity is MessageSeverity.Info or MessageSeverity.Message)
            return;
        D3D12Log.Write($"Debug layer {severity} {id} ({category}): {description}");
    }

    // The debug layer's stored errors and warnings, taken out of its queue; none without it.
    private string Said()
    {
        if (messages is null)
            return "";
        var text = new System.Text.StringBuilder();
        lock (messages)
        {
            ulong count = messages.NumStoredMessages;
            for (ulong i = 0; i < count; i++)
            {
                Message message = messages.GetMessage(i);
                if (message.Severity is MessageSeverity.Corruption or MessageSeverity.Error or MessageSeverity.Warning)
                    text.Append($"\n  {message.Severity} {message.Id}: {message.Description}");
            }
            messages.ClearStoredMessages();
        }
        return text.ToString();
    }

    // Never unwinding into what called back.
    private static void Report(Action call)
    {
        try
        {
            call();
        }
        catch (Exception error)
        {
            Serilog.Log.ForContext<Device>().Error(error, "A GPU callback failed");
        }
    }

    internal void Map(Buffer buffer, Action<MapAsyncStatus, string> mapped)
    {
        lock (Sync)
            maps.Add((buffer, mapped));
    }

    // Command lists and their allocators, used again once the GPU is done with them.

    internal (ID3D12CommandAllocator Allocator, ID3D12GraphicsCommandList List) OpenList()
    {
        ID3D12CommandAllocator allocator;
        ID3D12GraphicsCommandList? list;
        lock (Sync)
        {
            if (allocators.TryPeek(out var oldest) && oldest.Serial <= fence.CompletedValue)
            {
                allocator = allocators.Dequeue().Allocator;
                allocator.Reset();
            }
            else
            {
                allocator = Native.CreateCommandAllocator(CommandListType.Direct);
            }
            lists.TryPop(out list);
        }
        if (list is null)
            list = Native.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Direct, allocator, null);
        else
            list.Reset(allocator, null);
        return (allocator, list);
    }

    /// <summary>A recorded list given back unsubmitted: its allocator is free at once.</summary>
    internal void Recycle(ID3D12CommandAllocator allocator, ID3D12GraphicsCommandList list, ulong serial)
    {
        lock (Sync)
        {
            allocators.Enqueue((allocator, serial));
            lists.Push(list);
        }
    }

    internal void Submit(ReadOnlySpan<CommandBuffer> commands)
    {
        if (IsLost)
            return;
        ulong serial;
        lock (Sync)
        {
            serial = submitted + 1;
            string? refused = null;
            if (pending is { } writes)
            {
                pending = null;
                writes.Close();
                if (writes.Refused is { } why)
                    refused = "The queue's writes: " + why;
                else
                    Direct.ExecuteCommandList(writes.List);
                writes.Submitted(serial);
            }
            foreach (CommandBuffer command in commands)
            {
                Recorder recorder = command.Take();
                if (recorder.Refused is { } why)
                    refused ??= why;
                else if (refused is null)
                    Direct.ExecuteCommandList(recorder.List);
                recorder.Submitted(serial);
            }
            if (refused is not null)
                Refuse(refused);
            Direct.Signal(fence, serial).CheckError();
            Volatile.Write(ref submitted, serial);
            // Free again once this submit is done.
            foreach (UploadPageLife used in dirtyPages)
            {
                used.LastUse = serial;
                used.Dirty = false;
            }
            dirtyPages.Clear();
        }
        if (serial > MostAhead)
            WaitFor(serial - MostAhead);
        CheckLost();
    }

    /// <summary>The command list the queue's writes are recorded into, run before what's submitted next. Under <see cref="Sync"/>.</summary>
    internal Recorder Pending() => pending ??= TakeRecorder();

    /// <summary>
    /// Room in the upload pages for <paramref name="size"/> bytes the CPU writes for a copy, aligned to
    /// <paramref name="alignment"/>: in use until the next submit has run. Under <see cref="Sync"/>.
    /// </summary>
    internal BufferLife Upload(ulong size, ulong alignment, out ulong at, out byte* pointer)
    {
        if (size > UploadPage / 2)
        {
            // Too big to share a page: one of its own, freed once copied. Its last use (the next submit, which runs the
            // copy) set before it's retired, or nothing yet holding it would free it now, under the write and the copy.
            BufferLife own = CreateUpload(size, "upload", out pointer);
            own.LastUse = submitted + 1;
            Retire(own);
            at = 0;
            return own;
        }
        ulong offset = (pageOffset + alignment - 1) / alignment * alignment;
        if (page is null || offset + size > UploadPage)
        {
            page = TakePage();
            offset = 0;
        }
        pageOffset = offset + size;
        if (!page.Dirty)
        {
            page.Dirty = true;
            dirtyPages.Add(page);
        }
        at = offset;
        pointer = page.Pointer + offset;
        return page.Buffer;
    }

    private UploadPageLife TakePage()
    {
        if (page is not null)
            freePages.Add(page);
        ulong completed = fence.CompletedValue;
        for (int i = 0; i < freePages.Count; i++)
        {
            UploadPageLife free = freePages[i];
            if (free.Dirty || free.LastUse > completed)
                continue;
            freePages.RemoveAt(i);
            return free;
        }
        BufferLife buffer = CreateUpload(UploadPage, "upload page", out byte* pointer);
        return new UploadPageLife(buffer, pointer);
    }

    /// <summary>A buffer in memory the CPU writes and the GPU reads, mapped for as long as it lives.</summary>
    internal BufferLife CreateUpload(ulong size, string name, out byte* pointer)
    {
        D3DAllocation allocation = Memory.CreateResource(new AllocationDescription(HeapType.Upload), ResourceDescription.Buffer(size),
            ResourceStates.GenericRead, out ID3D12Resource resource);
        resource.Name = name;
        void* mapped;
        resource.Map(0, null, &mapped).CheckError();
        pointer = (byte*)mapped;
        return new BufferLife(this, resource, allocation, HeapType.Upload, size, pointer);
    }

    /// <summary>A buffer of the GPU's own memory a copy goes through; retired by who made it, once recorded.</summary>
    internal BufferLife CreateScratch(ulong size)
    {
        D3DAllocation allocation = Memory.CreateResource(new AllocationDescription(HeapType.Default), ResourceDescription.Buffer(size),
            ResourceStates.Common, out ID3D12Resource resource);
        resource.Name = "copy scratch";
        return new BufferLife(this, resource, allocation, HeapType.Default, size, null);
    }

    private sealed class UploadPageLife(BufferLife buffer, byte* pointer)
    {
        internal readonly BufferLife Buffer = buffer;
        internal readonly byte* Pointer = pointer;
        internal ulong LastUse;
        internal bool Dirty;
    }
}

public sealed unsafe class Queue : GpuObject
{
    private readonly Device device;

    internal Queue(Device device) => this.device = device;

    private protected override void Release()
    {
    }

    /// <summary>Submits the command buffers, which are used up: each is let go once submitted.</summary>
    public void Submit(params ReadOnlySpan<CommandBuffer> commands)
    {
        device.Submit(commands);
        foreach (CommandBuffer command in commands)
            command.Dispose();
    }

    /// <summary>Writes the data into the buffer before what's submitted next runs.</summary>
    public void WriteBuffer<T>(Buffer buffer, ulong offset, ReadOnlySpan<T> data) where T : unmanaged
    {
        if (data.IsEmpty)
            return;
        ulong size = (ulong)data.Length * (ulong)sizeof(T);
        if (offset + size > buffer.GetSize())
        {
            device.Error(ErrorType.Validation, $"A write of {size} bytes at {offset} overruns a buffer of {buffer.GetSize()}.");
            return;
        }
        lock (device.Sync)
        {
            BufferLife staging = device.Upload(size, 4, out ulong at, out byte* pointer);
            fixed (T* source = data)
                System.Buffer.MemoryCopy(source, pointer, size, size);
            device.Pending().CopyBuffer(staging, at, buffer.Life, offset, size);
        }
    }

    public void WriteBuffer<T>(Buffer buffer, ulong offset, T[] data) where T : unmanaged => WriteBuffer(buffer, offset, (ReadOnlySpan<T>)data);

    /// <summary>Writes the texels into the texture before what's submitted next runs.</summary>
    public void WriteTexture<T>(in TexelCopyTextureInfo destination, ReadOnlySpan<T> data, in TexelCopyBufferLayout layout, in Extent3D size) where T : unmanaged
    {
        if (size.Width == 0 || size.Height == 0 || size.DepthOrArrayLayers == 0)
            return;
        Texture texture = destination.Texture;
        (uint block, uint blockBytes) = D3D12Formats.Layout(texture.GetFormat());
        uint blocksWide = (size.Width + block - 1) / block, blocksHigh = (size.Height + block - 1) / block;
        ulong rowBytes = (ulong)blocksWide * blockBytes;
        ulong pitch = Align(rowBytes, D3D12.TextureDataPitchAlignment);
        ulong sourcePitch = layout.BytesPerRow == uint.MaxValue ? rowBytes : layout.BytesPerRow;
        ulong sourceRows = layout.RowsPerImage == uint.MaxValue ? blocksHigh : layout.RowsPerImage;
        ulong needed = layout.Offset + sourcePitch * sourceRows * (size.DepthOrArrayLayers - 1) + sourcePitch * (blocksHigh - 1) + rowBytes;
        ulong bytes = (ulong)data.Length * (ulong)sizeof(T);
        if (needed > bytes)
        {
            device.Error(ErrorType.Validation, $"A texture write needs {needed} bytes and was given {bytes}.");
            return;
        }
        lock (device.Sync)
        {
            ulong image = pitch * blocksHigh;
            BufferLife staging = device.Upload(image * size.DepthOrArrayLayers, D3D12.TextureDataPlacementAlignment, out ulong at, out byte* pointer);
            fixed (T* source = data)
            {
                byte* from = (byte*)source + layout.Offset;
                for (uint layer = 0; layer < size.DepthOrArrayLayers; layer++)
                    for (uint row = 0; row < blocksHigh; row++)
                        System.Buffer.MemoryCopy(from + layer * sourcePitch * sourceRows + row * sourcePitch, pointer + layer * image + row * pitch, rowBytes, rowBytes);
            }
            device.Pending().CopyToTexture(staging, at, (uint)pitch, blocksHigh, destination, size);
        }
    }

    public void WriteTexture<T>(in TexelCopyTextureInfo destination, T[] data, in TexelCopyBufferLayout layout, in Extent3D size) where T : unmanaged =>
        WriteTexture(destination, (ReadOnlySpan<T>)data, layout, size);

    internal static ulong Align(ulong value, ulong alignment) => (value + alignment - 1) / alignment * alignment;
}

/// <summary>
/// CPU descriptors of one kind (render target or depth views), in heaps of 256 handed out one at a time. A render pass
/// reads them as it's recorded, so one is free again as soon as its view is let go of.
/// </summary>
internal sealed class CpuDescriptors(ID3D12Device device, DescriptorHeapType type)
{
    private const int HeapSize = 256;
    private readonly List<ID3D12DescriptorHeap> heaps = [];
    private readonly Stack<CpuDescriptorHandle> free = new();
    private readonly uint increment = device.GetDescriptorHandleIncrementSize(type);

    internal CpuDescriptorHandle Take()
    {
        lock (free)
        {
            if (free.Count == 0)
            {
                ID3D12DescriptorHeap heap = device.CreateDescriptorHeap(new DescriptorHeapDescription(type, HeapSize, DescriptorHeapFlags.None));
                heaps.Add(heap);
                CpuDescriptorHandle start = heap.GetCPUDescriptorHandleForHeapStart();
                for (int i = HeapSize - 1; i >= 0; i--)
                    free.Push(new CpuDescriptorHandle(start, i, increment));
            }
            return free.Pop();
        }
    }

    internal void Give(CpuDescriptorHandle handle)
    {
        lock (free)
            free.Push(handle);
    }
}

/// <summary>What Device Removed Extended Data says the GPU was doing when it lost the device, when it's kept.</summary>
internal static unsafe class D3D12Dred
{
    // Of a list the GPU was running, how many operations either side of the last one it finished are told.
    private const int Around = 6;

    internal static string Describe(ID3D12Device device)
    {
        using ID3D12DeviceRemovedExtendedData1? dred = device.QueryInterfaceOrNull<ID3D12DeviceRemovedExtendedData1>();
        if (dred is null)
            return " Set HIKARI_D3D12_DRED=1 to learn what the GPU was doing.";
        var text = new System.Text.StringBuilder();
        using (ID3D12DeviceRemovedExtendedData2? state = device.QueryInterfaceOrNull<ID3D12DeviceRemovedExtendedData2>())
            if (state is not null)
                text.Append($" The GPU's state: {state.DeviceState}.");
        if (dred.GetPageFaultAllocationOutput1(out DredPageFaultOutput1 fault).Success && fault.PageFaultVA != 0)
        {
            text.Append($" The GPU faulted reading 0x{fault.PageFaultVA:X}.");
            Allocations(text, "Near it, still alive", fault.HeadExistingAllocationNode);
            Allocations(text, "Near it, freed lately", fault.HeadRecentFreedAllocationNode);
        }
        if (dred.GetAutoBreadcrumbsOutput1(out DredAutoBreadcrumbsOutput1 crumbs).Success)
        {
            int lists = 0, unfinished = 0;
            for (AutoBreadcrumbNode1? node = crumbs.HeadAutoBreadcrumbNode; node is not null; node = node.Next)
            {
                lists++;
                AutoBreadcrumbOp[] history = node.CommandHistory ?? [];
                int done = node.LastBreadcrumbValue ?? 0;
                if (done >= history.Length)
                    continue;
                unfinished++;
                text.Append($"\n  Unfinished: {node.CommandListDebugName ?? "a list"} on {node.CommandQueueDebugName ?? "a queue"}, {done} of {history.Length} operations done:");
                for (int i = Math.Max(0, done - Around); i < Math.Min(history.Length, done + Around); i++)
                    text.Append($"\n    {(i == done ? "→" : " ")} {i}: {history[i]}");
            }
            text.Append($"\n  ({lists} lists in the breadcrumbs, {unfinished} unfinished.)");
        }
        return text.Length == 0 ? " Device Removed Extended Data has nothing to add." : text.ToString();
    }

    private static void Allocations(System.Text.StringBuilder text, string what, DredAllocationNode1? node)
    {
        int count = 0;
        for (; node is not null && count < 12; node = node.Next, count++)
            text.Append($"\n  {what}: {node.ObjectName ?? "(unnamed)"} ({node.AllocationType})");
    }
}
