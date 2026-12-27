using System.Numerics;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Drawables;
using FiveFury.Textures;
using FiveFury.Ybn;
using FiveFury.Ydd;
using FiveFury.Ydr;
using FiveFury.Yft;
using FiveFury.Ynv;
using FiveFury.Ytd;
using HikariHopper.Textures;
using HikariHopper.Rendering;
using HikariHopper.Games.Gta5.Textures;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// GTA V's models: RSC7 resources, read by FiveFury for either edition. A drawable (.ydr), a drawable dictionary (.ydd,
/// its drawables together) or a fragment (.yft: its main drawable, a vehicle's body and parts, and its wheels) is shown
/// with its materials, its textures from its own dictionary first; a collision (.ybn) or a navmesh (.ynv) at its map
/// coordinates. Textures edited from a model go back into it: a .ydr's in its file, which the texture editor opens.
/// </summary>
internal sealed class GtaModelFormat : RageModelFormat
{
    public static GtaModelFormat Instance { get; } = new();

    private GtaModelFormat()
    {
    }

    public override uint Magic => FiveFury.Resources.ResourceHeader.Magic;

    public override bool TakesTexturesBack => true;

    public override bool EditsTexturesInFile(string name) => name.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase);

    public override ModelContent Read(string name, ReadOnlySpan<byte> data, ModelReadInputs inputs)
    {
        string extension = Path.GetExtension(name).ToLowerInvariant();
        Yft? fragment = extension == ".yft" ? Yft.Read(data) : null;
        Ydr? drawable = extension == ".ydr" ? Ydr.Read(data) : null;
        Ydd? drawables = extension == ".ydd" ? Ydd.Read(data) : null;
        IReadOnlyList<SceneModel>? models = extension switch
        {
            ".ydr" => [new SceneModel(Path.GetFileNameWithoutExtension(name), drawable!.Drawable, Matrix4x4.Identity)],
            ".ydd" => [.. drawables!.Drawables.Select(entry => new SceneModel(EntryName(entry.Name.Value, entry.Drawable.Name), entry.Drawable, Matrix4x4.Identity))],
            ".yft" => FragmentModels.Of(fragment!, Path.GetFileNameWithoutExtension(name)),
            _ => null,
        };
        if (models is not null)
        {
            // The file written again from what was read, in its own edition: what a save of its shader values writes.
            Func<byte[]> writer = drawable is not null ? () => drawable.Write() : drawables is not null ? () => drawables.Write() : () => fragment!.Write();
            DrawableScene scene = GtaScene.Build(models, inputs.Lookup(),
                fragment?.PhysicsLods.FirstOrDefault(lod => lod is not null), fragment?.Lights,
                target: drawable?.Target ?? drawables?.Target ?? fragment!.Target);
            Drawable[] own = [.. models.Select(model => model.Drawable)];
            var first = new Dictionary<TextureReference, string>(ReferenceEqualityComparer.Instance);
            scene.Saving = new SceneSaving(writer, (textures, renamed) => PutEmbedded(own, textures, renamed, first),
                // Written as they are, the names they have now are what later renames go from.
                () =>
                {
                    foreach (TextureReference reference in first.Keys.ToList())
                        first[reference] = reference.Name ?? first[reference];
                });
            return new ModelContent(scene.Box, new ViewportMesh(scene.Origin), scene);
        }
        if (name.EndsWith(".ybn", StringComparison.OrdinalIgnoreCase))
        {
            Ybn ybn = Ybn.Read(data);
            return new ModelContent(ybn.Bound.Box, CollisionMesh.Build(ybn));
        }
        if (name.EndsWith(".ynv", StringComparison.OrdinalIgnoreCase))
        {
            // Navmesh vertices are decoded to world coordinates.
            Ynv navmesh = Ynv.Read(data);
            List<Vector3> vertices = navmesh.Vertices;
            if (vertices.Count == 0)
                return new ModelContent(Aabb3.Empty, new ViewportMesh(Vector3.Zero));
            Vector3 minimum = vertices[0], maximum = vertices[0];
            foreach (Vector3 vertex in vertices)
            {
                minimum = Vector3.Min(minimum, vertex);
                maximum = Vector3.Max(maximum, vertex);
            }
            var box = new Aabb3(minimum, maximum);
            return new ModelContent(box, NavmeshMesh.Build(navmesh, box.Center));
        }
        throw new InvalidDataException($"{name} isn't a collision, navmesh, drawable or fragment file.");
    }

    public override IReadOnlyList<DictionaryTexture> EmbeddedTextures(string name, ReadOnlySpan<byte> data) => Embedded(name, data).Textures;

    public override byte[] EmbeddedDictionary(string name, ReadOnlySpan<byte> data, IReadOnlyList<DictionaryTexture>? given)
    {
        (IReadOnlyList<DictionaryTexture> textures, GameTarget target) = Embedded(name, data);
        return new Ytd(YtdSource.Dictionary(given ?? textures), target).Write();
    }

    public override byte[] PutTextures(string name, byte[] data, IReadOnlyList<DictionaryTexture> textures,
        IReadOnlyDictionary<string, string>? renamed)
    {
        Ydr ydr = Ydr.Read(data);
        PutEmbedded([ydr.Drawable], textures, renamed);
        return ydr.Write();
    }

    // A model's own textures, each name once, and its edition.
    private static (IReadOnlyList<DictionaryTexture> Textures, GameTarget Target) Embedded(string name, ReadOnlySpan<byte> data)
    {
        IEnumerable<Drawable> drawables;
        GameTarget target;
        switch (Path.GetExtension(name).ToLowerInvariant())
        {
            case ".ydr":
                Ydr ydr = Ydr.Read(data);
                (drawables, target) = ([ydr.Drawable], ydr.Target);
                break;
            case ".ydd":
                Ydd ydd = Ydd.Read(data);
                (drawables, target) = ([.. ydd.Drawables.Select(entry => entry.Drawable)], ydd.Target);
                break;
            case ".yft":
                Yft yft = Yft.Read(data);
                (drawables, target) = ([.. FragmentModels.Of(yft, name).Select(model => model.Drawable)], yft.Target);
                break;
            default:
                throw new InvalidDataException($"{name} isn't a drawable.");
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var textures = new List<DictionaryTexture>();
        foreach (TextureDictionary dictionary in drawables.Select(d => d.TextureDictionary).OfType<TextureDictionary>().Distinct())
            foreach (DictionaryTexture texture in Gta5Textures.Of(dictionary))
                if (texture.Name.Length > 0 && seen.Add(texture.Name))
                    textures.Add(texture);
        return (textures, target);
    }

    /// <summary>
    /// Puts <paramref name="textures"/> into the drawables' own dictionaries, as <see cref="EmbeddedTextures"/> lists
    /// them (each name once): one of a name a dictionary holds takes its place, one no longer among them is taken out,
    /// and a new one goes into the first dictionary, made for the first drawable when none has one. The materials that
    /// referred to the dictionaries' textures refer to the ones put in, by name, or by the name it was given
    /// (<paramref name="renamed"/>, by the name it had).
    /// </summary>
    internal static void PutEmbedded(IReadOnlyList<Drawable> drawables, IReadOnlyList<DictionaryTexture> textures,
        IReadOnlyDictionary<string, string>? renamed = null, Dictionary<TextureReference, string>? first = null)
    {
        // Each reference to an embedded texture by the name it had when read (kept from the first time across calls):
        // what the renames go from, so putting the same textures in again changes nothing more.
        first ??= new Dictionary<TextureReference, string>(ReferenceEqualityComparer.Instance);
        // As FiveFury holds them: each the very texture it was read as when unchanged.
        var named = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryTexture texture in textures)
            if (texture.Name.Length > 0)
                named[texture.Name] = YtdSource.ToTexture(texture);
        List<TextureDictionary> dictionaries = [.. drawables.Select(drawable => drawable.TextureDictionary).OfType<TextureDictionary>()
            .Distinct(ReferenceEqualityComparer.Instance).Cast<TextureDictionary>()];
        var own = new HashSet<string>(dictionaries.SelectMany(dictionary => dictionary.Textures).Select(texture => texture.Name).OfType<string>(),
            StringComparer.OrdinalIgnoreCase);
        foreach (DrawableMaterial material in drawables.SelectMany(drawable => drawable.Materials).Distinct(ReferenceEqualityComparer.Instance).Cast<DrawableMaterial>())
            foreach (MaterialParameterValue value in material.GetParameters())
            {
                if (value.Texture is not { } reference)
                    continue;
                if (!first.TryGetValue(reference, out string? was))
                {
                    if (reference.Name is not { } name || reference.EmbeddedTexture is null && !own.Contains(name))
                        continue;
                    first[reference] = was = name;
                }
                // Embedded again once its texture is back; one taken out, referred to by its name, as the texture
                // editor writes it (YdrTextureDocument).
                string now = renamed?.GetValueOrDefault(was, was) ?? was;
                if (named.TryGetValue(now, out Texture? put))
                    reference.Bind(put);
                else
                    reference.ReferTo(now);
            }
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TextureDictionary dictionary in dictionaries)
            for (int i = dictionary.Textures.Count - 1; i >= 0; i--)
            {
                if (dictionary.Textures[i].Name is { } name && named.TryGetValue(name, out Texture? edited))
                {
                    dictionary.Textures[i] = edited;
                    placed.Add(name);
                }
                else
                    dictionary.Textures.RemoveAt(i);
            }
        Texture[] added = [.. named.Where(pair => !placed.Contains(pair.Key)).Select(pair => pair.Value)];
        if (added.Length == 0)
            return;
        if (dictionaries.Count == 0)
        {
            if (drawables.Count == 0)
                return;
            drawables[0].TextureDictionary = new TextureDictionary();
            dictionaries.Add(drawables[0].TextureDictionary!);
        }
        dictionaries[0].Textures.AddRange(added);
    }

    /// <summary>A drawable's name as shown: without the .#dr its resource name ends in.</summary>
    internal static string DrawableName(string name) =>
        name.EndsWith(".#dr", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    /// <summary>
    /// A drawable dictionary's drawable's name: its own, unless that is only the dictionary's (a ped's are all
    /// a_m_y_hipster_01.#dd); then its entry's hash read back as a ped component's name (head_000_r, p_head_002) when it
    /// is one, else the hash.
    /// </summary>
    internal static string EntryName(uint hash, string? own)
    {
        if (own is { Length: > 0 } && !own.EndsWith(".#dd", StringComparison.OrdinalIgnoreCase))
            return DrawableName(own);
        return PedComponentNames.Value.TryGetValue(hash, out string? name) ? name : $"0x{hash:X8}";
    }

    // The names a ped's drawables go by, by their hash: each component and prop, numbered 000 to 199, as the game names them.
    private static readonly Lazy<Dictionary<uint, string>> PedComponentNames = new(() =>
    {
        var names = new Dictionary<uint, string>();
        void Add(string name) => names.TryAdd(new CommonFury.Hashing.Hash32(name).Value, name);
        string[] components = ["head", "berd", "hair", "uppr", "lowr", "hand", "feet", "teef", "accs", "task", "decl", "jbib"];
        string[] props = ["head", "eyes", "ears", "mouth", "lhand", "rhand", "lwrist", "rwrist", "hip", "lfoot", "rfoot"];
        for (int i = 0; i < 200; i++)
        {
            string number = i.ToString("000", System.Globalization.CultureInfo.InvariantCulture);
            foreach (string component in components)
            {
                Add($"{component}_{number}_u");
                Add($"{component}_{number}_r");
            }
            foreach (string prop in props)
                Add($"p_{prop}_{number}");
        }
        return names;
    });
}
