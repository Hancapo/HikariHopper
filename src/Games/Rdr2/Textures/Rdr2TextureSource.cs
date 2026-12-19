using CommonFury;
using CommonFury.Hashing;
using System.Runtime.CompilerServices;
using RedYtd = RedFury.Ytd.Ytd;
using RedFormat = RedFury.Textures.TextureFormat;
using RedTexture = RedFury.Textures.Texture;
using TextureImage = RedFury.Textures.TextureImage;
using HikariHopper.Textures;
using HikariHopper.Games.Rdr2.Rendering;

namespace HikariHopper.Games.Rdr2.Textures;

/// <summary>
/// A Red Dead Redemption 2 texture dictionary in the editor, read and written through RedFury. A texture read from one
/// of the game's files is written back with what RedFury read with it (its usage and tile mode); one the editor made gets
/// RedFury's defaults, which every retail texture uses.
/// </summary>
public sealed record Rdr2TextureSource : TextureDictionarySource
{
    public override TextureDictionaryFormat Format => Rdr2TextureFormat.Instance;

    // The RedFury texture each texture of the editor's was read as; edits find theirs through DictionaryTexture.Original.
    private static readonly ConditionalWeakTable<DictionaryTexture, RedTexture> Stored = [];

    public static Rdr2TextureSource Instance { get; } = new();

    private Rdr2TextureSource()
    {
    }

    // As the editor has always allowed it: no more than GTA V's Legacy edition takes.
    public override int MaximumDimension => 0x7FFF;

    /// <summary>The first four bytes of a standalone RSC8 resource, as RDR2's dictionaries are.</summary>
    public static bool IsRdr2(ReadOnlySpan<byte> data) => data.Length >= 4 && data[..4].SequenceEqual("RSC8"u8);

    /// <summary>
    /// Reads a standalone RDR2 dictionary; its textures in their stored order. A volume or array texture, which the
    /// editor's model doesn't hold, is refused rather than shown wrong.
    /// </summary>
    public static TextureSet Read(ReadOnlySpan<byte> data)
    {
        var textures = new List<DictionaryTexture>();
        foreach (RedTexture texture in RedYtd.Read(data).Textures)
        {
            if (texture.Depth != 1)
                throw new NotSupportedException($"{texture.Name} is a volume or array texture, which the editor doesn't open yet");
            var read = new DictionaryTexture(texture.Name, texture.ToSurface());
            Stored.AddOrUpdate(read, texture);
            textures.Add(read);
        }
        return new TextureSet(textures, Instance);
    }

    /// <summary>
    /// Writes <paramref name="dictionary"/> as a standalone RDR2 YTD, through RedFury: a texture as the game stored it,
    /// exactly as it was (every descriptor field and byte); one changed with its original's usage and tile mode; a new one
    /// with RedFury's defaults. A dictionary whose textures RedFury can't write back as they were (a CPU-side texture, a
    /// render target, the particle atlas) is refused, saying which, rather than changed. Nothing is returned that doesn't
    /// read back as the editor has it.
    /// </summary>
    public override byte[] Write(TextureSet dictionary)
    {
        var images = new List<TextureImage>();
        foreach (DictionaryTexture texture in dictionary.Textures)
        {
            if (Stored.TryGetValue(texture.Original, out RedTexture? original))
            {
                TextureImage kept;
                try
                {
                    kept = TextureImage.FromTexture(original);
                }
                catch (NotSupportedException exception)
                {
                    throw new NotSupportedException($"{original.Name} can't be saved back as the game stores it yet: {exception.Message}", exception);
                }
                if (ReferenceEquals(texture, texture.Original))
                {
                    images.Add(kept);
                    continue;
                }
                // A 2D surface, as every texture the editor opens is: its original's usage and tile mode kept.
                images.Add(new TextureImage(texture.Name, texture.Width, texture.Height, (RedFormat)(byte)(uint)texture.Format,
                    texture.MipCount, texture.Data) { Usage = kept.Usage, TileMode = kept.TileMode });
                continue;
            }
            images.Add(new TextureImage(texture.Name, texture.Width, texture.Height, (RedFormat)(byte)(uint)texture.Format,
                texture.MipCount, texture.Data));
        }
        byte[] result = RedYtd.Create(images).Write();
        // Read back: the same textures, as the editor has them.
        RedYtd reread = RedYtd.Read(result);
        if (reread.Textures.Count != dictionary.Textures.Length)
            throw new InvalidDataException("The written dictionary doesn't hold the same textures");
        foreach (DictionaryTexture texture in dictionary.Textures)
        {
            RedTexture? written = reread.Find(texture.Name);
            if (written is null || written.Width != texture.Width || written.Height != texture.Height || written.Mips.Count != texture.MipCount
                || (uint)written.Format != (uint)texture.Format || !written.Data.Span.SequenceEqual(texture.Data))
                throw new InvalidDataException($"The written dictionary changed {texture.Name}");
        }
        return result;
    }

    /// <summary>
    /// What RDR2 needs of a dictionary's textures: a name each, names whose lookup hashes don't repeat (RDR2 finds a
    /// texture by its hash), and formats RDR2 stores.
    /// </summary>
    public override ValidationReport Validate(IEnumerable<DictionaryTexture> textures)
    {
        var issues = new List<Diagnostic>();
        var hashes = new Dictionary<uint, string>();
        foreach (DictionaryTexture texture in textures)
        {
            string name = texture.Name;
            if (name.Length == 0)
            {
                issues.Add(Issue("A texture has no name"));
                continue;
            }
            if (!hashes.TryAdd(Jenkins.Hash(name), name))
                issues.Add(Issue($"{name} has the same lookup hash as {hashes[Jenkins.Hash(name)]}"));
            if (!Enum.IsDefined((RedFormat)(byte)(uint)texture.Format) || (uint)texture.Format > byte.MaxValue)
                issues.Add(Issue($"{name}'s format, {texture.Format}, isn't one RDR2 stores"));
        }
        return new ValidationReport(issues);
    }

    private static Diagnostic Issue(string message) => new("rdr2.texture", message);
}

/// <summary>Red Dead Redemption 2's texture dictionaries: RSC8 resources, read and written through RedFury.</summary>
public sealed class Rdr2TextureFormat : TextureDictionaryFormat
{
    public static Rdr2TextureFormat Instance { get; } = new();

    public override string Extension => ".ytd";

    public override uint Magic => RedFury.Resources.Rsc8Header.Magic;

    public override TextureSet Read(ReadOnlySpan<byte> data) => Rdr2TextureSource.Read(data);

    internal override IReadOnlyList<DictionaryTexture> ViewerTextures(byte[] data) => Rendering.Rdr2Textures.Dictionary(data);
}

/// <summary>What a Red Dead Redemption 2 dictionary is in the editor, as one game's.</summary>
public static class Rdr2TextureSet
{
    extension(TextureSet set)
    {
        /// <summary>Whether it's a Red Dead Redemption 2 dictionary.</summary>
        public bool IsRdr2 => set.Source is Rdr2TextureSource;
    }
}
