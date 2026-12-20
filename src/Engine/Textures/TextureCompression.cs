using CommonFury.Textures;

namespace HikariHopper.Textures;

/// <summary>Conservative format optimization for conventional DXT textures only (port of <c>texture_compression.py</c>).</summary>
public static class TextureCompression
{
    /// <summary>Re-encodes a DXT1/3/5 texture as DXT1 when every stored mip is opaque, otherwise as DXT5. Each stored
    /// level is re-encoded independently at maximum quality; nothing is regenerated or resized. Returns the source when
    /// it is not DXT or already has the target format.</summary>
    public static DictionaryTexture Optimize(DictionaryTexture texture)
    {
        if (!TextureFormatNames.IsDxt(texture.Format))
            return texture;
        TextureFormat target = HasTransparency(texture) ? TextureFormat.BC3Unorm : TextureFormat.BC1Unorm;
        if (TextureFormats.IsSrgb(texture.Format))
            target = TextureFormats.Srgb(target);
        if (texture.Format == target)
            return texture;
        return texture.With(TextureProcessing.ConvertFormat(texture.Surface, target, quality: 1, Bc1AlphaMode.Opaque));
    }

    // A lower authored mip may contain alpha even when the base level is opaque.
    internal static bool HasTransparency(DictionaryTexture texture)
    {
        for (int mip = 0; mip < texture.MipCount; mip++)
            if (texture.Decode(mip).HasTransparency)
                return true;
        return false;
    }
}
