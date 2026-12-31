using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using Buffer = HikariHopper.Gpu.Buffer;
using Texture = HikariHopper.Gpu.Texture;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>What the ambient map takes of an hour's timecycle (Rdr2Sky.AmbientAt), as Rdr2/ambient.hlsl's constants.</summary>
/// <param name="Sky">The sky's tint by its intensity, then how far up from the horizon it's faded in.</param>
/// <param name="Falloff">How the sky's light fades with the distance: from, to, and the least of it.</param>
/// <param name="Bounce">How much light bounces, and how wide the cone it's gathered in is.</param>
/// <param name="Indirect">How much of all of it is taken.</param>
/// <param name="RoomDown">The light its lamps are taken to fill an interior with, on what faces up.</param>
/// <param name="RoomUp">And on every side.</param>
internal readonly record struct Rdr2AmbientValues(Vector4 Sky, Vector4 Falloff, Vector4 Bounce, float Indirect, Vector4 Direct, Vector4 Reflected, Vector4 RoomDown, Vector4 RoomUp);

/// <summary>
/// The light Red Dead Redemption 2's world takes from around it (Rdr2/ambient_build.hlsl): the sky by how open each place
/// is to it, and what the ground around sends back, in a map 256 m across round the camera and one of the whole world,
/// built on the GPU from the game's own maps of the ground when the light changes, the camera's moved on or tiles have
/// come. And the game's ambient volumes round the camera, which the surfaces read themselves. The tiles are read in the
/// background, nearest first.
/// </summary>
internal sealed class Rdr2AmbientMap : IDisposable
{
    /// <summary>The constants' size: Rdr2/ambient.hlsl's Rdr2AmbientMaps.</summary>
    internal const int Bytes = 31 * 16;

    // How many of them are the hour's and the camera's; then come the tiles held, and the volumes.
    private const int Hour = 11;

    private const int Tile = Rdr2AmbientFiles.TileTexels, Column = Rdr2AmbientFiles.VolumeTexels, Reach = Rdr2AmbientFiles.ReachTexels;
    // The atlases' tiles a side, and how many of them are held to each side of the camera's: all but one row and column.
    private const int TilesAcross = 4, VolumesAcross = 8, TileReach = 1, VolumeReach = 3;
    private const int SkyTexels = 64, MapTexels = 128, NearLightTexels = 256, LightMips = 5, ReflectionMips = 5;
    /// <summary>The texels a side of the sky's reflection and of the clouds all round: Rdr2/ambient.hlsl's RDR2_REFLECTION_TEXELS.</summary>
    internal const int ReflectionTexels = 256;
    private const uint Layers = 7;
    private const float West = -7680, South = -8192, North = 4096, World = 12288;
    // The maps round the camera move this far at a time: the light map's widest texel, so that what it holds doesn't swim.
    private const float Step = 32;
    // The tiles read together, and so the most uploaded in a frame.
    private const int Batch = 6;

    private readonly ViewportRenderer renderer;
    private readonly Rdr2AmbientFiles files;
    private readonly List<Texture> owned = [];
    private readonly Texture bent, albedo, height, worldBent, worldAlbedo, worldHeight, reach, volumeBase, volumeSides, volumeEnds;
    private readonly BindGroup inputs;
    private readonly List<(ComputePipeline Pipeline, BindGroup Group, uint Texels)> passes = [];
    private readonly Vector4[] values = new Vector4[Bytes / 16], built = new Vector4[Hour];
    private readonly Vector4[] lit = new Vector4[Rdr2Sky.Vectors];
    private readonly HashSet<(bool Volume, int Tile)> absent = [];
    private readonly int[] tiles = [.. Enumerable.Repeat(-1, TilesAcross * TilesAcross)], volumes = [.. Enumerable.Repeat(-1, VolumesAcross * VolumesAcross)];
    private Task<List<(bool Volume, int Tile, object? Data)>>? reading;
    private Task<Rdr2AmbientFiles.Ground?>? world;
    private bool stale = true, shown;

