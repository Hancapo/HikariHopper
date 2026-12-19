namespace HikariHopper.Tests;

public sealed class GameLibrariesTests
{
    [Fact]
    public void The_game_libraries_share_one_CommonFury()
    {
        System.Reflection.Assembly gta = typeof(FiveFury.Rpf.RpfArchive).Assembly;
        System.Reflection.Assembly rdr = typeof(RedFury.Rpf.RpfArchive).Assembly;
        System.Reflection.Assembly dogs = typeof(DogsFury.Archives.FatArchive).Assembly;
        string? Common(System.Reflection.Assembly library) =>
            library.GetReferencedAssemblies().FirstOrDefault(name => name.Name == "CommonFury")?.FullName;
        Assert.NotNull(Common(gta));
        Assert.Equal(Common(gta), Common(rdr));
        Assert.Equal(Common(gta), Common(dogs));
        Assert.Equal(typeof(CommonFury.Hashing.Hash32).Assembly.FullName, Common(gta));
        Assert.Single(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "CommonFury");
    }

    [Fact]
    public void The_game_libraries_are_optimised_in_every_build()
    {
        // Unoptimised, reading a game's files is about ten times slower; a Debug build of the app and its tests takes
        // their Release builds.
        foreach (System.Reflection.Assembly library in new[] { typeof(FiveFury.Rpf.RpfArchive).Assembly, typeof(RedFury.Rpf.RpfArchive).Assembly,
            typeof(DogsFury.Archives.FatArchive).Assembly, typeof(CommonFury.Hashing.Hash32).Assembly })
        {
            var debuggable = (System.Diagnostics.DebuggableAttribute?)Attribute.GetCustomAttribute(library, typeof(System.Diagnostics.DebuggableAttribute));
            Assert.False(debuggable?.IsJITOptimizerDisabled ?? false, $"{library.GetName().Name} is built unoptimised");
        }
    }
}
