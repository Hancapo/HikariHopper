using System.Buffers.Binary;
using System.Runtime.Versioning;
using CommonFury;
using HikariHopper.Core;

namespace HikariHopper.Textures;

/// <summary>
/// A game's texture dictionaries (<see cref="GameModule.TextureDictionaries"/>): how a standalone one is recognised,
/// by the four bytes it starts with, and read into the editor's <see cref="TextureSet"/>, whose
/// <see cref="TextureSet.Source"/> writes it back.
/// </summary>
public abstract class TextureDictionaryFormat
{
    public abstract string Extension { get; }

    internal static bool IsDictionary(string name)
    {
        ReadOnlySpan<char> extension = Path.GetExtension(name.AsSpan());
        foreach (GameModule module in GameCatalog.Modules)
            if (module.TextureDictionaries is { } format && extension.Equals(format.Extension, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>The first four bytes of one of its dictionaries, little-endian (RSC7, RSC8).</summary>
    public abstract uint Magic { get; }

    /// <summary>Reads one of its dictionaries.</summary>
    /// <exception cref="InvalidDataException">Data that isn't one it reads.</exception>
    public abstract TextureSet Read(ReadOnlySpan<byte> data);

    /// <summary>Reads one of its dictionaries' textures as the viewers draw them.</summary>
    /// <exception cref="InvalidDataException">Data that isn't one it reads.</exception>
    internal abstract IReadOnlyList<DictionaryTexture> ViewerTextures(byte[] data);

    /// <summary>The format of the game whose dictionaries start as <paramref name="data"/> does.</summary>
    /// <exception cref="InvalidDataException">No game's dictionaries start so.</exception>
    [SupportedOSPlatform("windows")]
    public static TextureDictionaryFormat Of(ReadOnlySpan<byte> data)
    {
        uint? magic = data.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(data) : null;
        foreach (GameModule module in GameCatalog.Modules)
            if (module.TextureDictionaries is { } format && format.Magic == magic)
                return format;
        throw new InvalidDataException("This isn't a texture dictionary of a game HikariHopper reads");
    }

    /// <summary>A dictionary's textures as the viewers draw them, read by the game whose dictionaries start as it does.</summary>
    /// <exception cref="InvalidDataException">No game's dictionaries start so, or it isn't one its game reads.</exception>
    [SupportedOSPlatform("windows")]
    internal static IReadOnlyList<DictionaryTexture> ViewerTexturesOf(byte[] data) => Of(data).ViewerTextures(data);
}

/// <summary>
/// The dictionary a <see cref="TextureSet"/> was read as, kept with its snapshots: its game's format, and what that
/// format keeps beyond the textures the editor works on (GTA V's edition, RDR2's stored textures). It checks and writes
/// the dictionary as its game needs.
/// </summary>
public abstract record TextureDictionarySource
{
    public abstract TextureDictionaryFormat Format { get; }

    /// <summary>The largest width or height a texture of it can have.</summary>
    public abstract int MaximumDimension { get; }

    /// <summary>What its game needs of a dictionary's textures before they are saved in it.</summary>
    public abstract ValidationReport Validate(IEnumerable<DictionaryTexture> textures);

    /// <summary>What its game needs of textures extracted from it, each to a file of its own.</summary>
    public virtual ValidationReport ValidateExtract(IEnumerable<DictionaryTexture> textures) => Validate(textures);

    /// <summary>What its game uses <paramref name="texture"/> for, as the list shows it (<c>DIFFUSE</c>…); empty when its game says none.</summary>
    public virtual string Usage(DictionaryTexture texture) => "";

    /// <summary>
    /// Writes <paramref name="dictionary"/>, a snapshot of this one, as a standalone dictionary of its game; nothing is
    /// returned that doesn't read back as the editor has it.
    /// </summary>
    public abstract byte[] Write(TextureSet dictionary);

    /// <summary>Writes it as fast as it can be, to be read again here and never kept: neither compressed nor read back.</summary>
    public virtual byte[] WriteQuickly(TextureSet dictionary) => Write(dictionary);
}
