using CommonFury.Textures;

namespace HikariHopper.Textures;

/// <summary>
/// The pixels of a texture a world keeps for the assets it reads next, where the garbage collector leaves them. In the
/// ordinary heap each collection copied those kept since the last one, up to 250 MB at a time while flying, with every
/// thread stopped: most of what the collection's pause was, and a frame or two missed at each.
/// </summary>
internal static class KeptPixels
{
    // Smaller ones take next to nothing to copy.
    private const int Least = 32 * 1024;

    /// <summary>A copy of a texture's encoded pixels, to keep.</summary>
    public static byte[] Of(ReadOnlySpan<byte> pixels)
    {
        byte[] kept = GC.AllocateUninitializedArray<byte>(pixels.Length, pinned: pixels.Length >= Least);
        pixels.CopyTo(kept);
        return kept;
    }

    /// <summary>A texture with its pixels copied to be kept, and nothing of the one it was read as.</summary>
    public static DictionaryTexture Of(DictionaryTexture texture) => new(texture.Name,
        new TextureSurface(texture.Width, texture.Height, texture.Format, texture.MipCount, Of(texture.Data), texture.Shape));
}
