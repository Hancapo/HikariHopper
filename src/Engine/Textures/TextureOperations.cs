using CommonFury.Textures;

namespace HikariHopper.Textures;

/// <summary>Editor transforms on encoded textures, ported from the TexFury calls of <c>texture_viewer.py</c> to
/// CommonFury's <see cref="TextureProcessing"/>. Every operation returns a new texture with the source's name and original,
/// or the source itself when nothing changed; textures are immutable.</summary>
public static class TextureOperations
{
    /// <summary>TexFury's default encoder effort for resize and format conversion.</summary>
    public const float DefaultQuality = 0.7f;

    /// <summary>Preview channel modes.</summary>
    public static IReadOnlySet<string> Channels { get; } = new HashSet<string>(StringComparer.Ordinal) { "rgba", "r", "g", "b", "a" };

    private static readonly Dictionary<string, ImageFilter> MipFilters = new(StringComparer.Ordinal)
    {
        ["box"] = ImageFilter.Box,
        ["triangle"] = ImageFilter.Triangle,
        ["cubic-bspline"] = ImageFilter.CubicBSpline,
        ["catmull-rom"] = ImageFilter.CatmullRom,
        ["mitchell"] = ImageFilter.Mitchell,
        ["point"] = ImageFilter.Point,
    };

    /// <summary>Resolves a dialog filter name (<c>mitchell</c>, <c>catmull-rom</c>…), ignoring case.</summary>
    /// <exception cref="ArgumentException">Unknown filter.</exception>
    public static ImageFilter MipFilter(string name) =>
        MipFilters.TryGetValue(name.ToLowerInvariant(), out ImageFilter filter) ? filter
            : throw new ArgumentException($"Unsupported mip filter: {name}");

    /// <summary>Decodes one stored mip to RGBA8; a single channel is shown as opaque grey (port of <c>decode_texture_image</c>).</summary>
    public static RgbaImage DecodeImage(DictionaryTexture texture, string mode = "rgba", int mip = 0)
    {
        if (!Channels.Contains(mode))
            throw new ArgumentException($"Unsupported texture channel: {mode}");
        if (mip < 0 || mip >= texture.MipCount)
            throw new ArgumentException($"Mip level {mip} is outside the stored texture chain");
        return ChannelView(texture.Decode(mip), mode);
    }

