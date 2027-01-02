using System.Runtime.CompilerServices;
using CommonFury;
using CommonFury.Hashing;
using CommonFury.Textures;
using FiveFury;
using FiveFury.Textures;
using FiveFury.Ytd;
using Texture = FiveFury.Textures.Texture;
using HikariHopper.Textures;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.Games.Gta5.Textures;

/// <summary>GTA V's texture dictionaries: RSC7 resources, read and written by FiveFury for either edition.</summary>
public sealed class YtdFormat : TextureDictionaryFormat
{
    public static YtdFormat Instance { get; } = new();

    public override string Extension => ".ytd";

    public override uint Magic => FiveFury.Resources.ResourceHeader.Magic;

    public override TextureSet Read(ReadOnlySpan<byte> data)
    {
        Ytd ytd = Ytd.Read(data);
        return TextureSet.Gta5(ytd.Textures, ytd.Target);
    }

    internal override IReadOnlyList<DictionaryTexture> ViewerTextures(byte[] data) => Rendering.Gta5Textures.Of(Ytd.Read(data).Dictionary);
}

/// <summary>
/// A GTA V dictionary in the editor: its edition, whose layouts and limits differ. A texture read from one of the game's
/// files is written back with what FiveFury read with it (usage, flags, the stored descriptor); one the editor made
/// gets FiveFury's defaults.
/// </summary>
public sealed record YtdSource(GameTarget Target) : TextureDictionarySource
{
    public override TextureDictionaryFormat Format => YtdFormat.Instance;

    // The FiveFury texture each texture of the editor's was read as; edits find theirs through DictionaryTexture.Original.
    private static readonly ConditionalWeakTable<DictionaryTexture, Texture> Read = [];
    // And back: one texture each, so the viewers and the editor share it, and its upload.
    private static readonly ConditionalWeakTable<Texture, DictionaryTexture> Converted = [];

    public static YtdSource Legacy { get; } = new(GameTarget.Legacy);

    public static YtdSource Enhanced { get; } = new(GameTarget.Enhanced);

    public static YtdSource Of(GameTarget target) => target == GameTarget.Enhanced ? Enhanced : Legacy;

    public override int MaximumDimension => Target == GameTarget.Enhanced ? 0xFFFF : 0x7FFF;

    /// <summary>
    /// The texture for one FiveFury read, the same one each time: over its pixels, not a copy. One FiveFury can't lay out
    /// is refused (<see cref="ValidationException"/>).
    /// </summary>
    public static DictionaryTexture Of(Texture texture) => Converted.GetValue(texture, static texture =>
    {
        var read = new DictionaryTexture(texture.Name ?? "", texture.ToSurface());
        Read.AddOrUpdate(read, texture);
        return read;
    });

    /// <summary>
    /// <paramref name="texture"/> as FiveFury writes it: the very texture it was read as when unchanged, a copy of that
    /// one with its usage and descriptor when edited, or a new one.
    /// </summary>
    public static Texture ToTexture(DictionaryTexture texture)
    {
        if (!Read.TryGetValue(texture.Original, out Texture? original))
            return Made.GetValue(texture, static made => Texture.FromSurface(made.Surface, made.Name));
        return ReferenceEquals(texture, texture.Original) ? original : Made.GetValue(texture, edited => Edited(edited, original));
    }

    // Those made for textures edited or new: the same one each time, as those read are.
    private static readonly ConditionalWeakTable<DictionaryTexture, Texture> Made = [];

    private static Texture Edited(DictionaryTexture texture, Texture original)
    {
        Texture written = original.With(texture.Surface);
        if (written.Name != texture.Name)
        {
            // Renamed: a copy, so the texture it was read as keeps its own name.
            if (ReferenceEquals(written, original))
                written = original.With(new TextureSurface(texture.Width, texture.Height, texture.Format, texture.MipCount,
                    texture.Surface.Data.ToArray(), texture.Shape));
            written.Name = texture.Name;
        }
        return written;
    }

