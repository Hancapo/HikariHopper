using System.Runtime.CompilerServices;
using HikariHopper.Core;

namespace HikariHopper.Tests;

// The games, registered as the app registers them as it starts, before any test reads them.
internal static class GameRegistration
{
    [ModuleInitializer]
    internal static void Register()
    {
        GameModules.Register();
        // Keep the extra game in the test process only. All shared views must work with it registered.
        GameCatalog.Register([.. GameCatalog.Modules, new SampleGame()]);
    }
}
