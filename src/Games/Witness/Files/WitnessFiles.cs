using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using CommonFury.Textures;
using HikariHopper.Core;
using HikariHopper.Textures;
using Witfury.Archives;
using Witfury.Assets;
using Witfury.Textures;

namespace HikariHopper.Games.Witness;

/// <summary>
/// An installation's assets by name, shared by its models and its world while its archive stays the same: The Witness
/// keeps every name once, whichever package holds it. Its textures are kept a while, as many meshes bind the same ones.
/// </summary>
internal sealed class WitnessFiles
{
    private const long TextureBudget = 192L * 1024 * 1024;

    private static readonly ConcurrentDictionary<string, WitnessFiles> Opened = new(StringComparer.OrdinalIgnoreCase);

    private readonly Lazy<GameAssets> assets;
    private readonly RecentReads<string, DictionaryTexture?> textures = new(TextureBudget, StringComparer.OrdinalIgnoreCase);

    private WitnessFiles(string archive, string fingerprint)
    {
        Fingerprint = fingerprint;
        assets = new(() => GameAssets.Open(archive));
    }

    internal string Fingerprint { get; }

    /// <summary>The assets of the installation at <paramref name="root"/>; the same ones while its archive isn't written.</summary>
    public static WitnessFiles ForGame(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string archive = Path.Combine(root, GameAssets.ArchiveName);
        string fingerprint = GameWorld.Fingerprint(root, WitnessGame.Id, File.Exists(archive) ? [archive] : []);
        return Opened.AddOrUpdate(root, _ => new WitnessFiles(archive, fingerprint),
            (_, current) => current.Fingerprint == fingerprint ? current : new WitnessFiles(archive, fingerprint));
    }

    public IReadOnlyCollection<string> Names => assets.Value.Names;

    public bool Contains(string name) => assets.Value.Contains(name);

    public byte[]? Read(string name) => assets.Value.Read(name);

    /// <summary>Where a file is among the game's, as the explorer has it; null when it has none of that name.</summary>
    public WorldFile? Locate(string name) => assets.Value.Find(name) is (var package, { } entry)
        ? new WorldFile(package is null ? $"{GameAssets.ArchiveName}/{entry.Name}" : $"{GameAssets.ArchiveName}/{package}/{entry.Name}", entry.Size)
        : null;

    /// <summary>A texture by its name without extension; null when it isn't there or can't be read.</summary>
    public DictionaryTexture? Texture(string name) => textures.Get(name, () => Load(name) is { } loaded ? (loaded, loaded.Data.Length) : (null, 0));

    private DictionaryTexture? Load(string name)
    {
        try
        {
            if (Read(name + ".texture") is not { } data)
                return null;
            TextureAsset read = TextureAsset.Read(data);
            Averages.Add(read.Surface, new StrongBox<Vector3>(new(read.Average.X, read.Average.Y, read.Average.Z)));
            return new DictionaryTexture(name, read.Surface);
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    // The mean colour the game keeps with each texture, by its pixels.
    private static readonly ConditionalWeakTable<TextureSurface, StrongBox<Vector3>> Averages = new();

    /// <summary>The mean colour stored with a texture read here; white for another.</summary>
    public static Vector3 AverageOf(DictionaryTexture texture) => Averages.TryGetValue(texture.Surface, out StrongBox<Vector3>? mean) ? mean.Value : Vector3.One;

    /// <summary>A settings file ("sky.variables"), as the game ships it; empty when it isn't there.</summary>
    public VariablesFile Variables(string name) => VariablesFile.Read(Read(name + ".raw") ?? []);
}
