using HikariHopper.Games.WatchDogs;
using System.Runtime.InteropServices;
using DogsFury.Hashing;
using DogsFury.Materials;
using Texture = HikariHopper.Textures.DictionaryTexture;
using HikariHopper.Rendering;
using GameFormat = CommonFury.Textures.TextureFormat;

namespace HikariHopper.Tests;

/// <summary>A Watch Dogs DriverGeneric material made ready for the ported shader, without the game.</summary>
public sealed class WatchDogsMaterialTests
{
    private const string Descriptor = """
        <materialdescriptor name="DriverGeneric">
            <parameter name="DiffuseTexture1" type="sampler2D" />
            <parameter name="DiffuseTiling1" type="float2" defaultvalue="1,1" />
            <parameter name="DiffuseUV1" type="int" />
            <parameter name="NormalTiling1" type="float2" defaultvalue="1,1" />
            <parameter name="NormalUV1" type="int" />
            <parameter name="GrungeOpacity" type="float" defaultvalue="1" op_x="1-x"/>
            <parameter name="SpecularPower" type="float4" defaultvalue="16,0,1,0" op_z="x/8192" op_w="y/8192" />
            <parameter name="ColorizeDiffuse1Mode" type="int" defaultvalue="1" />
            <parameter name="MaskRedChannelMode" type="int" defaultvalue="1" />
        </materialdescriptor>
        """;

    private static MaterialParameter Parameter(string name, MaterialValueKind kind, params float[] values) =>
        new(NameHash.Compute(name), kind, 0, [.. values.SelectMany(BitConverter.GetBytes)]);

    private static MaterialParameter Path(string name, string path) =>
        new(NameHash.Compute(name), MaterialValueKind.Texture, 0, System.Text.Encoding.ASCII.GetBytes(path));

    private static float[] Floats(WatchDogsMaterial material) => MemoryMarshal.Cast<byte, float>(material.Uniforms).ToArray();

    [Fact]
    public void The_assets_of_a_world_share_the_textures_they_read()
    {
        // An XBT is a header (its magic, version and length), then a DDS file.
        byte[] header = new byte[44];
        "TBX\0"u8.CopyTo(header);
        BitConverter.TryWriteBytes(header.AsSpan(4), 123);
        BitConverter.TryWriteBytes(header.AsSpan(8), header.Length);
        byte[] xbt = [.. header, .. CommonFury.Textures.DdsCodec.Write(new CommonFury.Textures.TextureSurface(4, 4, GameFormat.BC1Unorm, 1, new byte[8]))];
        var read = new List<string>();
        var world = new WatchDogsShaderFiles(path =>
        {
            if (!path.EndsWith(".xbt", StringComparison.OrdinalIgnoreCase))
                return null;
            read.Add(path);
            return xbt;
        });
        WatchDogsShaderFiles walls = world.ForAsset(), roofs = world.ForAsset();
        var atlas = walls.Texture(@"graphics\atlas.xbt");
        Assert.NotNull(atlas);
        Assert.Same(atlas.Value.Texture, roofs.Texture(@"graphics\ATLAS.xbt")!.Value.Texture);
        Assert.Equal([@"graphics\atlas.xbt"], read);
        // Each still knows which it binds itself.
        roofs.Texture(@"graphics\gravel.xbt");
        Assert.Equal([@"graphics\atlas.xbt"], walls.Loaded.Select(texture => texture.Path));
        Assert.Equal(2, roofs.Loaded.Count());
    }

    [Fact]
    public void Window_lights_and_additive_signs_are_kept_in_the_world()
    {
        foreach (string type in new[] { "WindowLight", "NeonSign", "Unlit" })
        {
            var file = new MaterialFile("light", type) { Blending = MaterialBlending.Additive };
            var material = WatchDogsMaterial.From(file, null, _ => null)!;
            var surface = WatchDogsSurface.Shaded(material);
            Assert.True(surface.DrawnInWorld);
            Assert.True(material.Additive);
            Assert.Equal(AlphaMode.Blend, surface.AlphaMode);
            Assert.Equal(1, Floats(material)[127]);
        }
        Assert.False(WatchDogsSurface.PlainSurface("unsupported", added: true).DrawnInWorld);
    }

    [Fact]
    public void A_lamps_glow_is_added_and_keeps_its_switched_off_colour()
    {
        var file = new MaterialFile("Globe_Unlit_Additive", "Unlit") { Flags = MaterialFlags.Unlit, Blending = MaterialBlending.Additive };
        file.Parameters.Add(new MaterialParameter(NameHash.Compute("IsAffectedByTimeOfDay"), MaterialValueKind.Bool, 0, [1]));
        file.Parameters.Add(Parameter("LightOffColor", MaterialValueKind.Float3, .1f, .2f, .3f));
        // As a file has it, read back from its bytes.
        var material = WatchDogsMaterial.From(MaterialFile.Read(file.Write()), null, _ => null)!;
        float[] f = Floats(material);
        Assert.True(material.Blended && material.Additive);
        Assert.False(material.DoubleSided || material.AlphaTest);
        Assert.Equal(1, f[4 * 4 + 2]);
        Assert.Equal(1, f[6 * 4]);
        Assert.Equal([.1f, .2f, .3f], f[(8 * 4)..(8 * 4 + 3)]);
    }

