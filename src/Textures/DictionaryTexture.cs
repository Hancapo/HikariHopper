using CommonFury.Textures;

namespace HikariHopper.Textures;

/// <summary>
/// A texture in an edited dictionary, as the editor works on every game's: its name and its encoded pixels (CommonFury's
/// <see cref="TextureSurface"/>). What else its game stores with it (GTA V's usage and descriptor, RDR2's tile mode)
/// stays with the texture it was read as, <see cref="Original"/>, which the dictionary's source writes it back with.
/// </summary>
/// <remarks>Immutable, so the document, its undo history and background work share them.</remarks>
public sealed class DictionaryTexture
{
    /// <summary>A texture the editor made: no game texture of its own.</summary>
    public DictionaryTexture(string name, TextureSurface surface) : this(name, surface, null)
    {
    }

    private DictionaryTexture(string name, TextureSurface surface, DictionaryTexture? original)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(surface);
        Name = name;
        Surface = surface;
        Original = original ?? this;
    }

    public string Name { get; }

    public TextureSurface Surface { get; }

    /// <summary>The texture as read (or made) that this one was edited from; itself for one not edited.</summary>
    public DictionaryTexture Original { get; }

    public int Width => Surface.Width;

    public int Height => Surface.Height;

    public TextureFormat Format => Surface.Format;

    public int MipCount => Surface.MipCount;

    public TextureShape Shape => Surface.Shape;

    public IReadOnlyList<TextureMip> Mips => Surface.Mips;

    /// <summary>The encoded mip chain.</summary>
    public ReadOnlySpan<byte> Data => Surface.Data.Span;

    /// <summary>It under <paramref name="name"/>, with the same pixels and original.</summary>
    public DictionaryTexture WithName(string name) => name == Name ? this : new(name, Surface, Original);

    /// <summary>It with <paramref name="surface"/>'s pixels, such as an edit made from its own: the same name and original.</summary>
    public DictionaryTexture With(TextureSurface surface) => ReferenceEquals(surface, Surface) ? this : new(Name, surface, Original);

    /// <summary>One stored mip as RGBA8.</summary>
    public RgbaImage Decode(int mip = 0) => TextureCodec.Decode(Surface, mip);

    /// <summary>The same name, size, format, mips and bytes.</summary>
    public bool SameContent(DictionaryTexture other) =>
        ReferenceEquals(this, other) || Name == other.Name && SamePixels(other);

    /// <summary>The same size, format, mips and bytes, whatever the names.</summary>
    public bool SamePixels(DictionaryTexture other) =>
        ReferenceEquals(Surface, other.Surface)
        || Width == other.Width && Height == other.Height && Format == other.Format && MipCount == other.MipCount
            && Shape == other.Shape && Data.SequenceEqual(other.Data);
}
