using CommonFury;
using System.Collections.Immutable;
using FiveFury.Textures;

namespace HikariHopper.Textures;

/// <summary>
/// An immutable snapshot of an edited dictionary: its textures, in document order, and the dictionary it was read as
/// (<see cref="Source"/>), its game's, which checks and writes it.
/// </summary>
/// <remarks>The editor never mutates a <see cref="Texture"/> after placing it in a set, so snapshots can be shared by
/// the document, the undo history and background tasks. Constructing a set does not validate it.</remarks>
public sealed class TextureSet(IEnumerable<Texture> textures, TextureDictionarySource source)
{
    public ImmutableArray<Texture> Textures { get; } = [.. textures];

    /// <summary>The dictionary it was read as, its game's.</summary>
    public TextureDictionarySource Source { get; } = source;

    /// <summary>A snapshot of the same dictionary with <paramref name="textures"/>.</summary>
    public TextureSet WithTextures(IEnumerable<Texture> textures) => new(textures, Source);

    /// <summary>The names in document order (Python <c>Ytd.names()</c>).</summary>
    public IReadOnlyList<string> Names => [.. Textures.Select(texture => texture.Name ?? "")];

    /// <summary>A new FiveFury dictionary sharing these texture objects.</summary>
    public TextureDictionary ToDictionary()
    {
        var dictionary = new TextureDictionary();
        dictionary.Textures.AddRange(Textures);
        return dictionary;
    }

    /// <summary>Export validation for its game; an empty dictionary is valid.</summary>
    public ValidationReport Validate() => Source.Validate(Textures);

    /// <summary>Textures whose lower-cased name repeats an earlier one.</summary>
    public int DuplicateCount => Textures.Length - Textures.Select(texture => Lower(texture.Name)).Distinct().Count();

    /// <summary>Keeps the first texture of each lower-cased name, retaining object identity and order.</summary>
    public TextureSet WithoutDuplicates()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return WithTextures(Textures.Where(texture => seen.Add(Lower(texture.Name))));
    }

    internal static string Lower(string? name) => (name ?? "").ToLowerInvariant();
}