    /// <summary>FiveFury's dictionary of <paramref name="textures"/>.</summary>
    public static TextureDictionary Dictionary(IEnumerable<DictionaryTexture> textures)
    {
        var dictionary = new TextureDictionary();
        dictionary.Textures.AddRange(textures.Select(ToTexture));
        return dictionary;
    }

    public override ValidationReport Validate(IEnumerable<DictionaryTexture> textures) => new Ytd(Dictionary(textures), Target).Validate();

    // The library's own checks on a dictionary, which its export makes.
    public override ValidationReport ValidateExtract(IEnumerable<DictionaryTexture> textures) => Dictionary(textures).Validate();

    public override string Usage(DictionaryTexture texture) =>
        UsageName(Read.TryGetValue(texture.Original, out Texture? original) ? original.Usage : TextureUsage.Default);

    /// <summary>Python's <c>TextureUsage</c> member names (<c>DEFAULT</c>, <c>ENVEFF</c>…); undefined values show as numbers.</summary>
    internal static string UsageName(TextureUsage usage) => usage switch
    {
        TextureUsage.EnvironmentEffect => "ENVEFF",
        _ when Enum.IsDefined(usage) => usage.ToString().ToUpperInvariant(),
        _ => ((byte)usage).ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// FiveFury writes empty dictionaries natively for both editions, and places every allocation within one page. The
    /// written bytes must read back strictly, validate and reproduce the textures.
    /// </summary>
    public override byte[] WriteQuickly(TextureSet dictionary) =>
        Repaired(dictionary).Write(compression: System.IO.Compression.CompressionLevel.NoCompression);

    // Textures as an exporter described them, put right: their pixels are as they were.
    private Ytd Repaired(TextureSet dictionary)
    {
        Ytd model = new(Dictionary(dictionary.Textures), Target);
        FiveFury.Assets.AssetRepair.Repair(model);
        return model;
    }

    public override byte[] Write(TextureSet dictionary)
    {
        Ytd model = Repaired(dictionary);
        if (dictionary.Textures.IsEmpty)
            return model.Write(allowEmpty: true);
        byte[] result = model.Write();
        Ytd reread = Ytd.Read(result);
        reread.Validate().ThrowIfInvalid();
        if (reread.Target != Target || reread.Textures.Count != dictionary.Textures.Length)
            throw new InvalidDataException("YTD round-trip changed the target or texture count");
        DictionaryTexture[] ordered = [.. dictionary.Textures.OrderBy(texture => Jenkins.Hash(texture.Name))];
        for (int index = 0; index < ordered.Length; index++)
            if (!ordered[index].SameContent(new DictionaryTexture(reread.Textures[index].Name ?? "", reread.Textures[index].ToSurface())))
                throw new InvalidDataException($"YTD round-trip changed texture data: {ordered[index].Name}");
        return result;
    }
}

/// <summary>What a GTA V dictionary is in the editor, as one game's.</summary>
public static class Gta5TextureSet
{
    extension(TextureSet set)
    {
        /// <summary>A GTA V dictionary of FiveFury's <paramref name="textures"/>, for <paramref name="target"/>'s edition.</summary>
        public static TextureSet Gta5(IEnumerable<Texture> textures, GameTarget target) => new(textures.Select(YtdSource.Of), YtdSource.Of(target));

        /// <summary>A GTA V dictionary of the editor's <paramref name="textures"/>, for <paramref name="target"/>'s edition.</summary>
        public static TextureSet Gta5(IEnumerable<DictionaryTexture> textures, GameTarget target) => new(textures, YtdSource.Of(target));

        /// <summary>Its edition.</summary>
        /// <exception cref="InvalidOperationException">Another game's dictionary.</exception>
        public GameTarget Target => set.Source is YtdSource ytd ? ytd.Target
            : throw new InvalidOperationException("Only GTA V's dictionaries have an edition");

        /// <summary>It as FiveFury's YTD.</summary>
        public Ytd ToYtd() => new(YtdSource.Dictionary(set.Textures), set.Target);
    }
}
