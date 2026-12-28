using System.Numerics;
using HikariHopper.Games.Rdr2.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

/// <summary>What Red Dead Redemption 2 makes of a lamp's values.</summary>
public sealed class Rdr2LightRulesTests
{
    private static readonly LocalLight Lamp = new(LocalLightType.Point, new(1, 2, 3), Vector3.One, 10, 5);

    private static LocalLight Apply(uint flags, bool inside = false, uint extra = 0, Vector3 sky = default, Vector4 plane = default,
        float hard = 0, float soft = 0, float wrap = 0, float spread = 0) =>
        new Rdr2LightRules(new(extra, 0, hard, soft, wrap, spread, 0, 0, plane, sky))
            .Apply(0, Lamp, new WorldLightDefinition { Flags = flags }, Matrix4x4.Identity, inside);

    [Theory]
    [InlineData(0u, false, LocalLightFlags.ExteriorOnly)]
    [InlineData(0u, true, LocalLightFlags.InteriorOnly)]
    [InlineData(1u, false, LocalLightFlags.InteriorOnly)]
    [InlineData(2u, false, LocalLightFlags.ExteriorOnly)]
    // One for both, wherever it is.
    [InlineData(0x4000u, true, 0u)]
    [InlineData(0x4000u, false, 0u)]
    public void A_lamp_lights_the_side_of_the_walls_it_says_or_else_its_own(uint flags, bool inside, uint shown) =>
        Assert.Equal(shown, Apply(flags, inside).Flags & (LocalLightFlags.ExteriorOnly | LocalLightFlags.InteriorOnly));

    [Fact]
    public void Its_extra_flags_say_how_it_fades_and_whether_it_shines_with_the_sky()
    {
        LocalLight plain = Apply(0x2000, sky: new(.25f, .5f, .75f)), window = Apply(0, extra: 0x300, sky: new(.25f, .5f, .75f));
        Assert.Equal(LocalLightFlags.NoSpecular, plain.Flags & (LocalLightFlags.NoSpecular | LocalLightFlags.InverseSquare | LocalLightFlags.TimesSky));
        Assert.Equal(new Vector3(.25f, .5f, .75f), plain.Shape.Sky);
        Assert.Equal(LocalLightFlags.InverseSquare | LocalLightFlags.TimesSky, window.Flags & (LocalLightFlags.NoSpecular | LocalLightFlags.InverseSquare | LocalLightFlags.TimesSky));
        // The sky's light in full, whatever share it has.
        Assert.Equal(Vector3.One, window.Shape.Sky);
    }

    [Fact]
    public void It_goes_from_none_to_whole_between_its_inner_radii_and_its_wrap_keeps_what_it_gives()
    {
        LocalLightShape shape = Apply(0, hard: 1, soft: 3).Shape;
        Assert.Equal(0, 1 * shape.InnerScale + shape.InnerOffset, 5);
        Assert.Equal(1, 9 * shape.InnerScale + shape.InnerOffset, 5);
        // Facing it, a surface has 1 / (1 + wrap); a wrap of one reaches just its back; one spread whole has the same all round.
        LocalLightShape wrapped = Apply(0, wrap: 1).Shape, even = Apply(0, spread: 1).Shape;
        Assert.Equal(.5f, wrapped.FacingScale + wrapped.FacingOffset, 5);
        Assert.Equal(0, wrapped.FacingOffset - wrapped.FacingScale, 5);
        Assert.Equal((0, .25f), (even.FacingScale, even.FacingOffset));
    }

    [Fact]
    public void Its_plane_cuts_what_is_behind_it_and_its_cone_stays_within_the_games()
    {
        Assert.Equal(default, Apply(0, plane: new(0, 0, 1, 2)).CullPlane);
        Vector4 plane = Apply(0x40000, plane: new(0, 0, 1, 2)).CullPlane;
        // Two metres behind the lamp, at a height of one.
        Assert.Equal(0, Vector4.Dot(plane, new(5, 5, 1, 1)), 5);
        Assert.True(Vector4.Dot(plane, new(0, 0, 3, 1)) > 0);
        var rules = new Rdr2LightRules(default);
        Assert.Equal((49f, 50f), rules.Cone(0, 60, 50));
        Assert.Equal((1f, 89f), rules.Cone(0, 0, 170));
    }

    [Fact]
    public void Lamps_of_the_same_values_are_the_same()
    {
        Assert.Equal(new Rdr2LightRules(new(1, 2, 3, 4, 5, 6, 7, 8, Vector4.One, Vector3.One)), new Rdr2LightRules(new(1, 2, 3, 4, 5, 6, 7, 8, Vector4.One, Vector3.One)));
        Assert.NotEqual(new Rdr2LightRules(default), new Rdr2LightRules(new(1, 0, 0, 0, 0, 0, 0, 0, default, default)));
    }
}
