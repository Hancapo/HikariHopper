using HikariHopper.Textures;

namespace HikariHopper.Rendering;

internal sealed partial class ViewportRenderer
{
    // Each game's part of its lighting (GameLighting.cs), made with it by the game's module.
    private GameLighting[] gameLighting = [];

    // The layer of the light textures a local light's projected texture is in, from the game whose lights have them.
    private Func<DictionaryTexture, int>? textureLayer;

    /// <summary>The game's part of its lighting that's a <typeparamref name="T"/>.</summary>
    internal T Lighting<T>() where T : GameLighting => gameLighting.OfType<T>().First();
}
