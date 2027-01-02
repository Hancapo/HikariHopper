using HikariHopper.Textures;

namespace HikariHopper.Rendering;

/// <summary>
/// How a scene's file is written again as the 3D viewer changed it; a game gives one for the models it can write.
/// </summary>
/// <param name="Write">The file read, written again as it is now: with its materials' values as edited. Compressed as hard as the level says.</param>
/// <param name="PutTextures">
/// Puts a set of embedded textures into what was read, for <paramref name="Write"/> to write: the textures the texture
/// editor gave the 3D viewer. Its second argument is the textures renamed since the file was read, by the names they
/// had then. None for a file whose textures aren't its own to write.
/// </param>
/// <param name="SettleTextureNames">
/// Takes the names <paramref name="PutTextures"/> gave the textures as theirs from now on: once the file is written with
/// them, later renames go from them, not from the names they were read with.
/// </param>
internal sealed record SceneSaving(Func<System.IO.Compression.CompressionLevel, byte[]> Write,
    Action<IReadOnlyList<DictionaryTexture>, IReadOnlyDictionary<string, string>?>? PutTextures = null, Action? SettleTextureNames = null);
