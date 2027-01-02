using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Textures;

namespace HikariHopper.ViewModels;

/// <summary>
/// Finds the texture dictionary a model takes a texture from, as its viewer does (<see cref="TextureLookup"/>): its own
/// high-definition ones, those named for it, the game's for it, those the game's directory says hold one of the name, and
/// those beside it. Read again for it, as the viewer keeps the textures and not where they were.
/// </summary>
internal static class TextureFinder
{
    /// <summary>
    /// The full path of the dictionary with a texture of this name, RPFs as folders; null when none has it. Off the UI
    /// thread, which reads of an open archive wait for.
    /// </summary>
    /// <param name="game">The game's dictionaries for the model (<see cref="ModelFile.GameDictionaries"/>).</param>
    /// <param name="project">The texture dictionaries of the project open, looked in last.</param>
    public static string? Find(ModelFile model, IReadOnlyList<NearbyDictionary> game, string texture, IReadOnlyList<string> project)
    {
        if (In(game.Where(dictionary => dictionary.OwnHighDefinition)) is { } high)
            return high;
        for (int i = 0; i < model.Dictionaries.Count && i < model.DictionaryPaths.Count; i++)
        {
            byte[] data = model.Dictionaries[i];
            if (Has(() => TextureDictionaryFormat.ViewerTexturesOf(data)))
                return model.DictionaryPaths[i];
        }
        return In(game.Where(dictionary => !dictionary.OwnHighDefinition))
            ?? (model.GameHolding?.Invoke(texture) is { } holding ? In(holding) : null)
            ?? In(model.Nearby)
            ?? project.FirstOrDefault(file => Has(() => TextureDictionaryFormat.ViewerTexturesOf(File.ReadAllBytes(file))));

        string? In(IEnumerable<NearbyDictionary> dictionaries)
        {
            long read = 0;
            foreach (NearbyDictionary dictionary in dictionaries)
            {
                if ((read += dictionary.Size) > TextureLookup.SearchLimit)
                    break;
                if (Has(() => dictionary.Key is { } key ? ParsedDictionaries.Get(key, () => TextureDictionaryFormat.ViewerTexturesOf(dictionary.Read()))
                    : TextureDictionaryFormat.ViewerTexturesOf(dictionary.Read())) && dictionary.Where?.Invoke() is { } path)
                    return path;
            }
            return null;
        }

        // One that can't be read has none.
        bool Has(Func<IReadOnlyList<DictionaryTexture>> read)
        {
            try
            {
                return read().Any(own => string.Equals(own.Name, texture, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception error) when (OperationErrors.IsExpected(error) || error is EndOfStreamException or ArgumentException or NotSupportedException or OverflowException)
            {
                return false;
            }
        }
    }
}