    /// <summary>How many times the maps have been built; for tests.</summary>
    internal int Builds { get; private set; }

    /// <summary>Whether tiles round the camera are still to be read.</summary>
    internal bool Busy => world is not null || reading is not null || Boxes.Busy;

    /// <summary>What the surfaces read, by Rdr2/ambient_light.hlsl's bindings: the maps, the volumes and the sky's reflection.</summary>
    internal TextureView[] Views { get; }

    /// <summary>Where the clouds all round are to be drawn (Rdr2CloudPasses), over the ways of the reflection; none till they are.</summary>
    internal TextureView CloudsRound { get; }

    internal Buffer Constants { get; }

    /// <summary>The ambient boxes round the camera, which the surfaces read with the volumes.</summary>
    internal Rdr2AmbientBoxes Boxes { get; }

    internal Sampler Wrap { get; }

    internal Sampler Clamp { get; }

    internal Rdr2AmbientMap(ViewportRenderer renderer, Rdr2AmbientFiles files, BindGroupLayout nothingLayout, BindGroupLayout domeLayout)
    {
        this.renderer = renderer;
        this.files = files;
        Boxes = new Rdr2AmbientBoxes(renderer, files.Boxes, files.Zone);
        Device device = renderer.Device;
        Texture Made(TextureFormat format, uint width, uint high, uint layers = 1, uint mips = 1, bool written = false, TextureDimension dimension = TextureDimension.D2, bool cleared = false)
        {
            Texture made = device.CreateTexture(new TextureDescriptor
            {
                // The maps are read back by the tests too.
                Usage = TextureUsage.TextureBinding | (written ? TextureUsage.StorageBinding | TextureUsage.CopySrc : TextureUsage.CopyDst)
                    // Only what can be drawn into starts cleared; the rest holds whatever its memory last did.
                    | (cleared ? TextureUsage.RenderAttachment : 0),
                Dimension = dimension,
                Size = new Extent3D(width, high, layers),
                Format = format,
                MipLevelCount = mips,
                SampleCount = 1,
            });
            owned.Add(made);
            return made;
        }
        const uint Atlas = Tile * TilesAcross, VolumeAtlas = Column * VolumesAcross;
        bent = Made(TextureFormat.BC1RGBAUnorm, Atlas, Atlas);
        albedo = Made(TextureFormat.BC1RGBAUnormSrgb, Atlas, Atlas);
        height = Made(TextureFormat.R16Float, Atlas, Atlas);
        worldBent = Made(TextureFormat.BC1RGBAUnorm, Tile, Tile);
        worldAlbedo = Made(TextureFormat.BC1RGBAUnorm, Tile, Tile);
        worldHeight = Made(TextureFormat.RGBA16Float, Tile, Tile);
        reach = Made(TextureFormat.RGBA8Unorm, Reach * VolumesAcross, Reach * VolumesAcross);
        volumeBase = Made(TextureFormat.R32Float, VolumeAtlas, VolumeAtlas);
        volumeSides = Made(TextureFormat.RGBA8Unorm, VolumeAtlas, VolumeAtlas, Rdr2AmbientFiles.VolumeLayers, dimension: TextureDimension.D3);
        volumeEnds = Made(TextureFormat.RGBA8Unorm, VolumeAtlas, VolumeAtlas, Rdr2AmbientFiles.VolumeLayers, dimension: TextureDimension.D3);
        TextureView Map(uint texels) => Made(TextureFormat.RGBA16Float, texels, texels, Layers, written: true).CreateView();
        TextureView skyTraced = Map(SkyTexels), sky = Map(SkyTexels), near = Map(MapTexels), whole = Map(MapTexels);
        Texture nearLight = Made(TextureFormat.RGBA16Float, NearLightTexels, NearLightTexels, mips: LightMips, written: true);
        Texture worldLight = Made(TextureFormat.RGBA16Float, MapTexels, MapTexels, mips: LightMips, written: true);
        Texture reflection = Made(TextureFormat.RGBA16Float, ReflectionTexels, ReflectionTexels, mips: ReflectionMips, written: true);
        // Read before the clouds are first drawn, which takes some frames.
        Texture clouds = Made(TextureFormat.RGBA16Float, ReflectionTexels, ReflectionTexels, mips: ReflectionMips, written: true, cleared: true);
        Views = [near, whole, volumeBase.CreateView(), volumeSides.CreateView(), volumeEnds.CreateView(), reflection.CreateView()];
        Constants = device.CreateBuffer(new BufferDescriptor { Size = Bytes, Usage = BufferUsage.Uniform | BufferUsage.CopyDst });
        Sampler Filtering(AddressMode mode) => device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = mode,
            AddressModeV = mode,
            AddressModeW = AddressMode.ClampToEdge,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Linear,
        });
        Wrap = Filtering(AddressMode.Repeat);
        Clamp = Filtering(AddressMode.ClampToEdge);

        static BindGroupLayoutEntry Read(uint binding, TextureViewDimension dimension = TextureViewDimension.D2) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Compute,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = dimension },
        };
        static BindGroupLayoutEntry Written(uint binding, TextureViewDimension dimension) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Compute,
            StorageTexture = new StorageTextureBindingLayout
                { Access = StorageTextureAccess.WriteOnly, Format = TextureFormat.RGBA16Float, ViewDimension = dimension },
        };
        static BindGroupLayoutEntry Sampling(uint binding) => new()
            { Binding = binding, Visibility = ShaderStage.Compute, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } };
        BindGroupLayout Layout(params BindGroupLayoutEntry[] entries) => device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = entries });
        BindGroupLayout inputLayout = Layout([new BindGroupLayoutEntry
        {
            Binding = 0,
            Visibility = ShaderStage.Compute,
            Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = Bytes },
        }, Sampling(1), Sampling(2), .. Enumerable.Range(3, 7).Select(binding => Read((uint)binding))]);
        inputs = device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = inputLayout,
            Entries =
            [
                new BindGroupEntry { Binding = 0, Buffer = Constants, Size = Bytes },
                new BindGroupEntry { Binding = 1, Sampler = Wrap },
                new BindGroupEntry { Binding = 2, Sampler = Clamp },
                .. new[] { bent, albedo, height, worldBent, worldAlbedo, worldHeight, reach }
                    .Select((texture, i) => new BindGroupEntry { Binding = (uint)i + 3, TextureView = texture.CreateView() }),
            ],
        });

        // What each pass reads (harmonics, a light map) and writes: the bindings in Rdr2/ambient_build.hlsl's last group.
        const TextureViewDimension Array = TextureViewDimension.D2Array;
        BindGroupLayout traced = Layout(Written(2, Array), Read(4)), blurred = Layout(Read(0, Array), Written(2, Array)),
            lightMap = Layout(Read(0, Array), Written(3, TextureViewDimension.D2)),
            nearMap = Layout(Read(0, Array), Read(1), Written(3, TextureViewDimension.D2)),
            mip = Layout(Read(1), Written(3, TextureViewDimension.D2)),
            reflected = Layout(Read(1), Written(3, TextureViewDimension.D2), Read(4)), ambient = Layout(Read(0, Array), Read(1), Written(2, Array));
        Lazy<ShaderModule> module = new(() => device.CreateShaderModule("rdr2/ambient-build"));
        void Pass(string entry, uint texels, BindGroupLayout layout, params (uint Binding, TextureView View)[] entries)
        {
            ComputePipeline pipeline = renderer.GpuDevice.Compute($"rdr2-ambient/{entry}", () => device.CreateComputePipelineSync(new ComputePipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [nothingLayout, domeLayout, inputLayout, layout] }),
                Compute = new ComputeState { Module = module.Value, EntryPoint = entry },
            }));
            passes.Add((pipeline, device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = layout,
                Entries = [.. entries.Select(entry => new BindGroupEntry { Binding = entry.Binding, TextureView = entry.View })],
            }), texels));
        }
        static TextureView Level(Texture texture, int level) => texture.CreateView(new TextureViewDescriptor
            { Dimension = TextureViewDimension.D2, BaseMipLevel = (uint)level, MipLevelCount = 1, ArrayLayerCount = 1 });
        TextureView[] nearLevels = [.. Enumerable.Range(0, LightMips).Select(level => Level(nearLight, level))];
        TextureView[] worldLevels = [.. Enumerable.Range(0, LightMips).Select(level => Level(worldLight, level))];
        TextureView nearLit = nearLight.CreateView(), worldLit = worldLight.CreateView();
        TextureView[] cloudLevels = [.. Enumerable.Range(0, ReflectionMips).Select(level => Level(clouds, level))];
        TextureView cloudy = clouds.CreateView();
        CloudsRound = cloudLevels[0];
        void Mips(TextureView[] levels, uint texels)
        {
            for (int level = 1; level < levels.Length; level++)
                Pass("cs_rdr2_light_mip", texels >> level, mip, (1, levels[level - 1]), (3, levels[level]));
        }
        Mips(cloudLevels, ReflectionTexels);
        Pass("cs_rdr2_ambient_sky", SkyTexels, traced, (2, skyTraced), (4, cloudy));
        Pass("cs_rdr2_ambient_sky_blur", SkyTexels, blurred, (0, skyTraced), (2, sky));
        // Each light map takes in the ambient made from it: twice over.
        foreach (string light in (ReadOnlySpan<string>)["cs_rdr2_light_world_first", "cs_rdr2_light_world"])
        {
            Pass(light, MapTexels, lightMap, (0, light.EndsWith("first", StringComparison.Ordinal) ? sky : whole), (3, worldLevels[0]));
            Mips(worldLevels, MapTexels);
            Pass("cs_rdr2_ambient_world", MapTexels, ambient, (0, sky), (1, worldLit), (2, whole));
        }
        foreach (string light in (ReadOnlySpan<string>)["cs_rdr2_light_near_first", "cs_rdr2_light_near"])
        {
            Pass(light, NearLightTexels, nearMap, (0, light.EndsWith("first", StringComparison.Ordinal) ? whole : near), (1, worldLit), (3, nearLevels[0]));
            Mips(nearLevels, NearLightTexels);
            Pass("cs_rdr2_ambient_near", MapTexels, ambient, (0, sky), (1, nearLit), (2, near));
        }
        // What's reflected takes the ground's light from the light map just built.
        for (int level = 0; level < ReflectionMips; level++)
            Pass($"cs_rdr2_reflection_{level}", (uint)ReflectionTexels >> level, reflected, (1, nearLit), (3, Level(reflection, level)), (4, cloudy));
        world = Task.Run(() => Quietly(files.ReadWorld));
    }

    // A map of the game's, or none where it can't be read: the world may be closed meanwhile.
    private static T? Quietly<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or ArgumentException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Takes in what's been read, moves on with the camera, and builds the maps again where what they're made from has
    /// changed: <paramref name="hour"/>, the sky's constants <paramref name="dome"/> (bound as
    /// <paramref name="domeGroup"/>), the clouds all round (<paramref name="clouded"/>) or the ground held. After the sky's light on the world is worked out.
    /// </summary>
    internal void Update(CommandEncoder encoder, in Rdr2AmbientValues hour, ReadOnlySpan<Vector4> dome, BindGroup nothing, BindGroup domeGroup, bool clouded = false)
    {
        if (world is { IsCompleted: true })
        {
            if (world.GetAwaiter().GetResult() is { } ground)
            {
                Write(worldBent, ground.Bent, 0, 0, Tile, Tile, Tile * 2);
                Write(worldAlbedo, ground.Albedo, 0, 0, Tile, Tile, Tile * 2);
                Write(worldHeight, ground.Height, 0, 0, Tile, Tile, Tile * 8);
                shown = stale = true;
            }
            world = null;
        }
        // Without the game's maps the world keeps the sky's ambient alone.
        if (!shown)
            return;
        Vector3 eye = renderer.Camera.Eye;
        Read(eye);
        Boxes.Update(eye);
        var middle = new Vector2(MathF.Round(eye.X / Step), MathF.Round(eye.Y / Step)) * Step;
        values[0] = new(middle.X - 128, middle.Y - 128, 1 / 256f, 1);
        values[1] = new(middle.X - 256, middle.Y - 256, 1 / 512f, 0);
        values[2] = new(West, South, 1 / World, hour.Indirect);
        // The air's as thick a few metres up or down.
        values[3] = new(middle, MathF.Round(eye.Z / 64) * 64, 0);
        values[4] = hour.Sky;
        values[5] = hour.Falloff;
        values[6] = hour.Bounce;
        values[7] = hour.Direct;
        values[8] = hour.Reflected;
        values[9] = hour.RoomDown;
        values[10] = hour.RoomUp;
        if (!stale && !clouded && values.AsSpan(0, Hour).SequenceEqual(built) && SameSky(dome, lit))
            return;
        stale = false;
        values.AsSpan(0, Hour).CopyTo(built);
        dome.CopyTo(lit);
        MemoryMarshal.Cast<int, Vector4>(tiles).CopyTo(values.AsSpan(Hour));
        MemoryMarshal.Cast<int, Vector4>(volumes).CopyTo(values.AsSpan(Hour + 4));
        renderer.Queue.WriteBuffer(Constants, 0, (ReadOnlySpan<Vector4>)values);
        Builds++;
        ComputePassEncoder pass = encoder.BeginComputePass();
        ComputePipeline? set = null;
        foreach (var (pipeline, group, texels) in passes)
        {
            if (!ReferenceEquals(set, pipeline))
            {
                pass.SetPipeline(set = pipeline);
                pass.SetBindGroup(0, nothing);
                pass.SetBindGroup(1, domeGroup);
                pass.SetBindGroup(2, inputs);
            }
            pass.SetBindGroup(3, group);
            pass.DispatchWorkgroups((texels + 7) / 8, (texels + 7) / 8, 1);
        }
        pass.End();
    }

    // Whether the sky's light is as it was: all of the dome's constants but the stars', the camera's and the fog's.
    private static bool SameSky(ReadOnlySpan<Vector4> a, ReadOnlySpan<Vector4> b) =>
        a[..(Rdr2Sky.TableVectors + 4)].SequenceEqual(b[..(Rdr2Sky.TableVectors + 4)])
        && a.Slice(Rdr2Sky.TableVectors + 13, 2).SequenceEqual(b.Slice(Rdr2Sky.TableVectors + 13, 2))
        && a[Rdr2Sky.TableVectors + 16] == b[Rdr2Sky.TableVectors + 16] && a.Slice(Rdr2Sky.KeyWay, 3).SequenceEqual(b.Slice(Rdr2Sky.KeyWay, 3));

    // Takes in the tiles that were read, and reads the nearest that are missing.
    private void Read(Vector3 eye)
    {
        if (reading is { IsCompleted: true })
        {
            foreach (var (volume, tile, data) in reading.GetAwaiter().GetResult())
                switch (data)
                {
                    case Rdr2AmbientFiles.Ground ground:
                    {
                        int column = tile % Rdr2AmbientFiles.Tiles % TilesAcross, row = tile / Rdr2AmbientFiles.Tiles % TilesAcross;
                        Write(bent, ground.Bent, column, row, Tile, Tile, Tile * 2);
                        Write(albedo, ground.Albedo, column, row, Tile, Tile, Tile * 2);
                        Write(height, ground.Height, column, row, Tile, Tile, Tile * 2);
                        tiles[row * TilesAcross + column] = tile;
                        stale = true;
                        break;
                    }
                    case Rdr2AmbientFiles.Volume columns:
                    {
                        int column = tile % Rdr2AmbientFiles.Volumes % VolumesAcross, row = tile / Rdr2AmbientFiles.Volumes;
                        // The volumes' rows run north, and so does their atlas.
                        int up = (Rdr2AmbientFiles.Volumes - 1 - row) % VolumesAcross;
                        Write(volumeBase, columns.Base, column, up, Column, Column, Column * 4);
                        Write(volumeSides, columns.Sides, column, up, Column, Column, Column * 4, Rdr2AmbientFiles.VolumeLayers);
                        Write(volumeEnds, columns.Ends, column, up, Column, Column, Column * 4, Rdr2AmbientFiles.VolumeLayers);
                        Write(reach, columns.Reach, column, up, Reach, Reach, Reach * 4);
                        volumes[row % VolumesAcross * VolumesAcross + column] = tile;
                        stale = true;
                        break;
                    }
                    default:
                        absent.Add((volume, tile));
                        break;
                }
            reading = null;
        }
        if (reading is not null)
            return;
        (bool Volume, int Tile)[] next =
        [
            .. Round(eye, false).Concat(Round(eye, true)).Where(tile => !absent.Contains((tile.Volume, tile.Tile)) && !Held(tile.Volume, tile.Tile))
                .OrderBy(tile => tile.Away).Take(Batch).Select(tile => (tile.Volume, tile.Tile)),
        ];
        if (next.Length > 0)
            reading = Task.Run(() => next.Select(tile => (tile.Volume, tile.Tile, (object?)(tile.Volume
                ? Quietly(() => files.ReadVolume(tile.Tile % Rdr2AmbientFiles.Volumes, tile.Tile / Rdr2AmbientFiles.Volumes))
                : Quietly(() => files.ReadTile(tile.Tile % Rdr2AmbientFiles.Tiles, tile.Tile / Rdr2AmbientFiles.Tiles))))).ToList());
    }

    private bool Held(bool volume, int tile) => volume
        ? volumes[tile / Rdr2AmbientFiles.Volumes % VolumesAcross * VolumesAcross + tile % Rdr2AmbientFiles.Volumes % VolumesAcross] == tile
        : tiles[tile / Rdr2AmbientFiles.Tiles % TilesAcross * TilesAcross + tile % Rdr2AmbientFiles.Tiles % TilesAcross] == tile;

    // The tiles to hold round a camera, with how far their middles are from it.
    internal static IEnumerable<(bool Volume, int Tile, float Away)> Round(Vector3 eye, bool volume)
    {
        int across = volume ? Rdr2AmbientFiles.Volumes : Rdr2AmbientFiles.Tiles, reach = volume ? VolumeReach : TileReach;
        float size = World / across;
        int column = (int)MathF.Floor((eye.X - West) / size), row = (int)MathF.Floor((North - eye.Y) / size);
        for (int y = Math.Max(row - reach, 0); y <= Math.Min(row + reach, across - 1); y++)
            for (int x = Math.Max(column - reach, 0); x <= Math.Min(column + reach, across - 1); x++)
                yield return (volume, x + y * across,
                    Vector2.Distance(new(eye.X, eye.Y), new(West + (x + .5f) * size, North - (y + .5f) * size)));
    }

    private void Write(Texture texture, byte[] data, int column, int row, int width, int high, int pitch, uint layers = 1)
    {
        int rows = texture.GetFormat() is TextureFormat.BC1RGBAUnorm or TextureFormat.BC1RGBAUnormSrgb ? high / 4 : high;
        renderer.Queue.WriteTexture(new TexelCopyTextureInfo { Texture = texture, Origin = new Origin3D((uint)(column * width), (uint)(row * high)), Aspect = TextureAspect.All },
            data, new TexelCopyBufferLayout { BytesPerRow = (uint)pitch, RowsPerImage = (uint)rows }, new Extent3D((uint)width, (uint)high, layers));
    }

    public void Dispose()
    {
        foreach (Texture texture in owned)
            texture.Destroy();
        Constants.Destroy();
        Boxes.Dispose();
    }
}
