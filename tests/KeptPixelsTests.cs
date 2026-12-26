using CommonFury.Textures;
using HikariHopper.Textures;

namespace HikariHopper.Tests;

/// <summary>The pixels of the textures a world keeps, where a collection doesn't copy them.</summary>
public sealed class KeptPixelsTests
{
    [Fact]
    public void A_kept_texture_is_the_same_one_with_pixels_of_its_own_that_a_collection_leaves_alone()
    {
        byte[] pixels = new byte[256 * 256 * 4];
        new Random(1).NextBytes(pixels);
        var read = new DictionaryTexture("sign", new TextureSurface(256, 256, TextureFormat.R8G8B8A8Unorm, 1, pixels));
        DictionaryTexture kept = KeptPixels.Of(read);
        Assert.True(kept.SameContent(read));
        // Nothing holds on to the texture it was read as.
        Assert.Same(kept, kept.Original);
        Assert.False(kept.Data.Overlaps(read.Data));
        // The pinned heap's arrays count as the oldest from the start: no young collection looks at them.
        Assert.Equal(GC.MaxGeneration, GC.GetGeneration(KeptPixels.Of(pixels)));
    }
}
