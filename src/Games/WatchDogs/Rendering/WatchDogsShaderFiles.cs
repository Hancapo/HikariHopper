using System.Collections.Concurrent;
using System.Xml;
using System.Xml.Linq;
using CommonFury.Textures;
using DogsFury.Materials;
using DogsFury.Textures;
using Texture = HikariHopper.Textures.DictionaryTexture;

using HikariHopper.Core;
using HikariHopper.Rendering;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// What a Watch Dogs scene reads from the game's shaders archive, each once: the material descriptors
/// (engine\shaders\materialdescriptors\&lt;type&gt;.xml) and the texture profiles (engine\shaders\textureprofiles.xml),
/// whose colour space says whether a texture is read as sRGB; and the textures themselves, each loaded once, for every
/// asset of a world that binds it.
/// </summary>
internal sealed class WatchDogsShaderFiles(Func<string, byte[]?>? files, WatchDogsShaderFiles? shared = null)
{
    // How much of the textures read lately a world keeps for its next assets. Most bind the same few atlases: a
    // street's 2,400 assets bind 14.8 GB of textures, 0.3 GB of them different, and this finds all but 2% of the rest.
    private const long TextureBudget = 128L * 1024 * 1024;

    // What a world's assets share, whichever threads read them.
    private sealed class Metadata(Func<string, byte[]?>? read)
    {
        public readonly RecentReads<string, (Texture Texture, bool Srgb)?> Textures = new(TextureBudget, StringComparer.OrdinalIgnoreCase);
        public readonly ConcurrentDictionary<string, MaterialDescriptor?> Descriptors = new(StringComparer.OrdinalIgnoreCase);
        public readonly Lazy<WatchDogsEnvironment?> Environment = new(() => WatchDogsEnvironment.Read(read));
        public readonly Lazy<Dictionary<int, bool>> Profiles = new(() => SrgbProfiles(read));
    }

    private readonly Metadata metadata = shared?.metadata ?? new Metadata(files);

    public WatchDogsEnvironment? Environment => metadata.Environment.Value;
    /// <summary>The game's files, by path; null without a game.</summary>
    public Func<string, byte[]?>? Files => files;

    public WatchDogsShaderFiles ForAsset() => new(files, this);

    // The high file holds just the sharpest level. The ordinary XBT starts at the next level down.
    public Texture? WithHighMip(string path)
    {
        var low = Texture(path)?.Texture;
        var high = Texture(Path.ChangeExtension(path, null) + "_high.xbt")?.Texture;
        if (low is null || high is null)
            return low ?? high;
        if (high.MipCount != 1 || high.Width != low.Width * 2 || high.Height != low.Height * 2
            || high.Format != low.Format || high.Shape != TextureShape.TwoD || low.Shape != TextureShape.TwoD)
            return low;
        byte[] pixels = [.. high.Data, .. low.Data];
        return new Texture(high.Name, new TextureSurface(high.Width, high.Height, high.Format, low.MipCount + 1, pixels));
    }

    // The ones this asset binds.
    private readonly Dictionary<string, (Texture Texture, bool Srgb)?> textures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The textures loaded so far, by path.</summary>
    public IEnumerable<(string Path, Texture Texture)> Loaded =>
        textures.Where(entry => entry.Value is not null).Select(entry => (entry.Key, entry.Value!.Value.Texture));

    public MaterialDescriptor? Descriptor(string type)
    {
        if (metadata.Descriptors.TryGetValue(type, out MaterialDescriptor? known))
            return known;
        MaterialDescriptor? read = null;
        if (files?.Invoke($@"engine\shaders\materialdescriptors\{type.ToLowerInvariant()}.xml") is { } bytes)
        {
            try
            {
                read = MaterialDescriptor.Read(Text(bytes));
            }
            catch (InvalidDataException)
            {
            }
        }
        metadata.Descriptors[type] = read;
        return read;
    }

    /// <summary>A texture by path, and whether its profile reads it as sRGB; null when it isn't found or can't be read.</summary>
    public (Texture Texture, bool Srgb)? Texture(string path)
    {
        if (!textures.TryGetValue(path, out var texture))
            textures[path] = texture = metadata.Textures.Get(path, () => Load(path) is { } loaded ? (loaded, loaded.Texture.Data.Length) : (null, 0));
        return texture;
    }

    private (Texture Texture, bool Srgb)? Load(string path)
    {
        if (files?.Invoke(path) is { } bytes)
        {
            try
            {
                XbtFile xbt = XbtFile.Read(bytes);
                string name = Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
                // A profile not in the list: sRGB, as most of them are.
                return (HikariHopper.Textures.KeptPixels.Of(new Texture(name, DdsCodec.Read(xbt.Dds))), metadata.Profiles.Value.GetValueOrDefault(xbt.ProfileId, true));
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException)
            {
            }
        }
        return null;
    }

    // Each profile's id and whether its colour space is sRGB.
    private static Dictionary<int, bool> SrgbProfiles(Func<string, byte[]?>? files)
    {
        var srgbProfiles = new Dictionary<int, bool>();
        if (files?.Invoke(@"engine\shaders\textureprofiles.xml") is { } bytes)
        {
            try
            {
                foreach (XElement profile in XDocument.Parse(Text(bytes)).Descendants("profile"))
                    if (int.TryParse(profile.Attribute("id")?.Value, out int id)
                        && profile.Descendants("colorspace").FirstOrDefault()?.Attribute("type")?.Value is { } space)
                        srgbProfiles[id] = space.Equals("sRGB", StringComparison.OrdinalIgnoreCase);
            }
            catch (XmlException)
            {
            }
        }
        return srgbProfiles;
    }

    private static string Text(byte[] bytes) => new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true).ReadToEnd();
}
