using System.Runtime.Versioning;

namespace HikariHopper.Core;

/// <summary>
/// A game HikariHopper supports, as the rest of the app reaches it: what it's called and its editions
/// (<see cref="Game"/>), what stops an installation of it opening, how its keys are loaded, its archive format, and its
/// mark. The app asks a game's module rather than checking which game it has, so each game's code stays in
/// src/Games/&lt;Game&gt;, and another game is one more module (src/GameModules.cs), not more checks.
/// </summary>
[SupportedOSPlatform("windows")]
public abstract class GameModule
{
    protected GameModule(SupportedGame game, string mark)
    {
        Game = game;
        Mark = mark;
        game.Module = this;
        foreach (GameEditionInfo edition in game.Editions)
            edition.Game = game;
    }

    /// <summary>The game: its id, names, editions and where its world starts.</summary>
    public SupportedGame Game { get; }

    /// <summary>
    /// Its mark, beside its name on the start page and on its tabs (Views/Controls/EditionMark): its numeral, as path
    /// data in a 16-unit square, drawn in each edition's <see cref="GameEditionInfo.MarkColour"/>.
    /// </summary>
    public string Mark { get; }

    /// <summary>
    /// Recognises an installation in an existing folder. Settings calls this while editing a path, so keep it
    /// inexpensive and leave detailed validation to <see cref="InstallationProblem"/>.
    /// </summary>
    public virtual bool IsInstallation(string root, GameEditionInfo edition) =>
        File.Exists(Path.Combine(root, edition.Executable));

    /// <summary>
    /// What stops HikariHopper opening the recognised installation of <paramref name="edition"/> at
    /// <paramref name="root"/>, as Settings says it; null when nothing does.
    /// </summary>
    public virtual string? InstallationProblem(string root, GameEditionInfo edition) => null;

    /// <summary>
    /// Loads the keys of the installation of <paramref name="edition"/> at <paramref name="root"/>, its full path.
    /// </summary>
    /// <exception cref="ArgumentException">An installation HikariHopper can't open, with what stops it.</exception>
    public abstract LoadedGame Load(string root, GameEditionInfo edition);

    /// <summary>Its archive format: how the explorer recognises one of its archives and opens it.</summary>
    public abstract ArchiveFormat Archives { get; }

    /// <summary>Shader and parameter names the module can supply without loading a game.</summary>
    internal virtual IEnumerable<string> ShaderIdentifiers => [];

    /// <summary>
    /// What the explorer calls a file of <paramref name="name"/> by the kinds of file the game has ("Drawable",
    /// "Map Data"…); null for a name it doesn't know, which the next game's module, then a general kind, names.
    /// </summary>
    internal virtual string? FileKind(string name) => null;

    // Standalone game images that the image viewer can decode into a texture with mip levels.
    internal virtual Func<byte[], CommonFury.Textures.TextureSurface>? ImageReader(string name) => null;

    internal static Func<byte[], CommonFury.Textures.TextureSurface>? ImageReaderFor(string name)
    {
        foreach (GameModule module in GameCatalog.Modules)
            if (module.ImageReader(name) is { } read)
                return read;
        return null;
    }

    /// <summary>How many bytes from the start of a file <see cref="ResourceHeader"/> is given: every game's resource header fits.</summary>
    internal const int ResourceHeaderBytes = 16;

    /// <summary>
    /// The format, version and unpacked size a resource of the game's records in its header, from the first
    /// <see cref="ResourceHeaderBytes"/> bytes of a file on disk; null when they aren't a resource header of the game's.
    /// </summary>
    /// <exception cref="InvalidDataException">The header is the game's, but broken.</exception>
    internal virtual (string Format, int Version, long TotalSize)? ResourceHeader(ReadOnlySpan<byte> start) => null;

    /// <summary>
    /// What it reads of an installation while its tab's loading screen still shows, so what opens afterwards has it from
    /// the first frame: on a worker thread, done when it returns. <paramref name="indexing"/> is called, on that thread,
    /// once its textures turn out to need indexing from the game's archives, which the loading screen then says.
    /// Nothing it can't read stops the game from opening.
    /// </summary>
    public virtual void ReadWhileLoading(LoadedGame game, Action indexing)
    {
    }

