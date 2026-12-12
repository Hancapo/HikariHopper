using System.Runtime.CompilerServices;

namespace HikariHopper.Tests;

// The games, registered as the app registers them as it starts, before any test reads them.
internal static class GameRegistration
{
    [ModuleInitializer]
    internal static void Register() => GameModules.Register();
}
