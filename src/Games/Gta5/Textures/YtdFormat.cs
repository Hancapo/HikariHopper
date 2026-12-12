using CommonFury;
using CommonFury.Hashing;
using FiveFury;
using FiveFury.Textures;
using FiveFury.Ytd;

namespace HikariHopper.Textures;

/// <summary>GTA V's texture dictionaries: RSC7 resources, read and written by FiveFury for either edition.</summary>
public sealed class YtdFormat : TextureDictionaryFormat
{
    public static YtdFormat Instance { get; } = new();

    public override uint Magic => FiveFury.Resources.ResourceHeader.Magic;

    public override TextureSet Read(ReadOnlySpan<byte> data)
    {
        Ytd ytd = Ytd.Read(data);
        return TextureSet.Gta5(ytd.Textures, ytd.Target);
    }
}

/// <summary>A GTA V dictionary in the editor: its edition, whose layouts and limits differ.</summary>
public sealed record YtdSource(GameTarget Target) : TextureDictionarySource
{
    public static YtdSource Legacy { get; } = new(GameTarget.Legacy);

    public static YtdSource Enhanced { get; } = new(GameTarget.Enhanced);

    public static YtdSource Of(GameTarget target) => target == GameTarget.Enhanced ? Enhanced : Legacy;

    public override int MaximumDimension => Target == GameTarget.Enhanced ? 0xFFFF : 0x7FFF;

    public override ValidationReport Validate(IEnumerable<Texture> textures) => new Ytd(Dictionary(textures), Target).Validate();

    // The library's own checks on a dictionary, which its export makes.
    public override ValidationReport ValidateExtract(IEnumerable<Texture> textures) => Dictionary(textures).Validate();

    /// <summary>
    /// FiveFury writes empty dictionaries natively for both editions, and places every allocation within one page. The
    /// written bytes must read back strictly, validate and reproduce the textures.
    /// </summary>
    public override byte[] Write(TextureSet dictionary)
    {
        Ytd model = new(dictionary.ToDictionary(), Target);
        if (dictionary.Textures.IsEmpty)
            return model.Write(allowEmpty: true);
        byte[] result = model.Write();
        Ytd reread = Ytd.Read(result);
        reread.Validate().ThrowIfInvalid();
        if (reread.Target != Target || reread.Textures.Count != dictionary.Textures.Length)
            throw new InvalidDataException("YTD round-trip changed the target or texture count");
        Texture[] ordered = [.. dictionary.Textures.OrderBy(texture => Jenkins.Hash(texture.Name ?? ""))];
        for (int index = 0; index < ordered.Length; index++)
            if (!TextureComparison.SameContent(ordered[index], reread.Textures[index]))
                throw new InvalidDataException($"YTD round-trip changed texture data: {ordered[index].Name}");
        return result;
    }

    private static TextureDictionary Dictionary(IEnumerable<Texture> textures)
    {
        var dictionary = new TextureDictionary();
        dictionary.Textures.AddRange(textures);
        return dictionary;
    }
}

/// <summary>What a GTA V dictionary is in the editor, as one game's.</summary>
public static class Gta5TextureSet
{
    extension(TextureSet set)
    {
        /// <summary>A GTA V dictionary of <paramref name="textures"/>, for <paramref name="target"/>'s edition.</summary>
        public static TextureSet Gta5(IEnumerable<Texture> textures, GameTarget target) => new(textures, YtdSource.Of(target));

        /// <summary>Its edition.</summary>
        /// <exception cref="InvalidOperationException">Another game's dictionary.</exception>
        public GameTarget Target => set.Source is YtdSource ytd ? ytd.Target
            : throw new InvalidOperationException("Only GTA V's dictionaries have an edition");

        /// <summary>It as FiveFury's YTD.</summary>
        public Ytd ToYtd() => new(set.ToDictionary(), set.Target);
    }
}