    /// <summary>
    /// <paramref name="image"/> as <paramref name="mode"/> shows it: unchanged for <c>rgba</c>, otherwise that one
    /// channel as opaque grey. One pass over memory, so a channel needs no new decode.
    /// </summary>
    public static RgbaImage ChannelView(RgbaImage image, string mode)
    {
        if (mode == "rgba")
            return image;
        int channel = mode switch { "r" => 0, "g" => 1, "b" => 2, "a" => 3, _ => throw new ArgumentException($"Unsupported texture channel: {mode}") };
        ReadOnlySpan<byte> source = image.Pixels;
        var pixels = new byte[source.Length];
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            byte value = source[offset + channel];
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = value;
            pixels[offset + 3] = 255;
        }
        return new RgbaImage(image.Width, image.Height, pixels);
    }

    /// <summary>Port of <c>_resize_texture</c>: TexFury <c>resize</c> decodes mip 0, resamples with the mip filter and
    /// re-encodes in the same format at quality 0.7. <paramref name="mipStopSize"/> is the native stop value.</summary>
    public static DictionaryTexture Resize(DictionaryTexture texture, int width, int height, ImageFilter filter, int mipStopSize, bool generateMipmaps)
    {
        var options = new TextureEncodingOptions
        {
            Format = texture.Format,
            Quality = DefaultQuality,
            GenerateMipmaps = generateMipmaps,
            MinimumMipDimension = Math.Max(1, mipStopSize),
            MipFilter = filter,
            Bc1Alpha = SourceBc1Alpha(texture),
        };
        return texture.With(TextureProcessing.Resize(texture.Surface, width, height, options, new ImageResizeOptions(filter, ColorSpace(texture.Format))));
    }

    /// <summary>Port of <c>_recalculate_mipmaps</c>: regenerates lower mips from the base image. Unlike TexFury, mip 0
    /// keeps its encoded bytes instead of being re-encoded.</summary>
    public static DictionaryTexture RecalculateMipmaps(DictionaryTexture texture, ImageFilter filter, int minMipSize) =>
        texture.With(TextureProcessing.GenerateMipmaps(texture.Surface, TextureDimensions.MipStopSize(texture.Width, texture.Height, minMipSize),
            filter, DefaultQuality));

    /// <summary>The texture with its full-size level alone: the chain stops where it starts. Mip 0 keeps its encoded bytes.</summary>
    public static DictionaryTexture DropMipmaps(DictionaryTexture texture, ImageFilter filter) => texture.MipCount <= 1
        ? texture
        : texture.With(TextureProcessing.GenerateMipmaps(texture.Surface, Math.Max(texture.Width, texture.Height), filter, DefaultQuality));

    /// <summary>
    /// Whether any of the texture's pixels is less than opaque, read from a small level of its chain: enough to say
    /// whether a format without alpha would lose something.
    /// </summary>
    public static bool UsesAlpha(DictionaryTexture texture)
    {
        int mip = 0;
        while (mip + 1 < texture.MipCount && Math.Max(texture.Width >> (mip + 1), texture.Height >> (mip + 1)) >= 64)
            mip++;
        return texture.Decode(mip).HasTransparency;
    }

    /// <summary>Port of <c>_change_texture_format</c>: TexFury <c>to_format</c> re-encodes mip 0 into the new format and
    /// regenerates the full chain. An explicit BC1 choice is opaque, as TexFury's <c>BC1</c>.</summary>
    public static DictionaryTexture ChangeFormat(DictionaryTexture texture, TextureFormat format, float quality, ImageFilter filter, int minMipSize,
        bool generateMipmaps = true)
    {
        var options = new TextureEncodingOptions
        {
            Format = format,
            Quality = Math.Clamp(quality, 0, 1),
            GenerateMipmaps = generateMipmaps,
            MinimumMipDimension = TextureDimensions.MipStopSize(texture.Width, texture.Height, minMipSize),
            MipFilter = filter,
        };
        return texture.With(TextureCodec.Encode(texture.Decode(), options));
    }

    /// <summary>Port of <c>_resize_to_power_of_two</c>; textures already at the rounded size are returned unchanged.</summary>
    public static DictionaryTexture ResizeToPowerOfTwo(DictionaryTexture texture, string mode, ImageFilter filter, int minMipSize, bool generateMipmaps)
    {
        (int width, int height) = TextureDimensions.PowerOfTwoDimensions(texture.Width, texture.Height, mode);
        if (width == texture.Width && height == texture.Height)
            return texture;
        return Resize(texture, width, height, filter, TextureDimensions.MipStopSize(width, height, minMipSize), generateMipmaps);
    }

    /// <summary>Port of <c>_replace_texture_from_image</c>: a DDS keeps its encoded chain when it already matches;
    /// other images are resampled to the texture's size and encoded in its format at quality 0.7.</summary>
    public static DictionaryTexture ReplaceFromImage(DictionaryTexture texture, string path, int width, int height, bool generateMipmaps, int mipStopSize)
    {
        DictionaryTexture replacement;
        if (string.Equals(Path.GetExtension(path), ".dds", StringComparison.OrdinalIgnoreCase))
        {
            replacement = new DictionaryTexture(texture.Name, DdsCodec.Read(path));
            if (replacement.Width != width || replacement.Height != height)
                replacement = Resize(replacement, width, height, ImageFilter.Mitchell, mipStopSize, generateMipmaps);
            if (replacement.Format != texture.Format)
            {
                var options = new TextureEncodingOptions
                {
                    Format = texture.Format,
                    Quality = DefaultQuality,
                    GenerateMipmaps = generateMipmaps,
                    MinimumMipDimension = Math.Max(1, mipStopSize),
                    Bc1Alpha = SourceBc1Alpha(texture.Format, replacement.Decode()),
                };
                replacement = replacement.With(TextureCodec.Encode(replacement.Decode(), options));
            }
        }
        else
        {
            RgbaImage image = TextureImport.ReadImageFile(path)
                .Resize(width, height, new ImageResizeOptions(ImageFilter.Mitchell, ColorSpace(texture.Format)));
            var options = new TextureEncodingOptions
            {
                Format = texture.Format,
                Quality = DefaultQuality,
                GenerateMipmaps = generateMipmaps,
                MinimumMipDimension = Math.Max(1, mipStopSize),
                Bc1Alpha = SourceBc1Alpha(texture.Format, image),
            };
            replacement = new DictionaryTexture(texture.Name, TextureCodec.Encode(image, options));
        }
        return Adopt(replacement, texture);
    }

    /// <summary>Port of <c>_to_fivefury_texture(texture, source)</c>: a texture made in place of <paramref name="source"/>
    /// takes its name and original, so it is written back with what its game stored with the source. Without a source it
    /// is unchanged.</summary>
    public static DictionaryTexture Adopt(DictionaryTexture created, DictionaryTexture? source) =>
        source is null || ReferenceEquals(created, source) || created.Name == source.Name && ReferenceEquals(created.Original, source.Original)
            ? created : source.With(created.Surface);

    private static ImageColorSpace ColorSpace(TextureFormat format) =>
        TextureFormats.IsSrgb(format) ? ImageColorSpace.Srgb : ImageColorSpace.Linear;

    // TexFury distinguished BC1 (opaque) from BC1A; DXGI does not. Keep an existing BC1 texture's punch-through
    // alpha whenever its own pixels are re-encoded, exactly as CommonFury's inferred Resize/GenerateMipmaps do.
    private static Bc1AlphaMode SourceBc1Alpha(DictionaryTexture texture) =>
        IsBc1(texture.Format) ? SourceBc1Alpha(texture.Format, texture.Decode()) : Bc1AlphaMode.Opaque;

    private static Bc1AlphaMode SourceBc1Alpha(TextureFormat format, RgbaImage image) =>
        IsBc1(format) && image.HasTransparency ? Bc1AlphaMode.PunchThrough : Bc1AlphaMode.Opaque;

    private static bool IsBc1(TextureFormat format) => format is TextureFormat.BC1Unorm or TextureFormat.BC1UnormSrgb;
}
