using System.Buffers.Binary;
using System.Runtime.Versioning;
using HikariHopper.Core;
using HikariHopper.Textures;

namespace HikariHopper.Rendering;

/// <summary>
/// A game's models (<see cref="GameModule.Models"/>): how one of its resources is recognised, by the four bytes it
/// starts with, read for the 3D viewer, and what becomes of the textures it carries when they are edited.
/// </summary>
internal abstract class ModelFormat
{
    // The explorer needs to offer a viewer before reading the file. The header selects the reader when names overlap.
    public abstract string? Kind(string name);
    public virtual bool IsDrawable(string name) => true;
    public virtual IReadOnlyList<string> DictionaryNames(string name) => [];

    public static ModelFormat? ForName(string name)
    {
        foreach (GameModule module in GameCatalog.Modules)
            if (module.Models is { } format && format.Kind(name) is not null)
                return format;
        return null;
    }

    /// <summary>The first four bytes of one of its resources, little-endian (RSC7, RSC8).</summary>
    public abstract uint Magic { get; }

    /// <summary>Reads one of its models, or collisions or navmeshes, for the 3D viewer.</summary>
    /// <exception cref="InvalidDataException">The file isn't one it reads.</exception>
    public abstract ModelContent Read(string name, ReadOnlySpan<byte> data, ModelReadInputs inputs);

    /// <summary>The textures a model carries in its own dictionaries, each name once: what its viewer's textures button shows.</summary>
    /// <exception cref="InvalidDataException">The file isn't a model it reads.</exception>
    public abstract IReadOnlyList<DictionaryTexture> EmbeddedTextures(string name, ReadOnlySpan<byte> data);

    /// <summary>
    /// Whether textures edited from a model go back into it, saved with it; otherwise they are a dictionary of their
    /// own, saved elsewhere, and laid over the model's in the viewer.
    /// </summary>
    public abstract bool TakesTexturesBack { get; }

    /// <summary>
    /// Whether the texture editor opens the model's file itself for its textures, so that a save of them is the model
    /// written again (<see cref="PutTextures"/>), rather than a dictionary made of them.
    /// </summary>
    public virtual bool EditsTexturesInFile(string name) => false;

    /// <summary>
    /// The model written again with <paramref name="textures"/> as its own, for one whose textures are edited in its
    /// file (<see cref="EditsTexturesInFile"/>); <paramref name="renamed"/> are those renamed, by the name they had.
    /// </summary>
    public virtual byte[] PutTextures(string name, byte[] data, IReadOnlyList<DictionaryTexture> textures,
        IReadOnlyDictionary<string, string>? renamed) => throw new NotSupportedException($"{name}'s textures aren't edited in its file");

    /// <summary>
    /// A standalone texture dictionary of the game's holding the model's own textures, or <paramref name="given"/>:
    /// what the texture editor opens them as.
    /// </summary>
    /// <exception cref="InvalidDataException">The file isn't a model it reads.</exception>
    /// <exception cref="NotSupportedException">A texture can't be written as the game stores it.</exception>
    public abstract byte[] EmbeddedDictionary(string name, ReadOnlySpan<byte> data, IReadOnlyList<DictionaryTexture>? given);

    /// <summary>The format of the game whose resources start as <paramref name="data"/> does.</summary>
    /// <exception cref="InvalidDataException">No game's models start so.</exception>
    [SupportedOSPlatform("windows")]
    public static ModelFormat Of(string name, ReadOnlySpan<byte> data)
    {
        uint? magic = data.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(data) : null;
        foreach (GameModule module in GameCatalog.Modules)
            if (module.Models is { } format && format.Magic == magic && format.Kind(name) is not null)
                return format;
        throw new InvalidDataException("This isn't a model of a game HikariHopper reads");
    }
}

/// <summary>
/// What a model is read with beside its own file: the dictionaries named for it, already read, and those searched
/// when a texture is still missing (<see cref="TextureLookup"/>); textures taking the place of its own, edited in the
/// texture editor, by the names they are given now; and a collision's materials, from the game.
/// </summary>
internal sealed record ModelReadInputs
{
    public ModelSource? Source { get; init; }
    public static ModelReadInputs None { get; } = new();

    /// <summary>The dictionaries named for the model, in the order they're looked in.</summary>
    public IReadOnlyList<byte[]> Dictionaries { get; init; } = [];

    /// <summary>The game's dictionaries for it, searched in order when a texture is still missing.</summary>
    public IReadOnlyList<NearbyDictionary> Nearby { get; init; } = [];

    /// <summary>Textures that take the place of those of their names, even the model's own.</summary>
    public IReadOnlyList<DictionaryTexture>? Overrides { get; init; }

    /// <summary>The dictionaries the game's texture directory says hold a texture of a name; null when it can't say.</summary>
    public Func<string, IReadOnlyList<NearbyDictionary>?>? Elsewhere { get; init; }

    /// <summary>The other dictionaries beside the model, searched when the directory can't say.</summary>
    public IReadOnlyList<NearbyDictionary>? Beside { get; init; }

    /// <summary>The game's collision materials, naming a collision's: its library's catalog, which its model format reads.</summary>
    public object? CollisionMaterials { get; init; }

    /// <summary>The textures renamed in the texture editor since the model was read, by the name they had.</summary>
    public IReadOnlyDictionary<string, string>? Renamed { get; init; }

    /// <summary>The model's texture lookup: <see cref="Dictionaries"/> as each game reads them, then the searches.</summary>
    public TextureLookup Lookup() => new(Parsed(), Nearby, Overrides, Elsewhere, Beside) { Renamed = Renamed };

    // The dictionaries named for a model, as the viewer reads them; those that can't be read left out.
    private List<IReadOnlyList<DictionaryTexture>> Parsed()
    {
        var named = new List<IReadOnlyList<DictionaryTexture>>();
        foreach (byte[] dictionary in Dictionaries)
        {
            try
            {
                named.Add(TextureDictionaryFormat.ViewerTexturesOf(dictionary));
            }
            catch (Exception error) when (error is InvalidDataException or EndOfStreamException or ArgumentException or NotSupportedException)
            {
            }
        }
        return named;
    }
}

internal sealed record ModelSource(LoadedGame? Game, string? ArchivePath);