    [Fact]
    public void A_road_decal_keeps_diffuse_alpha_even_without_a_blend_parameter()
    {
        var file = new MaterialFile("leaves", "DriverGeneric");
        var decal = WatchDogsMaterial.From(file, null, _ => null, decal: true)!;
        Assert.Equal(AlphaMode.Blend, WatchDogsSurface.Shaded(decal).AlphaMode);
        Assert.Equal(1, Floats(decal)[31 * 4]);
        Assert.False(WatchDogsMaterial.From(file, null, _ => null)!.Blended);
    }

    [Fact]
    public void Its_constants_are_the_stored_values_else_the_descriptors_defaults_transformed()
    {
        var file = new MaterialFile("crate", "DriverGeneric");
        file.Parameters.Add(Parameter("DiffuseUVTiling1", MaterialValueKind.Float4, 2, 3, 0, 0));
        file.Parameters.Add(Parameter("NormalTiling1", MaterialValueKind.Float2, 4, 5));
        file.Parameters.Add(new MaterialParameter(NameHash.Compute("NormalUV1"), MaterialValueKind.Int, 0, BitConverter.GetBytes(1)));
        file.Parameters.Add(Parameter("DiffuseColor1", MaterialValueKind.Float3, .5f, .25f, 1));
        file.Parameters.Add(Path("DiffuseTexture1", @"graphics\crate_d.xbt"));
        file.Parameters.Add(Path("NormalTexture1", @"graphics\crate_n.xbt"));
        var diffuse = new Texture("crate_d", new CommonFury.Textures.TextureSurface(4, 4, GameFormat.BC1Unorm, 1, new byte[8]));
        var material = WatchDogsMaterial.From(file, MaterialDescriptor.Read(Descriptor),
            path => path.EndsWith("_d.xbt", StringComparison.Ordinal) ? (diffuse, true) : null);

        Assert.NotNull(material);
        float[] f = Floats(material);
        // Stored, the provider's tiling as it is; computed, the tiling on the second UV set's half.
        Assert.Equal([2f, 3, 0, 0], f[0..4]);
        Assert.Equal([0f, 0, 4, 5], f[8..12]);
        // The descriptor's SpecularPower with its transforms: z is x over 8192.
        Assert.Equal([16f, 0, 16f / 8192, 0], f[20..24]);
        Assert.Equal([.5f, .25f, 1], f[28..31]);
        // GrungeOpacity's default of one, stored as one less it.
        Assert.Equal(0, f[35]);

        // The diffuse found, read as sRGB; the normal map named but not found leaves NORMALMAP out.
        Assert.Same(diffuse, material.Textures[0]);
        Assert.True(material.Srgb[0]);
        Assert.Equal([@"graphics\crate_n.xbt"], material.MissingTextures);
        Assert.DoesNotContain("NORMALMAP", material.Defines);
        Assert.Equal(0, f[48]);
    }

    [Fact]
    public void Its_variation_follows_its_textures_and_modes()
    {
        var file = new MaterialFile("horse", "DriverGeneric") { Flags = MaterialFlags.TwoSided | MaterialFlags.AlphaTest };
        file.Parameters.Add(Path("NormalTexture1", "n.xbt"));
        file.Parameters.Add(Path("SpecularTexture1", "m.xbt"));
        file.Parameters.Add(new MaterialParameter(NameHash.Compute("UseColorizeDiffuse1"), MaterialValueKind.Bool, 0, [1]));
        var any = new Texture("t", new CommonFury.Textures.TextureSurface(4, 4, GameFormat.BC1Unorm, 1, new byte[8]));
        var material = WatchDogsMaterial.From(file, MaterialDescriptor.Read(Descriptor), _ => (any, false));
        // Colorize mode 1 (the descriptor's default): by the mask's green, which needs the mask.
        Assert.NotNull(material);
        Assert.Equal(["NORMALMAP", "SPECULARMAP", "ALPHA_TEST", "COLORIZE_WITH_MASK_GREEN_CHANNEL"], material.Defines);
        Assert.True(material.AlphaTest);
        Assert.True(material.DoubleSided);
        Assert.False(material.Blended);
        Assert.Equal(1, Floats(material)[47]);

        // Without the mask, colorizing by its green is left out.
        file.Parameters.RemoveAll(p => p.NameHash == NameHash.Compute("SpecularTexture1"));
        material = WatchDogsMaterial.From(file, MaterialDescriptor.Read(Descriptor), _ => (any, false));
        Assert.NotNull(material);
        Assert.Equal(["NORMALMAP", "ALPHA_TEST"], material.Defines);
        Assert.Equal(-1, Floats(material)[47]);
    }
}
