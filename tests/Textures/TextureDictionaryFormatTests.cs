using HikariHopper.Textures;
using RedFury.Textures;
using RedYtd = RedFury.Ytd.Ytd;

namespace HikariHopper.Tests.Textures;

/// <summary>Each game's texture dictionaries, recognised by how they start and read by that game's format.</summary>
public sealed class TextureDictionaryFormatTests
{
    [Fact]
    public void A_dictionary_is_read_by_the_game_whose_dictionaries_start_as_it_does()
    {
        byte[] gta = TextureSet.Gta5(Array.Empty<DictionaryTexture>(), FiveFury.GameTarget.Enhanced).ToYtd().Write(allowEmpty: true);
        byte[] rdr2 = RedYtd.Create([new TextureImage("rock_d", 4, 4, TextureFormat.Bc1Unorm, 1, new byte[8])]).Write();
        Assert.Same(YtdFormat.Instance, TextureDictionaryFormat.Of(gta));
        Assert.Same(Rdr2TextureFormat.Instance, TextureDictionaryFormat.Of(rdr2));

        // Each read keeps its game's dictionary, which writes it back and sets its limits.
        TextureSet enhanced = YtdSaving.Read(gta);
        Assert.Equal(YtdSource.Enhanced, enhanced.Source);
        Assert.Equal(0xFFFF, enhanced.Source.MaximumDimension);
        Assert.Equal(0x7FFF, YtdSource.Legacy.MaximumDimension);
        TextureSet red = YtdSaving.Read(rdr2);
        Assert.IsType<Rdr2TextureSource>(red.Source);
        Assert.Equal(0x7FFF, red.Source.MaximumDimension);
        Assert.Equal(["rock_d"], RedYtd.Read(YtdSaving.Serialize(red)).Textures.Select(texture => texture.Name));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x52, 0x50, 0x46, 0x37, 0, 0, 0, 0 })]
    public void Data_no_games_dictionaries_start_as_is_none_of_theirs(byte[] data)
    {
        var refused = Assert.Throws<InvalidDataException>(() => YtdSaving.Read(data));
        Assert.Equal("This isn't a texture dictionary of a game HikariHopper reads", refused.Message);
    }
}
