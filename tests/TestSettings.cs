using System.Runtime.CompilerServices;
using HikariHopper.Core;
using Microsoft.Win32;

namespace HikariHopper.Tests;

/// <summary>
/// Tests start with no settings, and keep theirs apart: read from the app's own, what a test saw would depend on what
/// was last clicked in the app, and what it changed would be changed there too.
/// </summary>
internal static class TestSettings
{
    [ModuleInitializer]
    internal static void Apart()
    {
        string path = $@"Software\{AppSettings.OrganizationName}\{AppSettings.ApplicationName}-tests-{Environment.ProcessId}";
        // Those of a process before it with the same number, that didn't end well.
        Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        AppSettings.RegistryPath = path;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
    }
}