    /// <summary>
    /// What it reads of an installation once its tab is open, in the background: what wasn't read while it loaded (or
    /// all of it, for a game opened without the loading screen), and what the views take from the game.
    /// </summary>
    public virtual void ReadOnceOpen(LoadedGame game)
    {
    }

    /// <summary>
    /// Before a file is replaced, renamed or deleted: waits until the game's own readers of it (or of the archives in a
    /// folder) have let it go, as Windows doesn't replace, rename or delete an open file.
    /// </summary>
    public virtual void ReleaseArchive(string path)
    {
    }

    /// <summary>A file was written, replaced or renamed: what the game made from it is made again.</summary>
    public virtual void FileChanged(string path)
    {
    }

    /// <summary>
    /// What it gives the 3D viewer for <paramref name="modelName"/>, a model opened from <paramref name="game"/>: the
    /// dictionaries its textures are in, its collision materials, its sky. <paramref name="gamePath"/> is the model's
    /// path from the game folder, RPFs as folders; null for one outside it (in a folder opened with the game, say).
    /// </summary>
    internal virtual ModelGameInputs ModelInputs(LoadedGame game, string modelName, string? gamePath) => ModelGameInputs.None;

    /// <summary>Whether a file of <paramref name="name"/> is a dictionary of the game's animation clips, which <see cref="ReadAnimations"/> reads.</summary>
    internal virtual bool IsAnimation(string name) => false;

    /// <summary>
    /// What a dictionary of animation clips animates, read off the UI thread. <paramref name="game"/> is the game it was
    /// opened from, null outside one, and <paramref name="beside"/> the models in its folder, by file name.
    /// </summary>
    /// <exception cref="InvalidDataException">It can't be read.</exception>
    internal virtual Task<Rendering.Animation.AnimationContents> ReadAnimations(LoadedGame? game, byte[] data, IReadOnlyList<string> beside) =>
        throw new NotSupportedException("This game has no animations HikariHopper reads.");

    /// <summary>
    /// Creates an empty texture dictionary for an installation. Null disables creation.
    /// </summary>
    public virtual Func<LoadedGame, byte[]>? NewTextureDictionary => null;

    /// <summary>Its texture dictionaries: how the editor recognises one of them, and reads it; null for none it reads.</summary>
    public virtual Textures.TextureDictionaryFormat? TextureDictionaries => null;

    /// <summary>Its models: how the 3D viewer recognises one of them, reads it, and has its textures edited; null for none it reads.</summary>
    internal virtual Rendering.ModelFormat? Models => null;

    /// <summary>
    /// Its part of <paramref name="renderer"/>'s lighting, made with it (Rendering/Lighting/GameLighting.cs): its
    /// entries in the light group and its values in the light buffer; null for none.
    /// </summary>
    internal virtual Rendering.GameLighting? CreateLighting(Rendering.ViewportRenderer renderer) => null;

    /// <summary>
    /// The kinds of surface its world is drawn with, made with each renderer, in the order they're asked which one a
    /// material is (Rendering/World/MaterialFamily.cs); none for a game without a world.
    /// </summary>
    internal virtual IEnumerable<Rendering.MaterialFamily> CreateMaterialFamilies(Rendering.ViewportRenderer renderer) => [];

    /// <summary>
    /// Builds the index of its world from the archives of the installation at <paramref name="root"/>, at
    /// <paramref name="level"/> where its world has DLC levels, saying how far it has got; null when
    /// <paramref name="keys"/> aren't its game's, or it has no world.
    /// </summary>
    internal virtual WorldIndex? BuildWorld(string root, ArchiveKeys keys, WorldDlcLevel level, Action<WorldProgress> report,
        CancellationToken cancellation) => null;

    /// <summary>
    /// How the maps of its world are read and written, for its <paramref name="edition"/>; null for a game whose maps
    /// HikariHopper doesn't write.
    /// </summary>
    internal virtual MapFormat? MapFormat(GameEditionInfo edition) => null;

    /// <summary>
    /// As its world is shown, or the app warms up: what its world draws besides its families' surfaces, started
    /// compiling in the background (ViewportRenderer.PrepareWorld).
    /// </summary>
    internal virtual void PrepareWorld(Rendering.ViewportRenderer renderer)
    {
    }
}

